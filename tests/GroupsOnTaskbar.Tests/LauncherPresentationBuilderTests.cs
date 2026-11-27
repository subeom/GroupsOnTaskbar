using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Presentation;

namespace GroupsOnTaskbar.Tests;

public sealed class LauncherPresentationBuilderTests
{
    [Fact]
    public void Create_ProjectsEveryGroupAndShortcutInStableOrderWithEntryFileNames()
    {
        var firstById = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var secondById = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var laterByOrder = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var firstShortcutId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var secondShortcutId = Guid.Parse("20000000-0000-0000-0000-000000000002");
        var laterShortcutId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var firstGroup = TestConfiguration.Group(
            firstById,
            "A group",
            0,
            TestConfiguration.WindowsShortcut(
                laterShortcutId,
                "Later",
                @"C:\Apps\Later.exe",
                order: 1),
            TestConfiguration.WindowsShortcut(
                secondShortcutId,
                "Second",
                @"C:\Apps\Second.exe",
                order: 0),
            TestConfiguration.WindowsShortcut(
                firstShortcutId,
                "First",
                @"C:\Apps\First.exe",
                order: 0)) with
        {
            EntryFileName = "A Entry.lnk"
        };
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    laterByOrder,
                    "Later group",
                    1,
                    "Later Entry.lnk",
                    [
                        new AppShortcut(
                            Guid.Parse("F03A0B97-4D73-48D2-9C3F-AEF2D3B6E722"),
                            "Later target",
                            @"C:\Apps\Later Group.exe",
                            0)
                    ],
                    GroupIconAppearance.Default),
                TestConfiguration.Group(secondById, "Second group", 0) with
                {
                    EntryFileName = "Second Entry.lnk"
                },
                firstGroup
            ]);

        var presentation = LauncherPresentationBuilder.Create(
            configuration,
            fileExists: path => !path.EndsWith("Second.exe", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(
            [firstById, secondById, laterByOrder],
            presentation.Groups.Select(group => group.Id));
        Assert.Equal(
            ["A Entry.lnk", "Second Entry.lnk", "Later Entry.lnk"],
            presentation.Groups.Select(group => group.EntryFileName));
        Assert.Equal(
            [firstShortcutId, secondShortcutId, laterShortcutId],
            presentation.Groups[0].Shortcuts.Select(shortcut => shortcut.Id));
        Assert.True(presentation.Groups[0].Shortcuts[0].IsAvailable);
        Assert.False(presentation.Groups[0].Shortcuts[1].IsAvailable);
        Assert.Equal(firstById, presentation.SelectedGroup?.Id);
        Assert.True(presentation.HasShortcuts);
    }

    [Fact]
    public void Create_WhenPreviousSelectionStillExists_PreservesSelectedGroup()
    {
        var browsersId = Guid.Parse("A219180E-31B4-44DA-A0D6-999441DAE0F1");
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(Guid.Parse("FF036C76-3FB6-4E74-BCA3-366C8B926538"), "Utilities", 0, []),
                new AppGroup(
                    browsersId,
                    "Browsers",
                    1,
                    [
                        new AppShortcut(
                            Guid.Parse("1A2E339F-048C-4A41-A309-ADDB72A4EF2C"),
                            "Edge",
                            @"C:\Apps\Edge.exe",
                            0)
                    ])
            ]);

        var presentation = LauncherPresentationBuilder.Create(configuration, browsersId, _ => true);

        Assert.Equal(browsersId, presentation.SelectedGroup?.Id);
        Assert.True(presentation.HasShortcuts);
    }

    [Fact]
    public void Create_WhenPreviousSelectionIsMissing_FallsBackToFirstOrderedGroup()
    {
        var firstGroupId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(Guid.Parse("90000000-0000-0000-0000-000000000001"), "Later by ID", 0, []),
                new AppGroup(Guid.Parse("00000000-0000-0000-0000-000000000001"), "Later by order", 1, []),
                new AppGroup(firstGroupId, "First by ID", 0, [])
            ]);

        var presentation = LauncherPresentationBuilder.Create(
            configuration,
            Guid.Parse("D52F1E27-578A-4493-9F76-B6852170286F"),
            _ => true);

        Assert.Equal(firstGroupId, presentation.SelectedGroup?.Id);
        Assert.False(presentation.HasShortcuts);
    }

    [Fact]
    public void Create_WhenSelectedGroupHasNoShortcuts_HasShortcutsIsFalse()
    {
        var emptyGroupId = Guid.Parse("F8421B98-BD0E-4E73-A4DD-7F4DE55CC650");
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(emptyGroupId, "Utilities", 0, []),
                new AppGroup(
                    Guid.Parse("E0DD291F-1F98-47E9-B4D8-4C2EA2C6FC32"),
                    "Browsers",
                    1,
                    [
                        new AppShortcut(
                            Guid.Parse("47FC4505-0090-4A7A-B4FB-D7A349369653"),
                            "Edge",
                            @"C:\Apps\Edge.exe",
                            0)
                    ])
            ]);

        var presentation = LauncherPresentationBuilder.Create(configuration, emptyGroupId, _ => true);

        Assert.Equal(emptyGroupId, presentation.SelectedGroup?.Id);
        Assert.False(presentation.HasShortcuts);
    }

    [Fact]
    public void Create_WhenConfigurationHasNoGroups_ReturnsEmptyPresentation()
    {
        var presentation = LauncherPresentationBuilder.Create(LauncherConfiguration.Empty, fileExists: _ => true);

        Assert.Empty(presentation.Groups);
        Assert.Null(presentation.SelectedGroup);
        Assert.False(presentation.HasShortcuts);
    }

    [Fact]
    public void Create_WhenTargetHasNoWindowsBinding_ThrowsInvalidOperationException()
    {
        var target = new AppShortcut(
            Guid.NewGuid(),
            "Mac only",
            0,
            new TargetPlatformBindings(
                null,
                new MacOsTargetBinding("/Applications/Mac Only.app", "com.example.mac-only", null)));
        var group = TestConfiguration.Group(Guid.NewGuid(), "Work", target);

        var exception = Assert.Throws<InvalidOperationException>(
            () => LauncherPresentationBuilder.Create(
                TestConfiguration.V2(group),
                fileExists: path => true));

        Assert.Contains(target.Id.ToString(), exception.Message);
    }

    [Fact]
    public void Create_SnapshotsConfigurationAndExposesReadOnlyCollections()
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "Target");
        var group = TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut);
        var groups = new[] { group };
        var configuration = TestConfiguration.V2(groups);

        var presentation = LauncherPresentationBuilder.Create(configuration, fileExists: path => true);
        var expectedGroup = presentation.Groups[0];
        var expectedShortcut = expectedGroup.Shortcuts[0];

        groups[0] = group with { Name = "Changed group" };
        group.Shortcuts[0] = shortcut with { DisplayName = "Changed target" };

        Assert.Equal("Group", presentation.Groups[0].Name);
        Assert.Equal("Target", presentation.Groups[0].Shortcuts[0].DisplayName);

        var projectedGroups = Assert.IsAssignableFrom<IList<GroupPresentation>>(presentation.Groups);
        var projectedShortcuts =
            Assert.IsAssignableFrom<IList<ShortcutPresentation>>(presentation.Groups[0].Shortcuts);
        Assert.Throws<NotSupportedException>(() =>
        {
            projectedGroups[0] = expectedGroup;
        });
        Assert.Throws<NotSupportedException>(() =>
        {
            projectedShortcuts[0] = expectedShortcut;
        });
    }

    [Fact]
    public void GroupPresentation_ConstructorSnapshotsMutableShortcutsAsReadOnlyList()
    {
        var shortcut = new ShortcutPresentation(
            Guid.NewGuid(),
            "Original",
            @"C:\Apps\Original.exe",
            true);
        var replacement = shortcut with { DisplayName = "Replacement" };
        var shortcuts = new List<ShortcutPresentation> { shortcut };

        var presentation = new GroupPresentation(
            Guid.NewGuid(),
            "Work",
            "Work.lnk",
            shortcuts);

        shortcuts[0] = replacement;
        shortcuts.Add(replacement);

        Assert.Equal(shortcut, Assert.Single(presentation.Shortcuts));

        var exposedShortcuts =
            Assert.IsAssignableFrom<IList<ShortcutPresentation>>(presentation.Shortcuts);
        Assert.Throws<NotSupportedException>(() => exposedShortcuts[0] = replacement);
        Assert.Null(
            typeof(GroupPresentation).GetProperty(nameof(GroupPresentation.Shortcuts))!.SetMethod);
    }

    [Fact]
    public void LauncherPresentation_ConstructorSnapshotsGroupsAndPreservesSelection()
    {
        var selectedGroupId = Guid.NewGuid();
        var selectedGroup = new GroupPresentation(
            selectedGroupId,
            "Selected",
            "Selected.lnk",
            [
                new ShortcutPresentation(
                    Guid.NewGuid(),
                    "Target",
                    @"C:\Apps\Target.exe",
                    true)
            ]);
        var replacementGroup = new GroupPresentation(
            Guid.NewGuid(),
            "Replacement",
            "Replacement.lnk",
            []);
        var groups = new List<GroupPresentation> { selectedGroup };

        var presentation = new LauncherPresentation(groups, selectedGroupId);

        groups[0] = replacementGroup;
        groups.Add(replacementGroup);

        Assert.Equal(selectedGroup, Assert.Single(presentation.Groups));
        Assert.Equal(selectedGroupId, presentation.SelectedGroupId);
        Assert.Same(selectedGroup, presentation.SelectedGroup);
        Assert.True(presentation.HasShortcuts);

        var exposedGroups = Assert.IsAssignableFrom<IList<GroupPresentation>>(presentation.Groups);
        Assert.Throws<NotSupportedException>(() => exposedGroups[0] = replacementGroup);
        Assert.Null(
            typeof(LauncherPresentation).GetProperty(nameof(LauncherPresentation.Groups))!.SetMethod);
    }

    [Fact]
    public void Constructors_WhenCollectionArgumentsAreNull_ThrowArgumentNullException()
    {
        Assert.Equal(
            "Shortcuts",
            Assert.Throws<ArgumentNullException>(
                () => new GroupPresentation(
                    Guid.NewGuid(),
                    "Work",
                    "Work.lnk",
                    null!)).ParamName);
        Assert.Equal(
            "Groups",
            Assert.Throws<ArgumentNullException>(
                () => new LauncherPresentation(null!, Guid.NewGuid())).ParamName);
    }

    [Fact]
    public void Create_WhenConfigurationIsNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => LauncherPresentationBuilder.Create(null!, fileExists: path => true));
    }
}
