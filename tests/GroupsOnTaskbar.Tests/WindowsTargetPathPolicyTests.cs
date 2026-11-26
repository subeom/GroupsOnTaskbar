using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Tests;

public sealed class WindowsTargetPathPolicyTests
{
    [Theory]
    [InlineData(@"C:\Apps\Editor.exe")]
    [InlineData(@"D:/Tools/App.lnk")]
    [InlineData(@"\\server\share\App.exe")]
    [InlineData(@"\\?\C:\Apps\Editor.exe")]
    [InlineData(@"\\?\UNC\server\share\App.exe")]
    public void Fully_qualified_Windows_paths_are_accepted(string path)
    {
        Assert.True(WindowsTargetPathPolicy.TryNormalize(path, out var normalized));
        Assert.False(string.IsNullOrWhiteSpace(normalized));
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative\u005cApp.exe")]
    [InlineData(@"C:relative\App.exe")]
    [InlineData(@"\rooted\App.exe")]
    [InlineData("/usr/local/bin/app")]
    public void Non_absolute_or_non_Windows_paths_are_rejected(string path)
    {
        Assert.False(WindowsTargetPathPolicy.TryNormalize(path, out _));
    }

    [Fact]
    public void Dot_segments_are_normalized_with_Windows_separators()
    {
        Assert.True(WindowsTargetPathPolicy.TryNormalize(@"C:\Apps\Preview\..\Editor\.\Editor.exe", out var normalized));
        Assert.Equal(@"C:\Apps\Editor\Editor.exe", normalized);
    }

    [Fact]
    public void Windows_comparison_is_case_insensitive()
    {
        Assert.True(WindowsTargetPathPolicy.AreEqual(@"C:\Apps\Editor.exe", @"c:\apps\editor.exe"));
    }
}
