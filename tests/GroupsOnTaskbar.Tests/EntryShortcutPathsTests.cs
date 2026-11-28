using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Tests;

public sealed class EntryShortcutPathsTests
{
    private static readonly Guid GroupId =
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Fact]
    public void CreateFileName_RemainsStableWhenResolvedAfterRename()
    {
        var original = EntryShortcutPaths.CreateFileName(GroupId, "Work");
        var renamed = EntryShortcutPaths.CreateFileName(GroupId, "Writing");

        Assert.NotEqual(original, renamed);
        Assert.Equal(
            original,
            EntryShortcutPaths.ResolveStoredFileName(original, "Writing"));
    }

    [Fact]
    public void CreateFileName_SanitizesWindowsPathComponents()
    {
        var fileName = EntryShortcutPaths.CreateFileName(
            GroupId,
            "  CON:Work?.  ");

        Assert.DoesNotContain('<', fileName);
        Assert.DoesNotContain(':', fileName);
        Assert.DoesNotContain('?', fileName);
        Assert.Equal("CON_Work_-0f8fad5b.lnk", fileName);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("PRN.txt")]
    [InlineData("COM1")]
    [InlineData("LPT9.settings")]
    public void CreateFileName_PrefixesReservedWindowsNames(string name)
    {
        var fileName = EntryShortcutPaths.CreateFileName(GroupId, name);

        Assert.StartsWith("Taskbar Group-", fileName, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateFileName_IsAtMost255Utf16CodeUnits()
    {
        var fileName = EntryShortcutPaths.CreateFileName(
            GroupId,
            string.Concat(Enumerable.Repeat("A", 400)));

        Assert.True(fileName.Length <= 255);
        Assert.EndsWith("-0f8fad5b.lnk", fileName, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"[ .]\.lnk$", fileName);
    }

    [Fact]
    public void CreateFileName_UsesFullGuidWhenShortIdCollides()
    {
        var secondId = Guid.Parse("0f8fad5b-ffff-ffff-ffff-ffffffffffff");
        var first = EntryShortcutPaths.CreateFileName(GroupId, "Work");

        var second = EntryShortcutPaths.CreateFileName(
            secondId,
            "work",
            [first]);

        Assert.Equal(
            $"work-{secondId:N}.lnk",
            second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void DefaultPaths_UseInjectedPerUserRoots()
    {
        var localRoot = Path.Combine("root", "local");
        var roamingRoot = Path.Combine("root", "roaming");

        Assert.Equal(
            Path.Combine(
                localRoot,
                "Programs",
                "Taskbar Groups",
                "GroupsOnTaskbar.App.exe"),
            EntryShortcutPaths.GetDefaultRuntimeExecutablePath(localRoot));
        Assert.Equal(
            Path.Combine(
                roamingRoot,
                "Microsoft",
                "Windows",
                "Start Menu",
                "Programs",
                "Taskbar Groups"),
            EntryShortcutPaths.GetDefaultStartFolderPath(roamingRoot));
    }

    [Fact]
    public void ManagerFileName_MatchesCorePolicyAlias()
    {
        Assert.Equal(
            EntryFileNamePolicy.ManagerFileName,
            EntryShortcutPaths.ManagerFileName);
    }
}
