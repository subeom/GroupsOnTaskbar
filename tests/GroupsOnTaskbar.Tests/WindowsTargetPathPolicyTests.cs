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

    [Theory]
    [InlineData(@"C:\..\Apps\Editor.exe", @"C:\Apps\Editor.exe")]
    [InlineData(@"\\server\share\..\..\App.exe", @"\\server\share\App.exe")]
    public void Parent_segments_are_clamped_at_the_root(string path, string expected)
    {
        Assert.True(WindowsTargetPathPolicy.TryNormalize(path, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(@"\\server\bad?share\App.exe")]
    [InlineData(@"\\server\..\App.exe")]
    [InlineData(@"\\server\.\App.exe")]
    [InlineData(@"\\\share\App.exe")]
    [InlineData(@"\\server\\App.exe")]
    [InlineData(@"\\?\UNC\server\bad?share\App.exe")]
    [InlineData(@"\\?\UNC\\share\App.exe")]
    [InlineData(@"\\?\UNC\server\\App.exe")]
    public void Invalid_UNC_server_or_share_components_are_rejected(string path)
    {
        Assert.False(WindowsTargetPathPolicy.TryNormalize(path, out _));
    }

    [Theory]
    [InlineData("C:\\Apps\\Editor\0.exe")]
    [InlineData("C:\\Apps\\Editor\u001F.exe")]
    [InlineData("\\\\ser\0ver\\share\\App.exe")]
    [InlineData("\\\\server\\sha\u0001re\\App.exe")]
    [InlineData("\\\\?\\UNC\\server\\share\\App\0.exe")]
    public void NUL_and_control_characters_are_rejected_anywhere(string path)
    {
        Assert.False(WindowsTargetPathPolicy.TryNormalize(path, out _));
    }

    [Fact]
    public void Windows_comparison_is_case_insensitive()
    {
        Assert.True(WindowsTargetPathPolicy.AreEqual(@"C:\Apps\Editor.exe", @"c:\apps\editor.exe"));
    }
}
