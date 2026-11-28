using GroupsOnTaskbar.App.Services;

namespace GroupsOnTaskbar.Tests;

public sealed class ShortcutIconStaticContractTests
{
    [Fact]
    public async Task Png_encoding_uses_WIC_on_Windows_and_portable_fallback()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "IconImageWriter.cs"));

        Assert.Contains("#if WINDOWS", source, StringComparison.Ordinal);
        Assert.Contains(
            "SoftwareBitmap",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "BitmapEncoder.PngEncoderId",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "EncodePngPortableAsync",
            source,
            StringComparison.Ordinal);

        var png = await IconImageWriter.EncodePngAsync(
            new byte[] { 0x20, 0x40, 0x60, 0xff },
            1,
            1);

        Assert.Equal(
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 },
            png[..8]);
    }

    [Fact]
    public void Shortcut_icon_extraction_prefers_resolved_target_before_link_shell()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "ShortcutIconService.cs"));
        var methodStart = source.IndexOf(
            "IconExtractionResult ExtractIconPixels(",
            StringComparison.Ordinal);
        var methodEnd = source.IndexOf(
            "private static IconSourceDescriptor DescribeExplicitLinkIcon(",
            methodStart,
            StringComparison.Ordinal);
        Assert.True(methodStart >= 0 && methodEnd > methodStart);
        var method = source[methodStart..methodEnd];
        var explicitCall = method.IndexOf(
            "_iconExtractor.ExtractExplicitLinkIcon(",
            StringComparison.Ordinal);
        Assert.True(explicitCall >= 0);
        var freshCall = method.IndexOf(
            "_iconExtractor.ExtractShellIcon(",
            explicitCall,
            StringComparison.Ordinal);
        Assert.True(freshCall > explicitCall);
        var fallbackCall = method.IndexOf(
            "_iconExtractor.ExtractShellIcon(",
            freshCall + 1,
            StringComparison.Ordinal);
        Assert.True(fallbackCall > freshCall);
        var originalCall = method.IndexOf(
            "_iconExtractor.ExtractShellIcon(",
            fallbackCall + 1,
            StringComparison.Ordinal);

        Assert.True(originalCall > fallbackCall);
        Assert.Contains(
            "freshResolvedTargetPath,",
            method.AsSpan(
                freshCall,
                fallbackCall - freshCall).ToString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "fallbackResolvedTargetPath,",
            method.AsSpan(
                fallbackCall,
                originalCall - fallbackCall).ToString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "normalizedPath,",
            method.AsSpan(originalCall).ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Shortcut_icon_extraction_has_internal_seam_and_cache_version()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "ShortcutIconService.cs"));

        Assert.Contains(
            "internal interface IWindowsIconExtractor",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "public interface IWindowsIconExtractor",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"shell-image-v6\"",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"shell-image-v5\"",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"shell-image-v4\"",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"shell-image-v3\"",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"shell-image-v2\"",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "internal sealed record IconSourceDescriptor",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "DescribeExplicitIconAsync(",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "ResolveShortcutIconAsync(",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "bool IsDegraded",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "bool IsCacheable",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "if (extraction.IsCacheable)",
            source,
            StringComparison.Ordinal);
        Assert.Matches(
            @"ExtractShellIcon\(\s*freshResolvedTargetPath,\s*IconSize\)",
            source);
        Assert.Matches(
            @"ExtractShellIcon\(\s*fallbackResolvedTargetPath,\s*IconSize\)",
            source);
        Assert.Matches(
            @"ExtractShellIcon\(\s*normalizedPath,\s*IconSize\)",
            source);
    }

    [Fact]
    public void Shortcut_icon_metadata_is_resolved_before_cache_lookup()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "ShortcutIconService.cs"));
        var resolutionCall = source.IndexOf(
            "var source = await ResolveShortcutIconAsync(",
            StringComparison.Ordinal);
        var cacheIdentity = source.IndexOf(
            "BuildCacheIdentity(source)",
            resolutionCall,
            StringComparison.Ordinal);
        var cacheRead = source.IndexOf(
            "ReadCachedPixelsAsync",
            cacheIdentity,
            StringComparison.Ordinal);

        Assert.True(resolutionCall >= 0);
        Assert.True(cacheIdentity > resolutionCall);
        Assert.True(cacheRead > cacheIdentity);
        Assert.Contains(
            "if (source.ExplicitIcon.IsReliable)",
            source.AsSpan(cacheIdentity, cacheRead - cacheIdentity).ToString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "fresh-target",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "fallback-target",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "explicit-icon",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "source.Source.CacheIdentity",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "LastWriteUtc.UtcTicks",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "Length?.ToString",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Shell_bitmap_read_uses_object_dimensions_and_complete_scanlines()
    {
        var shortcutIconSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "ShortcutIconService.cs"));
        var nativeMethodsSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Interop",
            "NativeMethods.cs"));

        Assert.Contains(
            "NativeMethods.GetObjectW",
            shortcutIconSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "copied != scanLineCount",
            shortcutIconSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "info.Header.ImageSize != pixelBufferLength",
            shortcutIconSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "nativeBitmap.bmWidthBytes != stride",
            shortcutIconSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "NormalizeShellBitmap(",
            shortcutIconSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "IconImageWriter.ResizeRgba",
            shortcutIconSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "internal struct BITMAP",
            nativeMethodsSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "GetObjectW(",
            nativeMethodsSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Shortcut_icon_shell_work_is_dispatched_to_an_STA_worker()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "ShortcutIconService.cs"));
        var workerSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "StaTask.cs"));

        Assert.Contains(
            "internal static class StaTask",
            workerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "_thread.SetApartmentState(ApartmentState.STA);",
            workerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "TaskCompletionSource<T>",
            workerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "internal const int BoundedCapacity = 64",
            workerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "internal const int WorkerCount = 1",
            workerSource,
            StringComparison.Ordinal);
        Assert.Matches(
            @"new\s+BlockingCollection<IStaWorkItem>\s*\(\s*new ConcurrentQueue<IStaWorkItem>\(\),\s*BoundedCapacity\)",
            workerSource.Replace("\r\n", "\n"));
        Assert.Matches(
            @"private readonly SemaphoreSlim\s+_capacity\s*=\s*new\(\s*BoundedCapacity,\s*BoundedCapacity\)",
            workerSource);
        Assert.Contains(
            "_capacity.WaitAsync(cancellationToken)",
            workerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "_queue.Add(workItem)",
            workerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "_capacity.Release();",
            workerSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain("TryAdd", workerSource, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "queue is full",
            workerSource,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "WindowsStaWorker.Instance.RunAsync",
            workerSource,
            StringComparison.Ordinal);
        Assert.Equal(
            1,
            workerSource.Split(
                "new Thread(",
                StringSplitOptions.None).Length - 1);
        var runAsync = workerSource.IndexOf(
            "public static async Task<T> RunAsync<T>",
            StringComparison.Ordinal);
        var workItem = workerSource.IndexOf(
            "private interface IStaWorkItem",
            runAsync,
            StringComparison.Ordinal);
        Assert.True(runAsync >= 0 && workItem > runAsync);
        Assert.DoesNotContain(
            "new Thread(",
            workerSource[runAsync..workItem],
            StringComparison.Ordinal);
        Assert.Matches(
            @"await\s+ExecuteShellWorkAsync\(\s*\(\)\s*=>\s*_iconExtractor\.ResolveLinkTargetPath",
            serviceSource);
        Assert.Matches(
            @"await\s+ExecuteShellWorkAsync\(\s*\(\)\s*=>\s*_iconExtractor\.DescribeExplicitIcon",
            serviceSource);
        Assert.Matches(
            @"await\s+ExecuteShellWorkAsync\(\s*\(\)\s*=>\s*ExtractIconPixels",
            serviceSource);
        Assert.Contains(
            "StaTask.RunAsync(shellWork, cancellationToken)",
            serviceSource,
            StringComparison.Ordinal);
    }
}
