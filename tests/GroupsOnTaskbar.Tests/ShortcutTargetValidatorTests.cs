using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class ShortcutTargetValidatorTests
{
    [Theory]
    [InlineData(
        @"C:\Links\Preview\..\App.lnk",
        WindowsTargetKind.ShellLink)]
    [InlineData(
        @"C:\Links\App.lnk\.",
        WindowsTargetKind.ShellLink)]
    [InlineData(
        @"C:\Tools\..\App.exe",
        WindowsTargetKind.Executable)]
    public void ClassifyPath_NormalizesBeforeClassifying(
        string path,
        WindowsTargetKind expectedKind)
    {
        var kind = ShortcutTargetValidator.ClassifyPath(path);

        Assert.Equal(expectedKind, kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"relative\App.exe")]
    [InlineData(@"\rooted\App.lnk")]
    [InlineData("/not/windows/App.exe")]
    [InlineData(@"C:\Apps\App.cmd")]
    public void ClassifyPath_WhenPathCannotBeClassified_ThrowsArgumentException(string? path)
    {
        var exception = Assert.Throws<ArgumentException>(
            () => ShortcutTargetValidator.ClassifyPath(path!));

        Assert.Equal("targetPath", exception.ParamName);
    }

    [Theory]
    [InlineData(@"C:\Apps\Paint.exe", true)]
    [InlineData(@"C:\Apps\Paint.lnk", true)]
    [InlineData(@"C:\Apps\Paint.cmd", false)]
    public void IsSupportedExtension_ReturnsExpectedResult(string path, bool expected)
    {
        var result = ShortcutTargetValidator.IsSupportedExtension(path);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ValidateForAdd_WhenFileDoesNotExist_ReturnsMissingFileIssue()
    {
        var issues = ShortcutTargetValidator.ValidateForAdd(
            @"C:\Apps\Paint.exe",
            [],
            _ => false);

        var issue = Assert.Single(issues);
        Assert.Equal("targetPath", issue.Field);
        Assert.Equal("The selected target does not exist.", issue.Message);
    }

    [Fact]
    public void ValidateForAdd_WhenTargetAlreadyExists_ReturnsDuplicateIssue()
    {
        var issues = ShortcutTargetValidator.ValidateForAdd(
            @"C:\Apps\.\Paint.exe",
            [@"C:\Apps\Paint.exe"],
            _ => true);

        var issue = Assert.Single(issues);
        Assert.Equal("targetPath", issue.Field);
        Assert.Equal("The selected target is already in this group.", issue.Message);
    }

    [Fact]
    public void ValidateForAdd_WhenPathIsRelative_ReturnsAbsolutePathIssue()
    {
        var issues = ShortcutTargetValidator.ValidateForAdd(
            @"Paint.exe",
            [],
            _ => true);

        var issue = Assert.Single(issues);
        Assert.Equal("targetPath", issue.Field);
        Assert.Equal("The selected target must use an absolute path.", issue.Message);
    }
}
