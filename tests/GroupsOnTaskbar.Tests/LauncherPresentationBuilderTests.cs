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
    public void Create_PreservesOriginalWindowsBindingExactly()
    {
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.PackagedApplication,
            @"C:\Program Files\Contoso\Contoso.exe",
            @"C:\Program Files\WindowsApps\Contoso.App_1.0.0_x64\Contoso.exe",
            "Contoso.App!App",
            "Contoso.App_1234567890abc");
        var shortcut = new AppShortcut(
            Guid.NewGuid(),
            "Contoso",
            0,
            new TargetPlatformBindings(binding, null));
        var group = TestConfiguration.Group(Guid.NewGuid(), "Work", shortcut);

        var presentation = LauncherPresentationBuilder.Create(
            TestConfiguration.V2(group),
            fileExists: _ => true);

        var projected = Assert.Single(Assert.Single(presentation.Groups).Shortcuts);
        Assert.Same(binding, projected.WindowsBinding);
        Assert.Equal(binding.Path, projected.TargetPath);
        Assert.Equal(WindowsTargetKind.PackagedApplication, projected.WindowsBinding.Kind);
        Assert.Equal(binding.LastVerifiedResolvedPath, projected.WindowsBinding.LastVerifiedResolvedPath);
        Assert.Equal(binding.AppUserModelId, projected.WindowsBinding.AppUserModelId);
        Assert.Equal(binding.PackageFamilyName, projected.WindowsBinding.PackageFamilyName);
    }

    [Theory]
    [InlineData(@"C:\Apps\Target.exe", WindowsTargetKind.Executable)]
    [InlineData(@"C:\Apps\Target.LNK", WindowsTargetKind.ShellLink)]
    public void ShortcutPresentation_LegacyConstructorDerivesEquivalentBinding(
        string targetPath,
        WindowsTargetKind expectedKind)
    {
        var id = Guid.NewGuid();
        var legacy = new ShortcutPresentation(id, "Target", targetPath, true);
        var binding = new WindowsTargetBinding(expectedKind, targetPath, null, null);
        var fromBinding = new ShortcutPresentation(id, "Target", binding, true);

        Assert.Equal(expectedKind, legacy.WindowsBinding.Kind);
        Assert.Equal(binding, legacy.WindowsBinding);
        Assert.Same(binding, fromBinding.WindowsBinding);
        Assert.Equal(legacy, fromBinding);
        Assert.Equal(legacy.GetHashCode(), fromBinding.GetHashCode());

        var (legacyId, displayName, legacyTargetPath, isAvailable) = legacy;
        Assert.Equal(id, legacyId);
        Assert.Equal("Target", displayName);
        Assert.Equal(targetPath, legacyTargetPath);
        Assert.True(isAvailable);
    }

    [Fact]
    public void ShortcutPresentation_EqualityIncludesWindowsBinding()
    {
        var id = Guid.NewGuid();
        const string targetPath = @"C:\Apps\Target.exe";
        var first = new ShortcutPresentation(
            id,
            "Target",
            new WindowsTargetBinding(
                WindowsTargetKind.PackagedApplication,
                targetPath,
                @"C:\Resolved\Target.exe",
                "Contoso.Target!Target",
                "Contoso.Target_123"),
            true);
        var second = new ShortcutPresentation(
            id,
            "Target",
            new WindowsTargetBinding(
                WindowsTargetKind.Executable,
                targetPath,
                targetPath,
                null),
            true);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.DisplayName, second.DisplayName);
        Assert.Equal(first.TargetPath, second.TargetPath);
        Assert.Equal(first.IsAvailable, second.IsAvailable);
        Assert.NotEqual(first, second);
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
    public void Create_WhenRequestedGroupOverridesPreviousSelection_SelectsRequested()
    {
        var initialId = Guid.Parse(
            "11111111-1111-1111-1111-111111111111");
        var previousId = Guid.Parse(
            "22222222-2222-2222-2222-222222222222");
        var brokerId = Guid.Parse(
            "33333333-3333-3333-3333-333333333333");
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(initialId, "Initial", 0, []),
                new AppGroup(previousId, "Previous", 1, []),
                new AppGroup(brokerId, "Broker", 2, [])
            ]);

        var initial = LauncherPresentationBuilder.Create(
            configuration,
            initialId,
            _ => true);
        var broker = LauncherPresentationBuilder.Create(
            configuration,
            brokerId,
            _ => true);

        Assert.Equal(initialId, initial.SelectedGroupId);
        Assert.Equal(brokerId, broker.SelectedGroupId);
    }

    [Fact]
    public void Create_WhenRequestedGroupIsMissing_DoesNotFallback()
    {
        var requestedId = Guid.Parse(
            "99999999-9999-9999-9999-999999999999");
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    "Unrelated",
                    0,
                    [])
            ]);

        var presentation = LauncherPresentationBuilder.Create(
            configuration,
            previousSelectedGroupId: configuration.Groups[0].Id,
            fileExists: _ => true,
            requestedGroupId: requestedId);

        Assert.Single(presentation.Groups);
        Assert.Null(presentation.SelectedGroupId);
        Assert.Equal(
            requestedId,
            presentation.MissingRequestedGroupId);
        Assert.True(presentation.IsMissingRequestedGroup);
        Assert.False(presentation.HasShortcuts);
        Assert.Null(presentation.SelectedGroup);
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
    }

    [Fact]
    public void GroupPresentation_WithShortcutsSnapshotsMutableReplacement()
    {
        var originalShortcut = new ShortcutPresentation(
            Guid.NewGuid(),
            "Original",
            @"C:\Apps\Original.exe",
            true);
        var replacement = originalShortcut with { DisplayName = "Replacement" };
        var shortcuts = new List<ShortcutPresentation> { replacement };
        var presentation = new GroupPresentation(
            Guid.NewGuid(),
            "Work",
            "Work.lnk",
            [originalShortcut]);

        var updated = presentation with { Shortcuts = shortcuts };
        shortcuts[0] = originalShortcut;
        shortcuts.Add(originalShortcut);

        Assert.Equal(replacement, Assert.Single(updated.Shortcuts));
        Assert.Equal(originalShortcut, Assert.Single(presentation.Shortcuts));
        Assert.IsType<System.Collections.ObjectModel.ReadOnlyCollection<ShortcutPresentation>>(
            updated.Shortcuts);
        var exposedShortcuts =
            Assert.IsAssignableFrom<IList<ShortcutPresentation>>(updated.Shortcuts);
        Assert.Throws<NotSupportedException>(() => exposedShortcuts[0] = originalShortcut);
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
    }

    [Fact]
    public void LauncherPresentation_WithGroupsSnapshotsMutableReplacement()
    {
        var selectedGroupId = Guid.NewGuid();
        var originalGroup = new GroupPresentation(
            selectedGroupId,
            "Original",
            "Original.lnk",
            []);
        var replacement = new GroupPresentation(
            selectedGroupId,
            "Replacement",
            "Replacement.lnk",
            []);
        var groups = new List<GroupPresentation> { replacement };
        var presentation = new LauncherPresentation([originalGroup], selectedGroupId);

        var updated = presentation with { Groups = groups };
        groups[0] = originalGroup;
        groups.Add(originalGroup);

        Assert.Equal(replacement, Assert.Single(updated.Groups));
        Assert.Equal(originalGroup, Assert.Single(presentation.Groups));
        Assert.IsType<System.Collections.ObjectModel.ReadOnlyCollection<GroupPresentation>>(
            updated.Groups);
        var exposedGroups = Assert.IsAssignableFrom<IList<GroupPresentation>>(updated.Groups);
        Assert.Throws<NotSupportedException>(() => exposedGroups[0] = originalGroup);
    }

    [Fact]
    public void GroupPresentation_IndependentlyConstructedEquivalentSnapshotsAreEqual()
    {
        var groupId = Guid.NewGuid();
        var firstShortcutId = Guid.NewGuid();
        var secondShortcutId = Guid.NewGuid();

        var first = new GroupPresentation(
            groupId,
            "Work",
            "Work.lnk",
            [
                new ShortcutPresentation(firstShortcutId, "One", @"C:\Apps\One.exe", true),
                new ShortcutPresentation(secondShortcutId, "Two", @"C:\Apps\Two.exe", false)
            ]);
        var second = new GroupPresentation(
            groupId,
            "Work",
            "Work.lnk",
            [
                new ShortcutPresentation(firstShortcutId, "One", @"C:\Apps\One.exe", true),
                new ShortcutPresentation(secondShortcutId, "Two", @"C:\Apps\Two.exe", false)
            ]);
        var reversed = new GroupPresentation(
            groupId,
            "Work",
            "Work.lnk",
            [second.Shortcuts[1], second.Shortcuts[0]]);
        var changedScalar = second with { EntryFileName = "Other.lnk" };

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, reversed);
        Assert.NotEqual(first, changedScalar);
    }

    [Fact]
    public void LauncherPresentation_IndependentlyConstructedEquivalentSnapshotsAreEqual()
    {
        var selectedGroupId = Guid.NewGuid();
        var otherGroupId = Guid.NewGuid();

        GroupPresentation CreateGroup(Guid id, string name) =>
            new(
                id,
                name,
                $"{name}.lnk",
                [new ShortcutPresentation(id, $"{name} target", $@"C:\Apps\{name}.exe", true)]);

        var first = new LauncherPresentation(
            [CreateGroup(selectedGroupId, "Selected"), CreateGroup(otherGroupId, "Other")],
            selectedGroupId);
        var second = new LauncherPresentation(
            [CreateGroup(selectedGroupId, "Selected"), CreateGroup(otherGroupId, "Other")],
            selectedGroupId);
        var reversed = new LauncherPresentation(
            [second.Groups[1], second.Groups[0]],
            selectedGroupId);
        var changedSelection = second with { SelectedGroupId = otherGroupId };

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, reversed);
        Assert.NotEqual(first, changedSelection);
    }

    [Fact]
    public void GroupPresentation_LegacyConstructorAndThreeElementDeconstructionRemainCompatible()
    {
        var id = Guid.NewGuid();
        var shortcut = new ShortcutPresentation(
            Guid.NewGuid(),
            "Target",
            @"C:\Apps\Target.exe",
            true);
        var replacement = shortcut with { DisplayName = "Replacement" };
        var shortcuts = new List<ShortcutPresentation> { shortcut };

        var presentation = new GroupPresentation(id, "Work", shortcuts);
        shortcuts[0] = replacement;

        Assert.Equal(id, presentation.Id);
        Assert.Equal("Work", presentation.Name);
        Assert.Empty(presentation.EntryFileName);
        Assert.Equal(shortcut, Assert.Single(presentation.Shortcuts));

        var (legacyId, legacyName, legacyShortcuts) = presentation;
        Assert.Equal(id, legacyId);
        Assert.Equal("Work", legacyName);
        Assert.Same(presentation.Shortcuts, legacyShortcuts);

        var (currentId, currentName, currentEntryFileName, currentShortcuts) = presentation;
        Assert.Equal(id, currentId);
        Assert.Equal("Work", currentName);
        Assert.Empty(currentEntryFileName);
        Assert.Same(presentation.Shortcuts, currentShortcuts);

        var exposedShortcuts =
            Assert.IsAssignableFrom<IList<ShortcutPresentation>>(presentation.Shortcuts);
        Assert.Throws<NotSupportedException>(() => exposedShortcuts[0] = replacement);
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
    public void CollectionInitSetters_WhenValueIsNull_ThrowArgumentNullException()
    {
        var presentation = new LauncherPresentation([], null);
        var group = new GroupPresentation(Guid.NewGuid(), "Work", []);

        Assert.Throws<ArgumentNullException>(
            () => _ = presentation with { Groups = null! });
        Assert.Throws<ArgumentNullException>(
            () => _ = group with { Shortcuts = null! });
    }

    [Fact]
    public void Create_WhenConfigurationIsNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => LauncherPresentationBuilder.Create(null!, fileExists: path => true));
    }
}
