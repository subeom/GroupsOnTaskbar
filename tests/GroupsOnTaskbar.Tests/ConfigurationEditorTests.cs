using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class ConfigurationEditorTests
{
    [Fact]
    public void MoveGroup_ReordersAndReindexesSortOrders_AndBoundaryMoveIsNoOp()
    {
        var alphaId = Guid.NewGuid();
        var betaId = Guid.NewGuid();
        var gammaId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(alphaId, "Alpha", 0),
            CreateGroup(betaId, "Beta", 1),
            CreateGroup(gammaId, "Gamma", 2));

        editor.MoveGroup(betaId, 1);

        var moved = editor.Snapshot;
        Assert.Equal([alphaId, gammaId, betaId], moved.Groups.Select(group => group.Id));
        Assert.Equal([0, 1, 2], moved.Groups.Select(group => group.SortOrder));
        AssertValid(editor);

        editor.MoveGroup(alphaId, -1);
        editor.MoveGroup(betaId, 5);

        var unchanged = editor.Snapshot;
        Assert.Equal([alphaId, gammaId, betaId], unchanged.Groups.Select(group => group.Id));
        Assert.Equal([0, 1, 2], unchanged.Groups.Select(group => group.SortOrder));
        AssertValid(editor);
    }

    [Fact]
    public void AddRenameDeleteGroup_TrimNamesAndReindexAfterDelete()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(firstId, "First", 0),
            CreateGroup(secondId, "Second", 1));

        var addedId = editor.AddGroup("  Utilities  ");
        editor.RenameGroup(secondId, "  Productivity  ");
        editor.DeleteGroup(firstId);

        var snapshot = editor.Snapshot;
        Assert.Equal(["Productivity", "Utilities"], snapshot.Groups.Select(group => group.Name));
        Assert.Equal([secondId, addedId], snapshot.Groups.Select(group => group.Id));
        Assert.Equal([0, 1], snapshot.Groups.Select(group => group.SortOrder));
        AssertValid(editor);
    }

    [Fact]
    public void AddGroup_UsesDisplayNameAndShortGeneratedIdInTheEntryFileName()
    {
        var editor = CreateEditor();

        var groupId = editor.AddGroup("Utilities");

        var group = Assert.Single(editor.Snapshot.Groups);
        Assert.Equal(
            $"Utilities-{groupId.ToString("N")[..8]}.lnk",
            group.EntryFileName);
        Assert.Equal("Utilities", group.Name);
        AssertValid(editor);
    }

    [Fact]
    public void AddGroup_UsesFullIdWhenItsShortFileNameIsOccupied()
    {
        var existingId = Guid.Parse("0f8fad5b-1111-1111-1111-111111111111");
        var addedId = Guid.Parse("0f8fad5b-ffff-ffff-ffff-ffffffffffff");
        var editor = new ConfigurationEditor(
            new LauncherConfiguration(
                LauncherConfiguration.CurrentSchemaVersion,
                [CreateGroup(existingId, "Work", 0)]),
            _ => true,
            () => addedId);

        var actualId = editor.AddGroup("work");

        var added = editor.Snapshot.Groups[1];
        Assert.Equal(addedId, actualId);
        Assert.Equal("work", added.Name);
        Assert.Equal($"work-{addedId:N}.lnk", added.EntryFileName);
        Assert.Equal(
            2,
            new HashSet<string>(
                editor.Snapshot.Groups.Select(group => group.EntryFileName),
                StringComparer.OrdinalIgnoreCase).Count);
        AssertValid(editor);
    }

    [Fact]
    public void AddShortcut_AssignsSequentialSortOrder_AndRejectsDuplicatePathIgnoringCase()
    {
        var groupId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(Guid.NewGuid(), "Tool A", @"C:\Apps\ToolA.exe", 0)));

        var addedShortcutId = editor.AddShortcut(groupId, "  Tool B  ", @"C:\Apps\Folder\..\ToolB.exe");

        var snapshot = editor.Snapshot;
        var group = Assert.Single(snapshot.Groups);
        Assert.Equal([0, 1], group.Shortcuts.Select(shortcut => shortcut.SortOrder));
        Assert.Equal(addedShortcutId, group.Shortcuts[1].Id);
        Assert.Equal("Tool B", group.Shortcuts[1].DisplayName);
        Assert.Equal(@"C:\Apps\ToolB.exe", group.Shortcuts[1].TargetPath);
        AssertValid(editor);

        var duplicate = Assert.Throws<ArgumentException>(() =>
            editor.AddShortcut(groupId, "Tool B copy", @"c:\apps\TOOLB.exe"));
        Assert.Contains("already in this group", duplicate.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddShortcut_AllowsSamePathInDifferentGroup()
    {
        var firstGroupId = Guid.NewGuid();
        var secondGroupId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(firstGroupId, "First", 0),
            CreateGroup(secondGroupId, "Second", 1));

        editor.AddShortcut(firstGroupId, "Shared", @"C:\Apps\Shared.exe");
        editor.AddShortcut(secondGroupId, "Shared", @"c:\apps\shared.exe");

        var snapshot = editor.Snapshot;
        Assert.All(snapshot.Groups, group => Assert.Single(group.Shortcuts));
        AssertValid(editor);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void AddShortcut_WhenTargetPathIsNullOrWhitespace_ThrowsArgumentException(
        string? targetPath)
    {
        var groupId = Guid.NewGuid();
        var editor = CreateEditor(CreateGroup(groupId, "Utilities", 0));

        var exception = Assert.Throws<ArgumentException>(
            () => editor.AddShortcut(groupId, "Tool", targetPath!));

        Assert.Equal("targetPath", exception.ParamName);
        Assert.Contains("target path", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Assert.Single(editor.Snapshot.Groups).Shortcuts);
    }

    [Fact]
    public void AddShortcut_WithWindowsBinding_PreservesBindingMetadata()
    {
        var groupId = Guid.NewGuid();
        var featureVersion = FeatureContractVersion.Create("entry.independent", 3, 2);
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [CreateGroup(groupId, "Utilities", 0)],
            LabelDisplayMode.Hidden,
            false,
            [featureVersion]);
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.PackagedApplication,
            @"C:\Apps\Folder\..\Packaged.exe",
            @"C:\Apps\Resolved.exe",
            "Contoso.App_123!App",
            "Contoso.App_123abc");
        var editor = new ConfigurationEditor(configuration, _ => true);

        var shortcutId = editor.AddShortcut(groupId, "  Packaged  ", binding);

        var snapshot = editor.Snapshot;
        var shortcut = Assert.Single(Assert.Single(snapshot.Groups).Shortcuts);
        Assert.Equal(shortcutId, shortcut.Id);
        Assert.Equal("Packaged", shortcut.DisplayName);
        Assert.Equal(
            binding with { Path = @"C:\Apps\Packaged.exe" },
            shortcut.PlatformBindings.Windows);
        Assert.Null(shortcut.PlatformBindings.MacOs);
        Assert.Equal(LabelDisplayMode.Hidden, snapshot.LabelDisplayMode);
        Assert.False(snapshot.ShowAttentionBadge);
        Assert.Equal([featureVersion], snapshot.FeatureContractVersions);
        AssertValid(editor);
    }

    [Fact]
    public void AddShortcut_WithWindowsBinding_NormalizesDistinctResolvedPath()
    {
        var groupId = Guid.NewGuid();
        var editor = CreateEditor(CreateGroup(groupId, "Applications", 0));
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.ShellLink,
            @"C:\Links\Folder\..\Editor.lnk",
            @"C:/Physical/Folder/../Editor.exe",
            null);

        editor.AddShortcut(groupId, "Editor", binding);

        var normalizedBinding = Assert.Single(Assert.Single(editor.Snapshot.Groups).Shortcuts)
            .PlatformBindings.Windows;
        Assert.NotNull(normalizedBinding);
        Assert.Equal(@"C:\Links\Editor.lnk", normalizedBinding.Path);
        Assert.Equal(@"C:\Physical\Editor.exe", normalizedBinding.LastVerifiedResolvedPath);
        AssertValid(editor);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void UpdateShortcut_WhenTargetPathIsNullOrWhitespace_ThrowsArgumentException(
        string? targetPath)
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(shortcutId, "Tool", @"C:\Apps\Tool.exe", 0)));

        var exception = Assert.Throws<ArgumentException>(
            () => editor.UpdateShortcut(groupId, shortcutId, "Tool", targetPath!));

        Assert.Equal("targetPath", exception.ParamName);
        Assert.Contains("target path", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"C:\Apps\Tool.exe", editor.Snapshot.Groups[0].Shortcuts[0].TargetPath);
    }

    [Fact]
    public void UpdateShortcut_CanKeepItsOwnPath_AndRejectsUnsupportedExtension()
    {
        var groupId = Guid.NewGuid();
        var firstShortcutId = Guid.NewGuid();
        var secondShortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(firstShortcutId, "Tool A", @"C:\Apps\ToolA.exe", 0),
                CreateShortcut(secondShortcutId, "Tool B", @"C:\Apps\ToolB.exe", 1)));
        var originalBinding = editor.Snapshot.Groups[0].Shortcuts[0].PlatformBindings.Windows;

        editor.UpdateShortcut(groupId, firstShortcutId, "  Tool A Updated  ", @"c:\apps\toola.exe");

        var snapshot = editor.Snapshot;
        var updatedShortcut = snapshot.Groups[0].Shortcuts.Single(shortcut => shortcut.Id == firstShortcutId);
        Assert.Equal("Tool A Updated", updatedShortcut.DisplayName);
        Assert.Equal(originalBinding, updatedShortcut.PlatformBindings.Windows);
        AssertValid(editor);

        var unsupported = Assert.Throws<ArgumentException>(() =>
            editor.UpdateShortcut(groupId, firstShortcutId, "Tool A", @"C:\Apps\ToolA.cmd"));
        Assert.Contains("Only .exe and .lnk targets are supported.", unsupported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateShortcut_FromExecutableToShellLink_NormalizesAndRecomputesTargetSemantics()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(shortcutId, "Editor", @"C:\Apps\Editor.exe", 0)));

        editor.UpdateShortcut(
            groupId,
            shortcutId,
            "Editor link",
            @"C:\Links\Folder\..\Editor.lnk");

        var shortcut = editor.Snapshot.Groups[0].Shortcuts[0];
        var binding = shortcut.PlatformBindings.Windows;
        Assert.Equal(shortcutId, shortcut.Id);
        Assert.NotNull(binding);
        Assert.Equal(WindowsTargetKind.ShellLink, binding.Kind);
        Assert.Equal(@"C:\Links\Editor.lnk", binding.Path);
        Assert.Null(binding.LastVerifiedResolvedPath);
        AssertValid(editor);
    }

    [Fact]
    public void UpdateShortcut_FromShellLinkToExecutable_NormalizesAndRecomputesTargetSemantics()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var shellLink = new AppShortcut(
            shortcutId,
            "Editor link",
            0,
            new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.ShellLink,
                    @"C:\Links\Editor.lnk",
                    @"C:\Apps\Editor.exe",
                    null),
                null));
        var editor = CreateEditor(CreateGroup(groupId, "Utilities", 0, shellLink));

        editor.UpdateShortcut(
            groupId,
            shortcutId,
            "Editor",
            @"C:\Apps\Folder\..\Editor.exe");

        var shortcut = editor.Snapshot.Groups[0].Shortcuts[0];
        var binding = shortcut.PlatformBindings.Windows;
        Assert.Equal(shortcutId, shortcut.Id);
        Assert.NotNull(binding);
        Assert.Equal(WindowsTargetKind.Executable, binding.Kind);
        Assert.Equal(@"C:\Apps\Editor.exe", binding.Path);
        Assert.Equal(@"C:\Apps\Editor.exe", binding.LastVerifiedResolvedPath);
        AssertValid(editor);
    }

    [Fact]
    public void UpdateShortcut_WhenShellLinkPathIsUnchanged_PreservesResolvedTarget()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var shellLinkPath = @"C:\Links\Editor.lnk";
        var resolvedPath = @"C:\Apps\Editor.exe";
        var shellLink = new AppShortcut(
            shortcutId,
            "Editor link",
            0,
            new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.ShellLink,
                    shellLinkPath,
                    resolvedPath,
                    "Contoso.Editor!Editor",
                    "Contoso.Editor_123"),
                null));
        var editor = CreateEditor(CreateGroup(groupId, "Utilities", 0, shellLink));

        editor.UpdateShortcut(groupId, shortcutId, "Editor shortcut", shellLinkPath);

        var shortcut = editor.Snapshot.Groups[0].Shortcuts[0];
        var binding = shortcut.PlatformBindings.Windows;
        Assert.Equal(shortcutId, shortcut.Id);
        Assert.NotNull(binding);
        Assert.Equal(WindowsTargetKind.ShellLink, binding.Kind);
        Assert.Equal(shellLinkPath, binding.Path);
        Assert.Equal(resolvedPath, binding.LastVerifiedResolvedPath);
        Assert.Equal("Contoso.Editor!Editor", binding.AppUserModelId);
        Assert.Equal("Contoso.Editor_123", binding.PackageFamilyName);
    }

    [Fact]
    public void UpdateShortcut_WhenExecutableAliasPathIsUnchanged_PreservesCompleteBinding()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var aliasPath = @"C:\Alias\App.exe";
        var resolvedPath = @"C:\Physical\App.exe";
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.Executable,
            aliasPath,
            resolvedPath,
            "Contoso.App!App",
            "Contoso.App_123");
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Applications",
                0,
                new AppShortcut(
                    shortcutId,
                    "Alias app",
                    0,
                    new TargetPlatformBindings(binding, null))));

        editor.UpdateShortcut(groupId, shortcutId, "Renamed alias app", aliasPath);

        var updatedShortcut = Assert.Single(Assert.Single(editor.Snapshot.Groups).Shortcuts);
        var updatedBinding = updatedShortcut.PlatformBindings.Windows;
        Assert.Equal("Renamed alias app", updatedShortcut.DisplayName);
        Assert.NotNull(updatedBinding);
        Assert.Equal(binding, updatedBinding);
        Assert.Equal(WindowsTargetKind.Executable, updatedBinding.Kind);
        Assert.Equal(resolvedPath, updatedBinding.LastVerifiedResolvedPath);
        Assert.Equal("Contoso.App!App", updatedBinding.AppUserModelId);
        Assert.Equal("Contoso.App_123", updatedBinding.PackageFamilyName);
        AssertValid(editor);
    }

    [Fact]
    public void UpdateShortcut_WhenEquivalentAliasPathIsUnchanged_NormalizesResolvedPath()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.Executable,
            @"C:\Alias\App.exe",
            @"C:/Physical/Folder/../App.exe",
            "Contoso.App!App",
            "Contoso.App_123");
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Applications",
                0,
                new AppShortcut(
                    shortcutId,
                    "Alias app",
                    0,
                    new TargetPlatformBindings(binding, null))));

        editor.UpdateShortcut(
            groupId,
            shortcutId,
            "Renamed alias app",
            @"c:/alias/./app.exe");

        var normalizedBinding = Assert.Single(Assert.Single(editor.Snapshot.Groups).Shortcuts)
            .PlatformBindings.Windows;
        Assert.NotNull(normalizedBinding);
        Assert.Equal(binding.Path, normalizedBinding.Path);
        Assert.Equal(@"C:\Physical\App.exe", normalizedBinding.LastVerifiedResolvedPath);
        Assert.Equal(binding.AppUserModelId, normalizedBinding.AppUserModelId);
        Assert.Equal(binding.PackageFamilyName, normalizedBinding.PackageFamilyName);
        AssertValid(editor);
    }

    [Fact]
    public void UpdateShortcut_WhenPackagedPathIsUnchanged_PreservesBindingAndV2Metadata()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var path = @"C:\Program Files\WindowsApps\Contoso.App\App.exe";
        var resolvedPath = @"C:\Program Files\WindowsApps\Contoso.App_1.0\App.exe";
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.PackagedApplication,
            path,
            resolvedPath,
            "Contoso.App_123!App",
            "Contoso.App_123");
        var featureVersion = FeatureContractVersion.Create("entry.independent", 3, 2);
        var group = new AppGroup(
            groupId,
            "Packaged apps",
            0,
            "Taskbar Group-packaged.lnk",
            [
                new AppShortcut(
                    shortcutId,
                    "Packaged app",
                    0,
                    new TargetPlatformBindings(binding, null))
            ],
            new GroupIconAppearance("blue"));
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [group],
            LabelDisplayMode.Hidden,
            false,
            [featureVersion]);
        var editor = new ConfigurationEditor(configuration, _ => true);

        editor.UpdateShortcut(groupId, shortcutId, "Renamed packaged app", path);

        var snapshot = editor.Snapshot;
        var updatedGroup = Assert.Single(snapshot.Groups);
        var shortcut = Assert.Single(updatedGroup.Shortcuts);
        Assert.Equal(groupId, updatedGroup.Id);
        Assert.Equal(shortcutId, shortcut.Id);
        Assert.Equal("Renamed packaged app", shortcut.DisplayName);
        Assert.Equal(binding, shortcut.PlatformBindings.Windows);
        Assert.Equal(group.EntryFileName, updatedGroup.EntryFileName);
        Assert.Equal(group.Icon, updatedGroup.Icon);
        Assert.Equal(LabelDisplayMode.Hidden, snapshot.LabelDisplayMode);
        Assert.False(snapshot.ShowAttentionBadge);
        Assert.Equal([featureVersion], snapshot.FeatureContractVersions);
        Assert.Equal(LauncherConfiguration.CurrentSchemaVersion, snapshot.SchemaVersion);
        AssertValid(editor);
    }

    [Theory]
    [InlineData(@"C:\Apps\Contoso.New.exe", WindowsTargetKind.Executable, @"C:\Apps\Contoso.New.exe")]
    [InlineData(@"C:\Links\Contoso.New.lnk", WindowsTargetKind.ShellLink, null)]
    public void UpdateShortcut_WhenPackagedPathChanges_ClearsIdentityAndReclassifiesTarget(
        string newPath,
        WindowsTargetKind expectedKind,
        string? expectedResolvedPath)
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var packagedBinding = new WindowsTargetBinding(
            WindowsTargetKind.PackagedApplication,
            @"C:\Program Files\WindowsApps\Contoso.App\App.exe",
            @"C:\Program Files\WindowsApps\Contoso.App_1.0\App.exe",
            "Contoso.App_123!App",
            "Contoso.App_123");
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Packaged apps",
                0,
                new AppShortcut(
                    shortcutId,
                    "Packaged app",
                    0,
                    new TargetPlatformBindings(packagedBinding, null))));

        editor.UpdateShortcut(groupId, shortcutId, "New target", newPath);

        var binding = Assert.Single(Assert.Single(editor.Snapshot.Groups).Shortcuts)
            .PlatformBindings.Windows;
        Assert.NotNull(binding);
        Assert.Equal(expectedKind, binding.Kind);
        Assert.Equal(newPath, binding.Path);
        Assert.Equal(expectedResolvedPath, binding.LastVerifiedResolvedPath);
        Assert.Null(binding.AppUserModelId);
        Assert.Null(binding.PackageFamilyName);
        AssertValid(editor);
    }

    [Fact]
    public void UpdateShortcut_WithChangedWindowsBinding_PreservesExplicitVerifiedIdentity()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Packaged apps",
                0,
                new AppShortcut(
                    shortcutId,
                    "Packaged app",
                    0,
                    new TargetPlatformBindings(
                        new WindowsTargetBinding(
                            WindowsTargetKind.PackagedApplication,
                            @"C:\Apps\Old.exe",
                            @"C:\Apps\Old.exe",
                            "Contoso.Old!App",
                            "Contoso.Old_123"),
                        null))));
        var verifiedBinding = new WindowsTargetBinding(
            WindowsTargetKind.PackagedApplication,
            @"C:\Apps\New.exe",
            @"C:\Apps\New.Resolved.exe",
            "Contoso.New!App",
            "Contoso.New_456");

        editor.UpdateShortcut(groupId, shortcutId, "New packaged app", verifiedBinding);

        Assert.Equal(
            verifiedBinding,
            Assert.Single(Assert.Single(editor.Snapshot.Groups).Shortcuts).PlatformBindings.Windows);
        AssertValid(editor);
    }

    [Fact]
    public void MoveShortcut_ReordersAndBoundaryMoveIsNoOp()
    {
        var groupId = Guid.NewGuid();
        var firstShortcutId = Guid.NewGuid();
        var secondShortcutId = Guid.NewGuid();
        var thirdShortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(firstShortcutId, "Tool A", @"C:\Apps\ToolA.exe", 0),
                CreateShortcut(secondShortcutId, "Tool B", @"C:\Apps\ToolB.exe", 1),
                CreateShortcut(thirdShortcutId, "Tool C", @"C:\Apps\ToolC.exe", 2)));

        editor.MoveShortcut(groupId, secondShortcutId, -1);

        var moved = editor.Snapshot.Groups[0];
        Assert.Equal([secondShortcutId, firstShortcutId, thirdShortcutId], moved.Shortcuts.Select(shortcut => shortcut.Id));
        Assert.Equal([0, 1, 2], moved.Shortcuts.Select(shortcut => shortcut.SortOrder));
        AssertValid(editor);

        editor.MoveShortcut(groupId, secondShortcutId, -1);
        editor.MoveShortcut(groupId, thirdShortcutId, 2);

        var unchanged = editor.Snapshot.Groups[0];
        Assert.Equal([secondShortcutId, firstShortcutId, thirdShortcutId], unchanged.Shortcuts.Select(shortcut => shortcut.Id));
        Assert.Equal([0, 1, 2], unchanged.Shortcuts.Select(shortcut => shortcut.SortOrder));
        AssertValid(editor);
    }

    [Fact]
    public void DeleteShortcut_ReindexesRemainingShortcuts()
    {
        var groupId = Guid.NewGuid();
        var firstShortcutId = Guid.NewGuid();
        var secondShortcutId = Guid.NewGuid();
        var thirdShortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(firstShortcutId, "Tool A", @"C:\Apps\ToolA.exe", 0),
                CreateShortcut(secondShortcutId, "Tool B", @"C:\Apps\ToolB.exe", 1),
                CreateShortcut(thirdShortcutId, "Tool C", @"C:\Apps\ToolC.exe", 2)));

        editor.DeleteShortcut(groupId, secondShortcutId);

        var shortcuts = editor.Snapshot.Groups[0].Shortcuts;
        Assert.Equal([firstShortcutId, thirdShortcutId], shortcuts.Select(shortcut => shortcut.Id));
        Assert.Equal([0, 1], shortcuts.Select(shortcut => shortcut.SortOrder));
        AssertValid(editor);
    }

    [Fact]
    public void UnknownIds_ThrowKeyNotFoundException()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(shortcutId, "Tool A", @"C:\Apps\ToolA.exe", 0)));

        Assert.Throws<KeyNotFoundException>(() => editor.RenameGroup(Guid.NewGuid(), "Missing"));
        Assert.Throws<KeyNotFoundException>(() => editor.DeleteGroup(Guid.NewGuid()));
        Assert.Throws<KeyNotFoundException>(() => editor.MoveGroup(Guid.NewGuid(), 1));
        Assert.Throws<KeyNotFoundException>(() => editor.AddShortcut(Guid.NewGuid(), "Tool B", @"C:\Apps\ToolB.exe"));
        Assert.Throws<KeyNotFoundException>(() => editor.UpdateShortcut(groupId, Guid.NewGuid(), "Tool A", @"C:\Apps\ToolA.exe"));
        Assert.Throws<KeyNotFoundException>(() => editor.DeleteShortcut(groupId, Guid.NewGuid()));
        Assert.Throws<KeyNotFoundException>(() => editor.MoveShortcut(groupId, Guid.NewGuid(), 1));
    }

    [Fact]
    public void Snapshot_ReturnsDeepCopiesThatDoNotAffectEditorState()
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var editor = CreateEditor(
            CreateGroup(
                groupId,
                "Utilities",
                0,
                CreateShortcut(shortcutId, "Tool A", @"C:\Apps\ToolA.exe", 0)));

        var snapshot = editor.Snapshot;
        snapshot.Groups[0] = snapshot.Groups[0] with { Name = "Tampered" };
        snapshot.Groups[0].Shortcuts[0] = snapshot.Groups[0].Shortcuts[0] with { DisplayName = "Mutated" };

        var freshSnapshot = editor.Snapshot;
        Assert.Equal("Utilities", freshSnapshot.Groups[0].Name);
        Assert.Equal("Tool A", freshSnapshot.Groups[0].Shortcuts[0].DisplayName);
        AssertValid(editor);
    }

    [Fact]
    public void AddGroup_WhenNameIsInvalid_ThrowsArgumentException()
    {
        var editor = CreateEditor();

        Assert.Throws<ArgumentException>(() => editor.AddGroup("   "));
        Assert.Throws<ArgumentException>(() => editor.AddGroup(new string('G', ConfigurationValidator.MaximumGroupNameLength + 1)));
    }

    private static ConfigurationEditor CreateEditor(params AppGroup[] groups)
    {
        var configuration = new LauncherConfiguration(LauncherConfiguration.CurrentSchemaVersion, groups);
        return new ConfigurationEditor(configuration, _ => true);
    }

    private static AppGroup CreateGroup(Guid id, string name, int sortOrder, params AppShortcut[] shortcuts)
    {
        return new AppGroup(id, name, sortOrder, shortcuts);
    }

    private static AppShortcut CreateShortcut(Guid id, string displayName, string targetPath, int sortOrder)
    {
        return new AppShortcut(id, displayName, targetPath, sortOrder);
    }

    private static void AssertValid(ConfigurationEditor editor)
    {
        Assert.Empty(ConfigurationValidator.Validate(editor.Snapshot));
    }
}
