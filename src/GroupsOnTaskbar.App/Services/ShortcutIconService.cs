using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.Core.Logging;
using GroupsOnTaskbar.Core.Launch;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace GroupsOnTaskbar.App.Services;

public sealed class ShortcutIconService(
    string localFolderPath,
    IAppLogger logger) : IShortcutIconProvider
{
    private const int IconSize = 48;
    private const uint DibRgbColors = 0;
    private const uint DiNormal = 0x0003;
    private const uint SlgpRawPath = 0x4;
    private const string ExtractionSourceVersion = "shell-image-v3";
    private readonly string _iconCacheFolderPath =
        Path.Combine(localFolderPath, "IconCache");
    private readonly IAppLogger _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly IWindowsIconExtractor _iconExtractor =
        NativeWindowsIconExtractor.Instance;
    private readonly ShortcutIconServiceTestHooks? _testHooks;

    internal ShortcutIconService(
        string localFolderPath,
        IAppLogger logger,
        IWindowsIconExtractor iconExtractor)
        : this(
            localFolderPath,
            logger,
            iconExtractor,
            testHooks: null)
    {
    }

    internal ShortcutIconService(
        string localFolderPath,
        IAppLogger logger,
        IWindowsIconExtractor iconExtractor,
        ShortcutIconServiceTestHooks? testHooks)
        : this(localFolderPath, logger)
    {
        _iconExtractor = iconExtractor
            ?? throw new ArgumentNullException(nameof(iconExtractor));
        _testHooks = testHooks;
    }

    public async Task<BitmapImage?> GetIconAsync(
        string path,
        DateTimeOffset lastWriteUtc,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var asset = await GetIconAssetAsync(
                path,
                lastWriteUtc,
                cancellationToken);
            var png = await IconImageWriter.EncodePngAsync(
                asset.RgbaPixels,
                asset.Width,
                asset.Height,
                cancellationToken);
            using var stream = new InMemoryRandomAccessStream();
            using (var buffer = new DataWriter(stream))
            {
                buffer.WriteBytes(png);
                await buffer.StoreAsync();
                await buffer.FlushAsync();
                buffer.DetachStream();
            }

            stream.Seek(0);
            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (IsExtractionFailure(exception))
        {
            return null;
        }
    }

    public async Task<string> GetIconFingerprintAsync(
        string path,
        DateTimeOffset lastWriteUtc,
        CancellationToken cancellationToken = default)
        => (await GetIconAssetAsync(
            path,
            lastWriteUtc,
            cancellationToken)).Fingerprint;

    public async Task<string> GetIconFingerprintAsync(
        AppShortcut shortcut,
        CancellationToken cancellationToken = default)
        => (await GetIconAssetAsync(shortcut, cancellationToken))?.Fingerprint
            ?? string.Empty;

    public async Task<ShortcutIconAsset?> GetIconAssetAsync(
        AppShortcut shortcut,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        var binding = shortcut.PlatformBindings?.Windows;
        if (binding is null
            || !WindowsTargetPathPolicy.TryNormalize(
                binding.Path,
                out var normalizedPath))
        {
            return CreateGenericAsset(
                binding?.Path ?? string.Empty,
                default);
        }

        return await GetIconAssetAsync(
            normalizedPath,
            GetLastWriteTimeUtc(normalizedPath),
            binding.LastVerifiedResolvedPath,
            cancellationToken);
    }

    public Task<ShortcutIconAsset> GetIconAssetAsync(
        string path,
        DateTimeOffset lastWriteUtc,
        CancellationToken cancellationToken = default)
        => GetIconAssetAsync(
            path,
            lastWriteUtc,
            resolvedTargetPath: null,
            cancellationToken);

    private async Task<ShortcutIconAsset> GetIconAssetAsync(
        string path,
        DateTimeOffset lastWriteUtc,
        string? resolvedTargetPath,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        if (!WindowsTargetPathPolicy.TryNormalize(
                path,
                out var normalizedPath))
        {
            return CreateGenericAsset(path, lastWriteUtc);
        }

        string? normalizedResolvedPath = null;
        DateTimeOffset? resolvedLastWriteUtc = null;
        if (resolvedTargetPath is not null
            && WindowsTargetPathPolicy.TryNormalize(
                resolvedTargetPath,
                out var candidateResolvedPath)
            && !StringComparer.OrdinalIgnoreCase.Equals(
                normalizedPath,
                candidateResolvedPath))
        {
            normalizedResolvedPath = candidateResolvedPath;
            resolvedLastWriteUtc = GetLastWriteTimeUtc(
                normalizedResolvedPath);
        }

        if (normalizedResolvedPath is null
            && normalizedPath.EndsWith(
                ".lnk",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var derivedTargetPath =
                    _iconExtractor.ResolveLinkTargetPath(normalizedPath);
                if (WindowsTargetPathPolicy.TryNormalize(
                        derivedTargetPath,
                        out var derivedResolvedPath)
                    && !StringComparer.OrdinalIgnoreCase.Equals(
                        normalizedPath,
                        derivedResolvedPath))
                {
                    normalizedResolvedPath = derivedResolvedPath;
                    resolvedLastWriteUtc = GetLastWriteTimeUtc(
                        normalizedResolvedPath);
                }
            }
            catch (Exception exception) when (
                IsExtractionFailure(exception)
                && exception is not OperationCanceledException)
            {
            }
        }

        var fingerprintIdentity = normalizedResolvedPath is null
            ? normalizedPath
            : string.Concat(
                normalizedPath,
                "\n",
                normalizedResolvedPath,
                "\n",
                resolvedLastWriteUtc!.Value.UtcTicks.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
        var cachePath = GetCachePath(
            normalizedPath,
            lastWriteUtc,
            normalizedResolvedPath,
            resolvedLastWriteUtc);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cachedPixels = _testHooks?.ReadCachedPixelsAsync is { } readCached
                ? await readCached(cachePath, cancellationToken)
                : await TryReadCachedPixelsAsync(
                    cachePath,
                    cancellationToken);
            if (cachedPixels is not null)
            {
                return new ShortcutIconAsset(
                    IconSize,
                    IconSize,
                    cachedPixels,
                    ComputeFingerprint(
                        cachedPixels,
                        fingerprintIdentity,
                        lastWriteUtc));
            }
        }
        catch (Exception exception) when (
            IsExtractionFailure(exception)
            && exception is not OperationCanceledException)
        {
            TryDelete(cachePath);
        }

        var failure = ExtractIconPixels(
            normalizedPath,
            normalizedResolvedPath,
            cancellationToken);
        if (failure.Pixels is not null)
        {
            var asset = new ShortcutIconAsset(
                IconSize,
                IconSize,
                failure.Pixels,
                ComputeFingerprint(
                    failure.Pixels,
                    fingerprintIdentity,
                    lastWriteUtc));
            await TryWriteCacheAsync(
                cachePath,
                asset,
                cancellationToken);
            return asset;
        }

        await LogFailureOnceAsync(
            failure.Exception
                ?? new FileNotFoundException(
                    "No Windows Shell icon was available.",
                    normalizedPath),
            cancellationToken);
        return CreateGenericAsset(fingerprintIdentity, lastWriteUtc);
    }

    private IconExtractionResult ExtractIconPixels(
        string normalizedPath,
        string? resolvedTargetPath,
        CancellationToken cancellationToken)
    {
        Exception? failure = null;
        if (normalizedPath.EndsWith(
                ".lnk",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var explicitIcon = _iconExtractor.ExtractExplicitLinkIcon(
                    normalizedPath,
                    IconSize);
                if (explicitIcon is not null)
                {
                    return new IconExtractionResult(
                        explicitIcon,
                        null);
                }
            }
            catch (Exception exception) when (
                IsExtractionFailure(exception)
                && exception is not OperationCanceledException)
            {
                failure = exception;
            }
        }

        if (resolvedTargetPath is not null)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolvedIcon = _iconExtractor.ExtractShellIcon(
                    resolvedTargetPath,
                    IconSize);
                if (resolvedIcon is not null)
                {
                    return new IconExtractionResult(
                        resolvedIcon,
                        null);
                }
            }
            catch (Exception exception) when (
                IsExtractionFailure(exception)
                && exception is not OperationCanceledException)
            {
                failure = exception;
            }
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var shellIcon = _iconExtractor.ExtractShellIcon(
                normalizedPath,
                IconSize);
            if (shellIcon is not null)
            {
                return new IconExtractionResult(
                    shellIcon,
                    null);
            }
        }
        catch (Exception exception) when (
            IsExtractionFailure(exception)
            && exception is not OperationCanceledException)
        {
            failure = exception;
        }

        return new IconExtractionResult(null, failure);
    }

    private static byte[]? ExtractExplicitLinkIcon(
        string shortcutPath,
        int iconSize)
    {
        object? shellLink = null;
        try
        {
            shellLink = NativeMethods.CreateShellLink();
            var persistFile = (NativeMethods.IPersistFile)shellLink;
            NativeMethods.ThrowIfFailed(
                persistFile.Load(shortcutPath, 0),
                "Loading the Shell Link icon");
            var link = (NativeMethods.IShellLinkW)shellLink;
            var iconLocation = new StringBuilder(32768);
            NativeMethods.ThrowIfFailed(
                link.GetIconLocation(
                    iconLocation,
                    iconLocation.Capacity,
                    out var iconIndex),
                "Reading the Shell Link icon location");
            if (iconLocation.Length == 0)
            {
                return null;
            }

            var iconPath = Environment.ExpandEnvironmentVariables(
                iconLocation.ToString());
            if (!Path.IsPathFullyQualified(iconPath))
            {
                iconPath = Path.GetFullPath(
                    iconPath,
                    Path.GetDirectoryName(shortcutPath)
                        ?? AppContext.BaseDirectory);
            }

            if (!File.Exists(iconPath))
            {
                throw new FileNotFoundException(
                    "The Shell Link explicit icon was not found.",
                    iconPath);
            }

            var largeIcons = new IntPtr[1];
            var extracted = ExtractIconEx(
                iconPath,
                iconIndex,
                largeIcons,
                null,
                1);
            if (extracted == 0 || largeIcons[0] == IntPtr.Zero)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "The Shell Link explicit icon could not be extracted.");
            }

            try
            {
                return RenderIconToRgba(largeIcons[0], iconSize);
            }
            finally
            {
                DestroyIcon(largeIcons[0]);
            }
        }
        finally
        {
            NativeMethods.ReleaseComObject(shellLink);
        }
    }

    private static string? ResolveLinkTargetPath(string shortcutPath)
    {
        object? shellLink = null;
        try
        {
            shellLink = NativeMethods.CreateShellLink();
            var persistFile = (NativeMethods.IPersistFile)shellLink;
            NativeMethods.ThrowIfFailed(
                persistFile.Load(shortcutPath, 0),
                "Loading the Shell Link target");
            var targetPath = new StringBuilder(32768);
            var link = (NativeMethods.IShellLinkW)shellLink;
            NativeMethods.ThrowIfFailed(
                link.GetPath(
                    targetPath,
                    targetPath.Capacity,
                    IntPtr.Zero,
                    SlgpRawPath),
                "Reading the Shell Link target");
            return targetPath.Length == 0
                ? null
                : Environment.ExpandEnvironmentVariables(
                    targetPath.ToString());
        }
        finally
        {
            NativeMethods.ReleaseComObject(shellLink);
        }
    }

    private static byte[]? ExtractShellIcon(string path, int iconSize)
    {
        object? shellItem = null;
        var bitmap = IntPtr.Zero;
        try
        {
            var factoryId = typeof(IShellItemImageFactory).GUID;
            NativeMethods.ThrowIfFailed(
                SHCreateItemFromParsingName(
                    path,
                    IntPtr.Zero,
                    ref factoryId,
                    out shellItem),
                "Creating a Windows Shell image source");
            if (shellItem is null)
            {
                return null;
            }

            var factory = (IShellItemImageFactory)shellItem;
            NativeMethods.ThrowIfFailed(
                factory.GetImage(
                    new Size
                    {
                        Width = iconSize,
                        Height = iconSize
                    },
                    SIIGBF.ResizeToFit | SIIGBF.IconOnly,
                    out bitmap),
                "Extracting the Windows Shell image");
            return bitmap == IntPtr.Zero
                ? null
                : ReadBitmapToRgba(bitmap, iconSize);
        }
        finally
        {
            if (bitmap != IntPtr.Zero)
            {
                DeleteObject(bitmap);
            }

            NativeMethods.ReleaseComObject(shellItem);
        }
    }

    private static byte[] ReadBitmapToRgba(IntPtr bitmap, int size)
    {
        var dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "A screen device context was unavailable.");
        }

        try
        {
            var info = CreateBitmapInfo(size, size);
            var pixels = new byte[size * size * 4];
            var copied = GetDIBits(
                dc,
                bitmap,
                0,
                checked((uint)size),
                pixels,
                ref info,
                DibRgbColors);
            if (copied == 0)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "The Windows Shell bitmap could not be read.");
            }

            return ConvertBgraToRgba(pixels);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
    }

    private static byte[] RenderIconToRgba(IntPtr icon, int size)
    {
        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "A screen device context was unavailable.");
        }

        var memoryDc = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var previousBitmap = IntPtr.Zero;
        try
        {
            memoryDc = CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "A compatible device context was unavailable.");
            }

            var info = CreateBitmapInfo(size, size);
            bitmap = CreateDIBSection(
                screenDc,
                ref info,
                DibRgbColors,
                out var pixelPointer,
                IntPtr.Zero,
                0);
            if (bitmap == IntPtr.Zero || pixelPointer == IntPtr.Zero)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "An icon bitmap could not be created.");
            }

            previousBitmap = SelectObject(memoryDc, bitmap);
            if (previousBitmap == IntPtr.Zero)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "The icon bitmap could not be selected.");
            }

            var pixels = new byte[size * size * 4];
            Marshal.Copy(pixels, 0, pixelPointer, pixels.Length);
            if (!DrawIconEx(
                    memoryDc,
                    0,
                    0,
                    icon,
                    size,
                    size,
                    0,
                    IntPtr.Zero,
                    DiNormal))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "The Shell Link icon could not be rendered.");
            }

            GdiFlush();
            Marshal.Copy(pixelPointer, pixels, 0, pixels.Length);
            return ConvertBgraToRgba(pixels);
        }
        finally
        {
            if (memoryDc != IntPtr.Zero && previousBitmap != IntPtr.Zero)
            {
                SelectObject(memoryDc, previousBitmap);
            }

            if (bitmap != IntPtr.Zero)
            {
                DeleteObject(bitmap);
            }

            if (memoryDc != IntPtr.Zero)
            {
                DeleteDC(memoryDc);
            }

            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static byte[] ConvertBgraToRgba(byte[] pixels)
    {
        var rgba = new byte[pixels.Length];
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            var alpha = pixels[offset + 3];
            rgba[offset] = Unpremultiply(pixels[offset + 2], alpha);
            rgba[offset + 1] = Unpremultiply(pixels[offset + 1], alpha);
            rgba[offset + 2] = Unpremultiply(pixels[offset], alpha);
            rgba[offset + 3] = alpha;
        }

        return rgba;
    }

    private static byte[] ConvertDecodedBgraToRgba(byte[] bgraPixels)
    {
        var rgba = new byte[bgraPixels.Length];
        for (var offset = 0; offset < bgraPixels.Length; offset += 4)
        {
            rgba[offset] = bgraPixels[offset + 2];
            rgba[offset + 1] = bgraPixels[offset + 1];
            rgba[offset + 2] = bgraPixels[offset];
            rgba[offset + 3] = bgraPixels[offset + 3];
        }

        return rgba;
    }

    private static byte Unpremultiply(byte channel, byte alpha)
        => alpha == 0
            ? (byte)0
            : (byte)Math.Clamp(
                (int)Math.Round((channel / 255d) / (alpha / 255d) * 255),
                0,
                255);

    private async Task<byte[]?> TryReadCachedPixelsAsync(
        string cachePath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(cachePath)
            || new FileInfo(cachePath).Length == 0)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var cacheFile = await StorageFile.GetFileFromPathAsync(cachePath);
        using var stream = await cacheFile.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        if (decoder.PixelWidth != IconSize
            || decoder.PixelHeight != IconSize)
        {
            return null;
        }

        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Straight,
            new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage);
        var pixels = pixelData.DetachPixelData();
        return pixels.Length == IconSize * IconSize * 4
            ? ConvertDecodedBgraToRgba(pixels)
            : null;
    }

    private async Task TryWriteCacheAsync(
        string cachePath,
        ShortcutIconAsset asset,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_iconCacheFolderPath);
            var png = await IconImageWriter.EncodePngAsync(
                asset.RgbaPixels,
                asset.Width,
                asset.Height,
                cancellationToken);
            var temporaryPath = cachePath + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(
                    temporaryPath,
                    png,
                    cancellationToken);
                File.Move(temporaryPath, cachePath, overwrite: true);
            }
            finally
            {
                TryDelete(temporaryPath);
            }
        }
        catch (Exception exception) when (
            IsExtractionFailure(exception)
            && exception is not OperationCanceledException)
        {
            await LogFailureOnceAsync(exception, cancellationToken);
        }
    }

    private async Task LogFailureOnceAsync(
        Exception exception,
        CancellationToken cancellationToken)
    {
        try
        {
            await _logger.WriteAsync(
                nameof(ShortcutIconService),
                exception,
                cancellationToken);
        }
        catch (Exception)
        {
        }
    }

    private string GetCachePath(
        string normalizedPath,
        DateTimeOffset lastWriteUtc,
        string? normalizedResolvedPath,
        DateTimeOffset? resolvedLastWriteUtc)
    {
        var baseName = Path.GetFileNameWithoutExtension(
            IconCacheKey.Create(normalizedPath, lastWriteUtc));
        var resolvedName = normalizedResolvedPath is null
            || resolvedLastWriteUtc is null
            ? string.Empty
            : "." + Path.GetFileNameWithoutExtension(
                IconCacheKey.Create(
                    normalizedResolvedPath,
                    resolvedLastWriteUtc.Value));
        return Path.Combine(
            _iconCacheFolderPath,
            $"{baseName}{resolvedName}.{IconSize}.{ExtractionSourceVersion}.png");
    }

    private static ShortcutIconAsset CreateGenericAsset(
        string path,
        DateTimeOffset lastWriteUtc)
    {
        var pixels = CreateGenericPixels(IconSize);
        return new ShortcutIconAsset(
            IconSize,
            IconSize,
            pixels,
            ComputeFingerprint(
                pixels,
                path,
                lastWriteUtc),
            IsGeneric: true);
    }

    private static byte[] CreateGenericPixels(int size)
    {
        var pixels = new byte[size * size * 4];
        var tileLength = (int)Math.Round(size * 0.32);
        var margin = (size - (tileLength * 2)) / 3;
        var tileOrigins = new[]
        {
            (X: margin, Y: margin),
            (X: (margin * 2) + tileLength, Y: margin),
            (X: margin, Y: (margin * 2) + tileLength),
            (X: (margin * 2) + tileLength, Y: (margin * 2) + tileLength)
        };
        foreach (var origin in tileOrigins)
        {
            for (var y = 0; y < tileLength; y++)
            {
                for (var x = 0; x < tileLength; x++)
                {
                    var offset =
                        (((origin.Y + y) * size) + origin.X + x) * 4;
                    pixels[offset] = 0xf2;
                    pixels[offset + 1] = 0xf5;
                    pixels[offset + 2] = 0xf9;
                    pixels[offset + 3] = 0xff;
                }
            }
        }

        return pixels;
    }

    private static string ComputeFingerprint(
        byte[] pixels,
        string path,
        DateTimeOffset lastWriteUtc)
    {
        using var hash = IncrementalHash.CreateHash(
            HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(ExtractionSourceVersion));
        hash.AppendData(Encoding.UTF8.GetBytes("|"));
        hash.AppendData(
            Encoding.UTF8.GetBytes(path.Trim().ToUpperInvariant()));
        hash.AppendData(Encoding.UTF8.GetBytes("|"));
        hash.AppendData(
            Encoding.UTF8.GetBytes(
                lastWriteUtc.UtcTicks.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)));
        hash.AppendData(Encoding.UTF8.GetBytes("|"));
        hash.AppendData(pixels);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static DateTimeOffset GetLastWriteTimeUtc(string path)
    {
        try
        {
            return new DateTimeOffset(File.GetLastWriteTimeUtc(path));
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException)
        {
            return default;
        }
    }

    private static bool IsExtractionFailure(Exception exception)
        => exception is IOException
        || exception is UnauthorizedAccessException
        || exception is COMException
        || exception is Win32Exception
        || exception is InvalidCastException
        || exception is NotSupportedException
        || exception is ArgumentException
        || exception is InvalidOperationException;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static BitmapInfo CreateBitmapInfo(int width, int height)
        => new()
        {
            Header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
                Compression = 0
            }
        };

    [DllImport(
        "shell32.dll",
        CharSet = CharSet.Unicode,
        ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(
        string path,
        IntPtr bindContext,
        ref Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out object shellItem);

    [DllImport(
        "shell32.dll",
        CharSet = CharSet.Unicode,
        EntryPoint = "ExtractIconExW",
        ExactSpelling = true)]
    private static extern uint ExtractIconEx(
        string iconPath,
        int iconIndex,
        [Out] IntPtr[]? largeIcons,
        [Out] IntPtr[]? smallIcons,
        uint iconCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DrawIconEx(
        IntPtr dc,
        int x,
        int y,
        IntPtr icon,
        int width,
        int height,
        uint stepIfAnimatedCursor,
        IntPtr brush,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr dc,
        ref BitmapInfo bitmapInfo,
        uint usage,
        out IntPtr bits,
        IntPtr section,
        uint offset);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr objectHandle);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr objectHandle);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int GetDIBits(
        IntPtr dc,
        IntPtr bitmap,
        uint startScan,
        uint scanLines,
        [Out] byte[] bits,
        ref BitmapInfo bitmapInfo,
        uint usage);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(
            Size size,
            SIIGBF flags,
            out IntPtr bitmap);
    }

    [Flags]
    private enum SIIGBF : uint
    {
        ResizeToFit = 0,
        BiggerSizeOk = 0x1,
        MemoryOnly = 0x2,
        IconOnly = 0x4,
        ThumbnailOnly = 0x8,
        InCacheOnly = 0x10,
        CropToSquare = 0x20,
        WideThumbnails = 0x40,
        IconBackground = 0x80,
        ScaleUp = 0x100
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int Width;

        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;

        public uint Red;

        public uint Green;

        public uint Blue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;

        public int Width;

        public int Height;

        public ushort Planes;

        public ushort BitCount;

        public uint Compression;

        public uint ImageSize;

        public int XPelsPerMeter;

        public int YPelsPerMeter;

        public uint ColorsUsed;

        public uint ImportantColors;
    }

    private readonly record struct IconExtractionResult(
        byte[]? Pixels,
        Exception? Exception);

    private sealed class NativeWindowsIconExtractor : IWindowsIconExtractor
    {
        public static NativeWindowsIconExtractor Instance { get; } = new();

        public byte[]? ExtractExplicitLinkIcon(
            string shortcutPath,
            int iconSize)
            => ShortcutIconService.ExtractExplicitLinkIcon(
                shortcutPath,
                iconSize);

        public byte[]? ExtractShellIcon(string path, int iconSize)
            => ShortcutIconService.ExtractShellIcon(path, iconSize);

        public string? ResolveLinkTargetPath(string shortcutPath)
            => ShortcutIconService.ResolveLinkTargetPath(shortcutPath);
    }
}

internal interface IWindowsIconExtractor
{
    byte[]? ExtractExplicitLinkIcon(
        string shortcutPath,
        int iconSize);

    byte[]? ExtractShellIcon(
        string path,
        int iconSize);

    string? ResolveLinkTargetPath(
        string shortcutPath)
        => null;
}

internal sealed class ShortcutIconServiceTestHooks
{
    public Func<string, CancellationToken, Task<byte[]?>>?
        ReadCachedPixelsAsync { get; init; }
}
