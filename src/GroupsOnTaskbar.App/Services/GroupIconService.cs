using System.Text.RegularExpressions;
using GroupsOnTaskbar.Core.Launch;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.App.Services;

public interface IShortcutIconProvider
{
    Task<ShortcutIconAsset?> GetIconAssetAsync(
        AppShortcut shortcut,
        CancellationToken cancellationToken = default);
}

public sealed record ShortcutIconAsset(
    int Width,
    int Height,
    byte[] RgbaPixels,
    string Fingerprint,
    bool IsGeneric = false);

public sealed record GroupIconResult(
    string Path,
    string Hash,
    bool Unchanged,
    bool IsSuccess = true,
    Exception? Error = null,
    string? SafeMessage = null)
{
    public string IconPath => Path;

    public string StateHash => Hash;

    public bool IsUnchanged => Unchanged;

    public string? ExceptionType => Error?.GetType().Name;

    public static GroupIconResult Failed(
        Exception exception,
        string? safeMessage = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new(
            string.Empty,
            string.Empty,
            Unchanged: false,
            IsSuccess: false,
            exception,
            safeMessage
            ?? "The group icon could not be generated. The group shortcut was not updated.");
    }
}

public sealed record GroupIconPruneResult(
    bool IsSuccess,
    string[] RemovedPaths,
    Exception? Error,
    string? SafeMessage);

public interface IGroupIconProvider
{
    Task<GroupIconResult> GetOrCreateAsync(
        AppGroup group,
        CancellationToken cancellationToken = default);

    Task<GroupIconPruneResult> PruneAsync(
        IReadOnlyDictionary<Guid, string?> retainedPaths,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            new GroupIconPruneResult(
                IsSuccess: true,
                RemovedPaths: [],
                Error: null,
                SafeMessage: null));
    }
}

public interface IGroupIconService : IGroupIconProvider
{
    Task<GroupIconResult> GetGroupIconPathAsync(
        AppGroup group,
        CancellationToken cancellationToken = default);

    Task<GroupIconResult> IGroupIconProvider.GetOrCreateAsync(
        AppGroup group,
        CancellationToken cancellationToken)
        => GetGroupIconPathAsync(group, cancellationToken);
}

public sealed class GroupIconService : IGroupIconService
{
    private const int CanvasSize = 256;
    private const int SlotSize = 92;
    private const string PruneFailureMessage =
        "Generated group icon artifacts could not be fully removed. "
        + "Current Start shortcuts remain valid.";
    private static readonly Regex GeneratedIconFileNamePattern = new(
        @"^group-([0-9a-f]{32})-[0-9a-f]{8}\.ico$",
        RegexOptions.IgnoreCase
        | RegexOptions.CultureInvariant);
    private readonly IShortcutIconProvider _targetIcons;
    private readonly string _outputRoot;

    public GroupIconService(
        IShortcutIconProvider targetIcons,
        string? outputRoot = null)
    {
        ArgumentNullException.ThrowIfNull(targetIcons);
        _targetIcons = targetIcons;
        _outputRoot = Path.GetFullPath(
            outputRoot ?? GetDefaultOutputRoot());
    }

    public GroupIconService(
        string outputRoot,
        IShortcutIconProvider targetIcons)
        : this(targetIcons, outputRoot)
    {
    }

    public async Task<GroupIconResult> GetGroupIconPathAsync(
        AppGroup group,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);
        var orderedShortcuts = (group.Shortcuts ?? [])
            .OrderBy(shortcut => shortcut?.SortOrder ?? int.MaxValue)
            .ThenBy(shortcut => shortcut?.Id ?? Guid.Empty)
            .Take(4)
            .ToArray();
        var assets = new ShortcutIconAsset?[orderedShortcuts.Length];
        var fingerprints = new Dictionary<Guid, string>();

        for (var index = 0; index < orderedShortcuts.Length; index++)
        {
            var shortcut = orderedShortcuts[index];
            if (shortcut is null)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var asset = await _targetIcons.GetIconAssetAsync(
                    shortcut,
                    cancellationToken);
                if (asset is not null && IsValidAsset(asset))
                {
                    assets[index] = asset;
                    fingerprints[shortcut.Id] = asset.Fingerprint ?? string.Empty;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (IsIconFailure(exception))
            {
                assets[index] = null;
            }
        }

        var hash = IconStateHash.For(group, fingerprints);
        var outputPath = BuildOutputPath(group, hash);
        if (IconImageWriter.IsValidIco(outputPath))
        {
            return new GroupIconResult(
                outputPath,
                hash,
                Unchanged: true);
        }

        var temporaryPath = Path.Combine(
            _outputRoot,
            $".{Path.GetFileName(outputPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await Task.Run(
                async () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(_outputRoot);
                    var composite = Compose(group, assets);
                    await IconImageWriter.WriteIcoAsync(
                        temporaryPath,
                        composite,
                        CanvasSize,
                        CanvasSize,
                        cancellationToken);
                    File.Move(temporaryPath, outputPath, overwrite: true);
                },
                cancellationToken);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        return new GroupIconResult(
            outputPath,
            hash,
            Unchanged: false);
    }

    public async Task<GroupIconResult> GetOrCreateAsync(
        AppGroup group,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetGroupIconPathAsync(
                group,
                cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return GroupIconResult.Failed(exception);
        }
    }

    public Task<GroupIconPruneResult> PruneAsync(
        IReadOnlyDictionary<Guid, string?> retainedPaths,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var removedPaths = new List<string>();
        var errors = new List<Exception>();

        try
        {
            if (retainedPaths is null)
            {
                throw new ArgumentNullException(nameof(retainedPaths));
            }

            try
            {
                var rootAttributes = File.GetAttributes(_outputRoot);
                if ((rootAttributes & FileAttributes.Directory) == 0)
                {
                    throw new IOException(
                        "The generated group icon output root is not a directory.");
                }
            }
            catch (Exception exception) when (
                exception is FileNotFoundException
                or DirectoryNotFoundException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(
                    CreatePruneResult(removedPaths, errors));
            }

            var canonicalRetainedPaths =
                new Dictionary<Guid, string?>();
            foreach (var retained in retainedPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (retained.Value is null)
                {
                    canonicalRetainedPaths[retained.Key] = null;
                    continue;
                }

                try
                {
                    canonicalRetainedPaths[retained.Key] =
                        Path.GetFullPath(retained.Value);
                }
                catch (Exception exception)
                {
                    canonicalRetainedPaths[retained.Key] = null;
                    errors.Add(exception);
                }
            }

            var candidates = Directory
                .EnumerateFileSystemEntries(
                    _outputRoot,
                    "*",
                    SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(candidate);
                var match = GeneratedIconFileNamePattern.Match(fileName);
                if (!match.Success
                    || match.Index != 0
                    || match.Length != fileName.Length
                    || !Guid.TryParseExact(
                        match.Groups[1].Value,
                        "N",
                        out var groupId))
                {
                    continue;
                }

                try
                {
                    var attributes = File.GetAttributes(candidate);
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        continue;
                    }

                    var shouldRemove = false;
                    if (!canonicalRetainedPaths.TryGetValue(
                            groupId,
                            out var retainedPath))
                    {
                        shouldRemove = true;
                    }
                    else if (retainedPath is not null)
                    {
                        shouldRemove = !string.Equals(
                            Path.GetFullPath(candidate),
                            retainedPath,
                            StringComparison.OrdinalIgnoreCase);
                    }

                    if (shouldRemove)
                    {
                        File.Delete(candidate);
                        removedPaths.Add(candidate);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    errors.Add(exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            errors.Add(exception);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(CreatePruneResult(
            removedPaths,
            errors));
    }

    public string GetExpectedPath(
        AppGroup group,
        IReadOnlyDictionary<Guid, string> targetIconFingerprints)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(targetIconFingerprints);
        return BuildOutputPath(
            group,
            IconStateHash.For(group, targetIconFingerprints));
    }

    private static string GetDefaultOutputRoot()
    {
        var localApplicationData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new InvalidOperationException(
                "The Local AppData folder is unavailable.");
        }

        return Path.Combine(
            localApplicationData,
            "Taskbar Groups",
            "Icons");
    }

    private string BuildOutputPath(AppGroup group, string hash)
        => Path.Combine(
            _outputRoot,
            $"group-{group.Id:N}-{hash}.ico");

    private static byte[] Compose(
        AppGroup group,
        IReadOnlyList<ShortcutIconAsset?> icons)
    {
        var canvas = new byte[CanvasSize * CanvasSize * 4];
        PaintBackground(canvas, group.Icon?.BackgroundPreset);
        var positions = new[]
        {
            (X: 26, Y: 26),
            (X: 138, Y: 26),
            (X: 26, Y: 138),
            (X: 138, Y: 138)
        };

        for (var index = 0; index < positions.Length; index++)
        {
            var position = positions[index];
            PaintSlot(canvas, position.X, position.Y);
            var icon = index < icons.Count ? icons[index] : null;
            var iconPixels = icon is null
                ? CreateGenericGlyph()
                : ResizeToFit(icon);
            CompositeCentered(
                canvas,
                iconPixels.Pixels,
                iconPixels.Width,
                iconPixels.Height,
                position.X,
                position.Y,
                SlotSize);
        }

        return canvas;
    }

    private static void PaintBackground(byte[] pixels, string? preset)
    {
        _ = preset;
        var topColor = (R: 0x25, G: 0x28, B: 0x2d);
        var bottomColor = (R: 0x38, G: 0x3c, B: 0x43);

        const double halfExtent = 120;
        const double center = CanvasSize / 2d;
        for (var y = 0; y < CanvasSize; y++)
        {
            var verticalMix = y / (double)(CanvasSize - 1);
            var red = topColor.R
                + ((bottomColor.R - topColor.R) * verticalMix);
            var green = topColor.G
                + ((bottomColor.G - topColor.G) * verticalMix);
            var blue = topColor.B
                + ((bottomColor.B - topColor.B) * verticalMix);
            for (var x = 0; x < CanvasSize; x++)
            {
                var coverage = 0d;
                for (var sampleY = 0; sampleY < 2; sampleY++)
                {
                    for (var sampleX = 0; sampleX < 2; sampleX++)
                    {
                        var normalizedX = Math.Abs(
                            (x + 0.25 + (sampleX * 0.5) - center)
                            / halfExtent);
                        var normalizedY = Math.Abs(
                            (y + 0.25 + (sampleY * 0.5) - center)
                            / halfExtent);
                        if (Math.Pow(normalizedX, 4)
                            + Math.Pow(normalizedY, 4) <= 1)
                        {
                            coverage += 0.25;
                        }
                    }
                }

                if (coverage == 0)
                {
                    continue;
                }

                var offset = ((y * CanvasSize) + x) * 4;
                var highlight = Math.Max(
                    0,
                    1
                    - Math.Max(
                        Math.Abs(x - center) / halfExtent,
                        Math.Abs(y - center) / halfExtent));
                pixels[offset] = ClampToByte(red + (highlight * 3));
                pixels[offset + 1] = ClampToByte(green + (highlight * 3));
                pixels[offset + 2] = ClampToByte(blue + (highlight * 3));
                pixels[offset + 3] = ClampToByte(coverage * 255);
            }
        }
    }

    private static void PaintSlot(byte[] pixels, int left, int top)
    {
        const int radius = 17;
        for (var y = 0; y < SlotSize; y++)
        {
            for (var x = 0; x < SlotSize; x++)
            {
                if (!InsideRoundedRectangle(x, y, SlotSize, SlotSize, radius))
                {
                    continue;
                }

                var vertical = y / (double)(SlotSize - 1);
                var targetOffset = (((top + y) * CanvasSize) + left + x) * 4;
                var backgroundAlpha = pixels[targetOffset + 3] / 255d;
                var slotAlpha = 0.82;
                var alpha = slotAlpha + (backgroundAlpha * (1 - slotAlpha));
                pixels[targetOffset] =
                    CompositeChannel(0x20, slotAlpha, pixels[targetOffset], backgroundAlpha);
                pixels[targetOffset + 1] =
                    CompositeChannel(
                        (byte)(0x28 + (vertical * 5)),
                        slotAlpha,
                        pixels[targetOffset + 1],
                        backgroundAlpha);
                pixels[targetOffset + 2] =
                    CompositeChannel(
                        (byte)(0x33 + (vertical * 6)),
                        slotAlpha,
                        pixels[targetOffset + 2],
                        backgroundAlpha);
                pixels[targetOffset + 3] = ClampToByte(alpha * 255);
            }
        }
    }

    private static (byte[] Pixels, int Width, int Height) ResizeToFit(
        ShortcutIconAsset icon)
    {
        var longestEdge = Math.Max(icon.Width, icon.Height);
        var fitWidth = Math.Max(
            1,
            (int)Math.Round(icon.Width / (double)longestEdge * 76));
        var fitHeight = Math.Max(
            1,
            (int)Math.Round(icon.Height / (double)longestEdge * 76));
        return (
            IconImageWriter.ResizeRgba(
                icon.RgbaPixels,
                icon.Width,
                icon.Height,
                fitWidth,
                fitHeight),
            fitWidth,
            fitHeight);
    }

    private static (byte[] Pixels, int Width, int Height) CreateGenericGlyph()
    {
        const int size = 62;
        var pixels = new byte[size * size * 4];
        foreach (var origin in new[] { (X: 5, Y: 5), (X: 34, Y: 5), (X: 5, Y: 34), (X: 34, Y: 34) })
        {
            for (var y = 0; y < 23; y++)
            {
                for (var x = 0; x < 23; x++)
                {
                    if (!InsideRoundedRectangle(x, y, 23, 23, 5))
                    {
                        continue;
                    }

                    var offset = ((((origin.Y + y) * size) + origin.X + x) * 4);
                    pixels[offset] = 0xf2;
                    pixels[offset + 1] = 0xf5;
                    pixels[offset + 2] = 0xf9;
                    pixels[offset + 3] = 0xff;
                }
            }
        }

        return (pixels, size, size);
    }

    private static void CompositeCentered(
        byte[] canvas,
        byte[] source,
        int sourceWidth,
        int sourceHeight,
        int slotLeft,
        int slotTop,
        int slotSize)
    {
        var left = slotLeft + ((slotSize - sourceWidth) / 2);
        var top = slotTop + ((slotSize - sourceHeight) / 2);
        for (var y = 0; y < sourceHeight; y++)
        {
            for (var x = 0; x < sourceWidth; x++)
            {
                var sourceOffset = ((y * sourceWidth) + x) * 4;
                var sourceAlpha = source[sourceOffset + 3] / 255d;
                if (sourceAlpha <= 0)
                {
                    continue;
                }

                var targetOffset = (((top + y) * CanvasSize) + left + x) * 4;
                var targetAlpha = canvas[targetOffset + 3] / 255d;
                var outputAlpha = sourceAlpha
                    + (targetAlpha * (1 - sourceAlpha));
                canvas[targetOffset] = CompositeChannel(
                    source[sourceOffset],
                    sourceAlpha,
                    canvas[targetOffset],
                    targetAlpha);
                canvas[targetOffset + 1] = CompositeChannel(
                    source[sourceOffset + 1],
                    sourceAlpha,
                    canvas[targetOffset + 1],
                    targetAlpha);
                canvas[targetOffset + 2] = CompositeChannel(
                    source[sourceOffset + 2],
                    sourceAlpha,
                    canvas[targetOffset + 2],
                    targetAlpha);
                canvas[targetOffset + 3] = ClampToByte(outputAlpha * 255);
            }
        }
    }

    private static byte CompositeChannel(
        byte source,
        double sourceAlpha,
        byte target,
        double targetAlpha)
    {
        var outputAlpha = sourceAlpha
            + (targetAlpha * (1 - sourceAlpha));
        if (outputAlpha <= 0)
        {
            return 0;
        }

        var result = ((source * sourceAlpha)
            + (target * targetAlpha * (1 - sourceAlpha)))
            / outputAlpha;
        return ClampToByte(result);
    }

    private static bool InsideRoundedRectangle(
        int x,
        int y,
        int width,
        int height,
        int radius)
    {
        if (x >= radius
            && x < width - radius
            || y >= radius
            && y < height - radius)
        {
            return true;
        }

        var cornerX = x < radius ? radius : width - radius - 1;
        var cornerY = y < radius ? radius : height - radius - 1;
        var deltaX = x - cornerX;
        var deltaY = y - cornerY;
        return (deltaX * deltaX) + (deltaY * deltaY)
            <= radius * radius;
    }

    private static bool IsValidAsset(ShortcutIconAsset asset)
        => asset.Width is > 0 and <= 4096
        && asset.Height is > 0 and <= 4096
        && asset.RgbaPixels is not null
        && asset.RgbaPixels.Length
            == checked((long)asset.Width * asset.Height * 4);

    private static bool IsIconFailure(Exception exception)
        => exception is IOException
        || exception is UnauthorizedAccessException
        || exception is System.Runtime.InteropServices.COMException
        || exception is System.ComponentModel.Win32Exception
        || exception is ArgumentException
        || exception is InvalidCastException
        || exception is NotSupportedException
        || exception is InvalidOperationException;

    private static GroupIconPruneResult CreatePruneResult(
        IReadOnlyCollection<string> removedPaths,
        IReadOnlyList<Exception> errors)
    {
        Exception? error = errors.Count switch
        {
            0 => null,
            1 => errors[0],
            _ => new AggregateException(
                "One or more generated group icon artifacts could not be removed.",
                errors)
        };
        return new GroupIconPruneResult(
            error is null,
            [.. removedPaths],
            error,
            error is null ? null : PruneFailureMessage);
    }

    private static byte ClampToByte(double value)
        => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}
