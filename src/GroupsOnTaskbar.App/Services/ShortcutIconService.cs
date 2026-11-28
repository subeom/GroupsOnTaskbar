using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.Core.Logging;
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
    private const int MaximumShellBitmapDimension = 4096;
    private const int MaximumShellBitmapPixels = 16_000_000;
    private const ushort ShellBitmapPlanes = 1;
    private const ushort ShellBitmapBitsPerPixel = 32;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;
    private const uint DiNormal = 0x0003;
    private const uint SlgpRawPath = 0x4;
    private const string ExtractionSourceVersion = "shell-image-v6";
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
            var png = await Task.Run(
                () => IconImageWriter.EncodePngAsync(
                    asset.RgbaPixels,
                    asset.Width,
                    asset.Height,
                    cancellationToken),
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

        var source = await ResolveShortcutIconAsync(
            normalizedPath,
            lastWriteUtc,
            resolvedTargetPath,
            cancellationToken);
        var fingerprintIdentity = BuildCacheIdentity(source);
        var cachePath = GetCachePath(fingerprintIdentity);
        if (source.ExplicitIcon.IsReliable)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var cachedPixels =
                    _testHooks?.ReadCachedPixelsAsync is { } readCached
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
                            source.Source.LastWriteUtc));
                }
            }
            catch (Exception exception) when (
                IsExtractionFailure(exception)
                && exception is not OperationCanceledException)
            {
                TryDelete(cachePath);
            }
        }

        var extraction = await ExecuteShellWorkAsync(
            () => ExtractIconPixels(
                normalizedPath,
                source.FreshTarget?.Path,
                source.FallbackTarget?.Path,
                source.ExplicitIcon,
                source.FreshResolutionFailed,
                cancellationToken),
            cancellationToken);
        if (extraction.Pixels is not null)
        {
            var asset = new ShortcutIconAsset(
                IconSize,
                IconSize,
                extraction.Pixels,
                ComputeFingerprint(
                    extraction.Pixels,
                    fingerprintIdentity,
                    source.Source.LastWriteUtc));
            if (extraction.IsCacheable)
            {
                await TryWriteCacheAsync(
                    cachePath,
                    asset,
                    cancellationToken);
            }

            return asset;
        }

        await LogFailureOnceAsync(
            extraction.Exception
                ?? new FileNotFoundException(
                    "No Windows Shell icon was available.",
                    normalizedPath),
            cancellationToken);
        return CreateGenericAsset(
            fingerprintIdentity,
            source.Source.LastWriteUtc);
    }

    private async Task<ShortcutIconResolution> ResolveShortcutIconAsync(
        string normalizedPath,
        DateTimeOffset lastWriteUtc,
        string? persistedResolvedPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sourceFile = DescribeFile(normalizedPath, lastWriteUtc);
        var isShellLink = normalizedPath.EndsWith(
            ".lnk",
            StringComparison.OrdinalIgnoreCase);
        var persistedTarget = DescribeResolvedTarget(
            persistedResolvedPath,
            normalizedPath);
        if (!isShellLink)
        {
            return new ShortcutIconResolution(
                sourceFile,
                persistedTarget,
                null,
                IconSourceDescriptor.None,
                FreshResolutionFailed: false);
        }

        IconFileIdentity? freshTarget = null;
        var freshResolutionFailed = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var freshlyResolvedPath =
                await ExecuteShellWorkAsync(
                    () => _iconExtractor.ResolveLinkTargetPath(
                        normalizedPath),
                    cancellationToken);
            freshTarget = DescribeResolvedTarget(
                freshlyResolvedPath,
                normalizedPath);
        }
        catch (Exception exception) when (
            IsExtractionFailure(exception)
            && exception is not OperationCanceledException)
        {
            freshResolutionFailed = true;
        }

        var fallbackTarget = freshTarget is not null
            && persistedTarget is not null
            && StringComparer.OrdinalIgnoreCase.Equals(
                freshTarget.Value.Path,
                persistedTarget.Value.Path)
                ? null
                : persistedTarget;
        var explicitIcon = await DescribeExplicitIconAsync(
            normalizedPath,
            cancellationToken);
        return new ShortcutIconResolution(
            sourceFile,
            freshTarget,
            fallbackTarget,
            explicitIcon,
            freshResolutionFailed);
    }

    private async Task<IconSourceDescriptor> DescribeExplicitIconAsync(
        string normalizedPath,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var descriptor =
                await ExecuteShellWorkAsync(
                    () => _iconExtractor.DescribeExplicitIcon(
                        normalizedPath),
                    cancellationToken);
            return NormalizeExplicitIconDescriptor(descriptor, normalizedPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (IsExtractionFailure(exception))
        {
            return IconSourceDescriptor.Unknown;
        }
    }

    private IconExtractionResult ExtractIconPixels(
        string normalizedPath,
        string? freshResolvedTargetPath,
        string? fallbackResolvedTargetPath,
        IconSourceDescriptor explicitIcon,
        bool freshResolutionFailed,
        CancellationToken cancellationToken)
    {
        Exception? failure = null;
        var isDegraded = false;
        if (normalizedPath.EndsWith(
                ".lnk",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var explicitPixels = _iconExtractor.ExtractExplicitLinkIcon(
                    normalizedPath,
                    explicitIcon,
                    IconSize);
                if (explicitPixels is not null)
                {
                    return new IconExtractionResult(
                        explicitPixels,
                        null,
                        IsDegraded: false,
                        IsCacheable: explicitIcon.IsReliable);
                }

                if (explicitIcon.HasExplicitIcon || !explicitIcon.IsReliable)
                {
                    isDegraded = true;
                }
            }
            catch (Exception exception) when (
                IsExtractionFailure(exception)
                && exception is not OperationCanceledException)
            {
                failure = exception;
                if (explicitIcon.HasExplicitIcon || !explicitIcon.IsReliable)
                {
                    isDegraded = true;
                }
            }
        }

        if (freshResolvedTargetPath is not null)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolvedIcon = _iconExtractor.ExtractShellIcon(
                    freshResolvedTargetPath,
                    IconSize);
                if (resolvedIcon is not null)
                {
                    return new IconExtractionResult(
                        resolvedIcon,
                        null,
                        isDegraded,
                        IsCacheable:
                            explicitIcon.IsReliable && !isDegraded);
                }

                isDegraded = true;
            }
            catch (Exception exception) when (
                IsExtractionFailure(exception)
                && exception is not OperationCanceledException)
            {
                failure = exception;
                isDegraded = true;
            }
        }

        if (fallbackResolvedTargetPath is not null)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fallbackIcon = _iconExtractor.ExtractShellIcon(
                    fallbackResolvedTargetPath,
                    IconSize);
                if (fallbackIcon is not null)
                {
                    return new IconExtractionResult(
                        fallbackIcon,
                        null,
                        IsDegraded: true,
                        IsCacheable: false);
                }

                isDegraded = true;
            }
            catch (Exception exception) when (
                IsExtractionFailure(exception)
                && exception is not OperationCanceledException)
            {
                failure = exception;
                isDegraded = true;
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
                    null,
                    isDegraded || freshResolutionFailed,
                    IsCacheable:
                        explicitIcon.IsReliable
                        && !isDegraded
                        && !freshResolutionFailed);
            }

            isDegraded = true;
        }
        catch (Exception exception) when (
            IsExtractionFailure(exception)
            && exception is not OperationCanceledException)
        {
            failure = exception;
            isDegraded = true;
        }

        return new IconExtractionResult(
            null,
            failure,
            isDegraded || freshResolutionFailed,
            IsCacheable: false);
    }

    private static Task<T> ExecuteShellWorkAsync<T>(
        Func<T> shellWork,
        CancellationToken cancellationToken)
        => StaTask.RunAsync(shellWork, cancellationToken);

    private static IconSourceDescriptor DescribeExplicitLinkIcon(
        string shortcutPath)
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
                return IconSourceDescriptor.None;
            }

            var iconPath = CanonicalizeExplicitIconPath(
                iconLocation.ToString(),
                shortcutPath);
            var resource = new FileInfo(iconPath);
            if (!resource.Exists)
            {
                throw new FileNotFoundException(
                    "The Shell Link explicit icon was not found.",
                    iconPath);
            }

            return new IconSourceDescriptor(
                iconPath,
                iconIndex,
                new DateTimeOffset(resource.LastWriteTimeUtc),
                resource.Length,
                IsReliable: true);
        }
        finally
        {
            NativeMethods.ReleaseComObject(shellLink);
        }
    }

    private static byte[]? ExtractExplicitLinkIcon(
        string shortcutPath,
        IconSourceDescriptor descriptor,
        int iconSize)
    {
        if (!descriptor.IsReliable)
        {
            descriptor = DescribeExplicitLinkIcon(shortcutPath);
        }

        if (!descriptor.HasExplicitIcon)
        {
            return null;
        }

        var iconPath = descriptor.ResourcePath!;
        var iconIndex = descriptor.IconIndex!.Value;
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

    private static string CanonicalizeExplicitIconPath(
        string iconPath,
        string shortcutPath)
    {
        var expandedPath = Environment.ExpandEnvironmentVariables(iconPath);
        if (!Path.IsPathFullyQualified(expandedPath))
        {
            expandedPath = Path.GetFullPath(
                expandedPath,
                Path.GetDirectoryName(shortcutPath)
                    ?? AppContext.BaseDirectory);
        }

        return WindowsTargetPathPolicy.TryNormalize(
                expandedPath,
                out var normalizedPath)
            ? normalizedPath
            : throw new ArgumentException(
                "The Shell Link icon path was invalid.",
                nameof(iconPath));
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
            if (bitmap == IntPtr.Zero)
            {
                return null;
            }

            var shellBitmap = ReadBitmapToRgba(bitmap);
            return NormalizeShellBitmap(
                shellBitmap.RgbaPixels,
                shellBitmap.Width,
                shellBitmap.Height);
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

    private static ShellBitmapPixels ReadBitmapToRgba(IntPtr bitmap)
    {
        var nativeBitmapSize = Marshal.SizeOf<NativeMethods.BITMAP>();
        var copiedBitmapBytes = NativeMethods.GetObjectW(
            bitmap,
            nativeBitmapSize,
            out var nativeBitmap);
        if (copiedBitmapBytes == 0)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "The Windows Shell bitmap dimensions were unavailable.");
        }

        if (copiedBitmapBytes != nativeBitmapSize)
        {
            throw new InvalidOperationException(
                "The Windows Shell bitmap metadata was incomplete.");
        }

        ValidateShellBitmapDimensions(
            nativeBitmap.bmWidth,
            nativeBitmap.bmHeight);
        if (nativeBitmap.bmPlanes != ShellBitmapPlanes
            || nativeBitmap.bmBitsPixel != ShellBitmapBitsPerPixel)
        {
            throw new InvalidOperationException(
                "The Windows Shell bitmap must be a 32-bit single-plane image.");
        }

        var stride = CalculateBitmapStride(
            nativeBitmap.bmWidth,
            nativeBitmap.bmBitsPixel);
        if (nativeBitmap.bmWidthBytes != stride)
        {
            throw new InvalidOperationException(
                "The Windows Shell bitmap stride did not match its dimensions.");
        }

        var dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "A screen device context was unavailable.");
        }

        try
        {
            var width = nativeBitmap.bmWidth;
            var height = nativeBitmap.bmHeight;
            var info = CreateBitmapInfo(width, height);
            var pixelBufferLength = checked(stride * height);
            if (info.Header.Width != width
                || Math.Abs((long)info.Header.Height) != height
                || info.Header.Planes != ShellBitmapPlanes
                || info.Header.BitCount != ShellBitmapBitsPerPixel
                || info.Header.Compression != BiRgb
                || info.Header.ImageSize != pixelBufferLength)
            {
                throw new InvalidOperationException(
                    "The Windows Shell bitmap request was invalid.");
            }

            var pixels = new byte[pixelBufferLength];
            var scanLineCount = checked(
                (int)Math.Abs((long)info.Header.Height));
            var copied = GetDIBits(
                dc,
                bitmap,
                0,
                checked((uint)scanLineCount),
                pixels,
                ref info,
                DibRgbColors);
            if (copied != scanLineCount)
            {
                throw new InvalidOperationException(
                    $"The Windows Shell bitmap copied {copied} of "
                    + $"{scanLineCount} scanlines.");
            }

            if (info.Header.ImageSize != pixelBufferLength
                || checked((long)copied * stride) != pixels.Length)
            {
                throw new InvalidOperationException(
                    "The Windows Shell bitmap copied an incomplete pixel "
                    + "buffer.");
            }

            return new ShellBitmapPixels(
                ConvertBgraToRgba(pixels),
                width,
                height);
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

    internal static byte[] NormalizeShellBitmap(
        byte[] rgbaPixels,
        int width,
        int height)
    {
        ArgumentNullException.ThrowIfNull(rgbaPixels);
        ValidateShellBitmapDimensions(width, height);
        var expectedLength = checked((int)((long)width * height * 4));
        if (rgbaPixels.Length != expectedLength)
        {
            throw new ArgumentException(
                "The RGBA buffer length does not match the bitmap dimensions.",
                nameof(rgbaPixels));
        }

        return width == IconSize && height == IconSize
            ? rgbaPixels
            : IconImageWriter.ResizeRgba(
                rgbaPixels,
                width,
                height,
                IconSize,
                IconSize);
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
            var png = await Task.Run(
                () => IconImageWriter.EncodePngAsync(
                    asset.RgbaPixels,
                    asset.Width,
                    asset.Height,
                    cancellationToken),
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

    private static IconFileIdentity DescribeFile(
        string normalizedPath,
        DateTimeOffset lastWriteUtc)
    {
        try
        {
            var file = new FileInfo(normalizedPath);
            if (file.Exists)
            {
                return new IconFileIdentity(
                    normalizedPath,
                    new DateTimeOffset(file.LastWriteTimeUtc),
                    file.Length);
            }
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException)
        {
        }

        return new IconFileIdentity(
            normalizedPath,
            lastWriteUtc,
            null);
    }

    private static IconFileIdentity? DescribeResolvedTarget(
        string? path,
        string sourcePath)
    {
        if (!WindowsTargetPathPolicy.TryNormalize(
                path,
                out var normalizedPath)
            || StringComparer.OrdinalIgnoreCase.Equals(
                normalizedPath,
                sourcePath))
        {
            return null;
        }

        return DescribeFile(normalizedPath, default);
    }

    private static IconSourceDescriptor NormalizeExplicitIconDescriptor(
        IconSourceDescriptor descriptor,
        string shortcutPath)
    {
        if (!descriptor.IsReliable)
        {
            return IconSourceDescriptor.Unknown;
        }

        if (descriptor.ResourcePath is null
            && descriptor.IconIndex is null
            && descriptor.LastWriteUtc is null
            && descriptor.Length is null)
        {
            return IconSourceDescriptor.None;
        }

        if (descriptor.ResourcePath is null
            || descriptor.IconIndex is null
            || descriptor.LastWriteUtc is null
            || descriptor.Length is null)
        {
            return IconSourceDescriptor.Unknown;
        }

        try
        {
            var iconPath = CanonicalizeExplicitIconPath(
                descriptor.ResourcePath!,
                shortcutPath);
            return new IconSourceDescriptor(
                iconPath,
                descriptor.IconIndex,
                descriptor.LastWriteUtc,
                descriptor.Length,
                IsReliable: true);
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is ArgumentException
            || exception is NotSupportedException)
        {
            return IconSourceDescriptor.Unknown;
        }
    }

    private static string BuildCacheIdentity(
        ShortcutIconResolution source)
    {
        var builder = new StringBuilder();
        AppendIdentityPart(
            builder,
            "source",
            source.Source.CacheIdentity);
        AppendIdentityPart(
            builder,
            "fresh-target",
            source.FreshTarget?.CacheIdentity ?? "none");
        AppendIdentityPart(
            builder,
            "fallback-target",
            source.FallbackTarget?.CacheIdentity ?? "none");
        AppendIdentityPart(
            builder,
            "explicit-icon",
            source.ExplicitIcon.CacheIdentity);
        return builder.ToString();
    }

    private static void AppendIdentityPart(
        StringBuilder builder,
        string name,
        string value)
    {
        if (builder.Length > 0)
        {
            builder.Append('\n');
        }

        builder.Append(name);
        builder.Append('=');
        builder.Append(value);
    }

    private string GetCachePath(string cacheIdentity)
    {
        var identityBytes = Encoding.UTF8.GetBytes(cacheIdentity);
        var identityHash = Convert.ToHexStringLower(
            SHA256.HashData(identityBytes));
        return Path.Combine(
            _iconCacheFolderPath,
            $"{identityHash}.{IconSize}.{ExtractionSourceVersion}.png");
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
                Planes = ShellBitmapPlanes,
                BitCount = ShellBitmapBitsPerPixel,
                Compression = BiRgb,
                ImageSize = checked((uint)(
                    CalculateBitmapStride(width, ShellBitmapBitsPerPixel)
                    * (long)height))
            }
        };

    private static int CalculateBitmapStride(
        int width,
        ushort bitsPerPixel)
    {
        var stride = (((long)width * bitsPerPixel) + 31) / 32 * 4;
        return checked((int)stride);
    }

    private static void ValidateShellBitmapDimensions(int width, int height)
    {
        if (width <= 0
            || width > MaximumShellBitmapDimension
            || height <= 0
            || height > MaximumShellBitmapDimension)
        {
            throw new ArgumentOutOfRangeException(
                width <= 0 || width > MaximumShellBitmapDimension
                    ? nameof(width)
                    : nameof(height),
                "Shell bitmap dimensions must be between 1 and 4096 pixels.");
        }

        if ((long)width * height > MaximumShellBitmapPixels)
        {
            throw new ArgumentOutOfRangeException(
                nameof(height),
                "The Shell bitmap exceeds the 16 million pixel limit.");
        }
    }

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

    private readonly record struct ShellBitmapPixels(
        byte[] RgbaPixels,
        int Width,
        int Height);

    private readonly record struct IconExtractionResult(
        byte[]? Pixels,
        Exception? Exception,
        bool IsDegraded,
        bool IsCacheable);

    private readonly record struct IconFileIdentity(
        string Path,
        DateTimeOffset LastWriteUtc,
        long? Length)
    {
        public string CacheIdentity => string.Concat(
            Path.Trim().ToUpperInvariant(),
            "|write=",
            LastWriteUtc.UtcTicks.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            "|length=",
            Length?.ToString(
                System.Globalization.CultureInfo.InvariantCulture)
                ?? "unknown");
    }

    private readonly record struct ShortcutIconResolution(
        IconFileIdentity Source,
        IconFileIdentity? FreshTarget,
        IconFileIdentity? FallbackTarget,
        IconSourceDescriptor ExplicitIcon,
        bool FreshResolutionFailed);

    private sealed class NativeWindowsIconExtractor : IWindowsIconExtractor
    {
        public static NativeWindowsIconExtractor Instance { get; } = new();

        public IconSourceDescriptor DescribeExplicitIcon(
            string shortcutPath)
            => ShortcutIconService.DescribeExplicitLinkIcon(
                shortcutPath);

        public byte[]? ExtractExplicitLinkIcon(
            string shortcutPath,
            int iconSize)
            => ShortcutIconService.ExtractExplicitLinkIcon(
                shortcutPath,
                IconSourceDescriptor.Unknown,
                iconSize);

        public byte[]? ExtractExplicitLinkIcon(
            string shortcutPath,
            IconSourceDescriptor descriptor,
            int iconSize)
            => ShortcutIconService.ExtractExplicitLinkIcon(
                shortcutPath,
                descriptor,
                iconSize);

        public byte[]? ExtractShellIcon(string path, int iconSize)
            => ShortcutIconService.ExtractShellIcon(path, iconSize);

        public string? ResolveLinkTargetPath(string shortcutPath)
            => ShortcutIconService.ResolveLinkTargetPath(shortcutPath);
    }
}

internal interface IWindowsIconExtractor
{
    IconSourceDescriptor DescribeExplicitIcon(
        string shortcutPath)
        => IconSourceDescriptor.Unknown;

    Task<IconSourceDescriptor> DescribeExplicitIconAsync(
        string shortcutPath,
        CancellationToken cancellationToken)
        => StaTask.RunAsync(
            () => DescribeExplicitIcon(shortcutPath),
            cancellationToken);

    byte[]? ExtractExplicitLinkIcon(
        string shortcutPath,
        int iconSize);

    byte[]? ExtractExplicitLinkIcon(
        string shortcutPath,
        IconSourceDescriptor descriptor,
        int iconSize)
        => ExtractExplicitLinkIcon(
            shortcutPath,
            iconSize);

    byte[]? ExtractShellIcon(
        string path,
        int iconSize);

    string? ResolveLinkTargetPath(
        string shortcutPath)
        => null;
}

internal sealed record IconSourceDescriptor(
    string? ResourcePath,
    int? IconIndex,
    DateTimeOffset? LastWriteUtc,
    long? Length,
    bool IsReliable)
{
    public static IconSourceDescriptor None { get; } =
        new(null, null, null, null, IsReliable: true);

    public static IconSourceDescriptor Unknown { get; } =
        new(null, null, null, null, IsReliable: false);

    public bool HasExplicitIcon
        => IsReliable
        && ResourcePath is not null
        && IconIndex is not null
        && LastWriteUtc is not null
        && Length is not null;

    public string CacheIdentity
    {
        get
        {
            if (!IsReliable)
            {
                return "unknown";
            }

            if (!HasExplicitIcon)
            {
                return "none";
            }

            return string.Concat(
                ResourcePath!.Trim().ToUpperInvariant(),
                "|index=",
                IconIndex!.Value.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                "|write=",
                LastWriteUtc?.UtcTicks.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)
                    ?? "unknown",
                "|length=",
                Length?.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)
                    ?? "unknown");
        }
    }
}

internal sealed class ShortcutIconServiceTestHooks
{
    public Func<string, CancellationToken, Task<byte[]?>>?
        ReadCachedPixelsAsync { get; init; }
}
