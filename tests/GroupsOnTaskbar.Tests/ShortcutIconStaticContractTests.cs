namespace GroupsOnTaskbar.Tests;

public sealed class ShortcutIconStaticContractTests
{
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
            "private static byte[]? ExtractExplicitLinkIcon(",
            methodStart,
            StringComparison.Ordinal);
        Assert.True(methodStart >= 0 && methodEnd > methodStart);
        var method = source[methodStart..methodEnd];
        var explicitCall = method.IndexOf(
            "_iconExtractor.ExtractExplicitLinkIcon(",
            StringComparison.Ordinal);
        Assert.True(explicitCall >= 0);
        var resolvedCall = method.IndexOf(
            "_iconExtractor.ExtractShellIcon(",
            explicitCall,
            StringComparison.Ordinal);
        Assert.True(resolvedCall > explicitCall);
        var originalCall = method.IndexOf(
            "_iconExtractor.ExtractShellIcon(",
            resolvedCall + 1,
            StringComparison.Ordinal);

        Assert.True(originalCall > resolvedCall);
        Assert.Contains(
            "resolvedTargetPath,",
            method.AsSpan(resolvedCall, originalCall - resolvedCall).ToString(),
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
            "\"shell-image-v3\"",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"shell-image-v2\"",
            source,
            StringComparison.Ordinal);
        Assert.Matches(
            @"ExtractShellIcon\(\s*resolvedTargetPath,\s*IconSize\)",
            source);
        Assert.Matches(
            @"ExtractShellIcon\(\s*normalizedPath,\s*IconSize\)",
            source);
    }
}
