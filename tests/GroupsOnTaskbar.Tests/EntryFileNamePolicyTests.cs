using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Tests;

public sealed class EntryFileNamePolicyTests
{
    private static readonly Guid GroupId =
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Fact]
    public void CreateFileName_UsesSanitizedNameAndShortGuid()
    {
        var fileName = EntryFileNamePolicy.CreateFileName(
            GroupId,
            "  Work: Tools?.  ");

        Assert.Equal("Work_ Tools_-0f8fad5b.lnk", fileName);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("CLOCK$")]
    [InlineData("CONIN$.settings")]
    [InlineData("CONOUT$.lnk")]
    [InlineData("PRN")]
    [InlineData("AUX")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("LPT9.settings")]
    [InlineData("COM¹")]
    [InlineData("COM²")]
    [InlineData("COM³")]
    [InlineData("LPT¹")]
    [InlineData("LPT²")]
    [InlineData("LPT³")]
    public void CreateFileName_PrefixesEveryReservedDeviceStem(string name)
    {
        Assert.StartsWith(
            "Taskbar Group-",
            EntryFileNamePolicy.CreateFileName(GroupId, name),
            StringComparison.Ordinal);
    }

    [Fact]
    public void CreateFileName_ReplacesControlCharacters()
    {
        var fileName = EntryFileNamePolicy.CreateFileName(
            GroupId,
            "Work\u0000Tools\u001f");

        Assert.DoesNotContain('\0', fileName);
        Assert.DoesNotContain('\u001f', fileName);
        Assert.True(EntryFileNamePolicy.IsValidFileName(fileName));
    }

    [Fact]
    public void CreateFileName_UsesFullGuidForCaseInsensitiveShortCollision()
    {
        var secondId = Guid.Parse("0f8fad5b-ffff-ffff-ffff-ffffffffffff");
        var first = EntryFileNamePolicy.CreateFileName(GroupId, "Work");

        var second = EntryFileNamePolicy.CreateFileName(
            secondId,
            "work",
            [first.ToUpperInvariant()]);

        Assert.Equal($"work-{secondId:N}.lnk", second);
    }

    [Fact]
    public void CreateFileName_ReservesManagerFileName()
    {
        var fileName = EntryFileNamePolicy.CreateFileName(
            GroupId,
            "Taskbar Groups Manager");

        Assert.Equal(
            EntryFileNamePolicy.ManagerFileName,
            "Taskbar Groups Manager.lnk");
        Assert.NotEqual(
            EntryFileNamePolicy.ManagerFileName,
            fileName,
            StringComparer.OrdinalIgnoreCase);
        Assert.True(
            EntryFileNamePolicy.IsValidGroupFileName(fileName));
    }

    [Theory]
    [InlineData("Taskbar Groups Manager.lnk")]
    [InlineData("TASKBAR GROUPS MANAGER.LNK")]
    public void IsValidGroupFileName_RejectsReservedManagerFileName(
        string fileName)
    {
        Assert.True(EntryFileNamePolicy.IsValidFileName(fileName));
        Assert.False(EntryFileNamePolicy.IsValidGroupFileName(fileName));
        Assert.True(EntryFileNamePolicy.IsManagerFileName(fileName));
    }

    [Fact]
    public void CreateFileName_RejectsCollisionOfShortAndFullNames()
    {
        var shortName = EntryFileNamePolicy.CreateFileName(GroupId, "Work");
        var fullName = $"Work-{GroupId:N}.lnk";

        Assert.Throws<InvalidOperationException>(
            () => EntryFileNamePolicy.CreateFileName(
                GroupId,
                "work",
                [shortName, fullName.ToUpperInvariant()]));
    }

    [Fact]
    public void CreateFileName_TruncatesWithoutSplittingSurrogatePair()
    {
        var fileName = EntryFileNamePolicy.CreateFileName(
            GroupId,
            string.Concat(Enumerable.Repeat("\U0001F600", 130)));

        Assert.Equal(255, fileName.Length);
        Assert.False(fileName.EndsWith("\ud83d", StringComparison.Ordinal));
        Assert.True(EntryFileNamePolicy.IsValidFileName(fileName));
    }

    [Fact]
    public void ResolveStoredFileName_PreservesExistingValue()
    {
        const string existing = "Stored.Name.lnk";

        Assert.Same(
            existing,
            EntryFileNamePolicy.ResolveStoredFileName(existing, "Renamed"));
    }

    [Theory]
    [InlineData("CLOCK$.lnk")]
    [InlineData("CONIN$.settings.lnk")]
    [InlineData("CONOUT$.lnk")]
    [InlineData("COM¹.lnk")]
    [InlineData("LPT³.preview.lnk")]
    [InlineData("bad\0.lnk")]
    [InlineData("bad?.lnk")]
    public void IsValidFileName_RejectsWindowsInvalidNames(string fileName)
    {
        Assert.False(EntryFileNamePolicy.IsValidFileName(fileName));
    }
}
