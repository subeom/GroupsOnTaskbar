using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class V1ConfigurationMigratorTests
{
    [Fact]
    public void Migrate_CreatesNormalizedV2WindowsConfiguration()
    {
        var firstGroupId = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var secondGroupId = Guid.Parse("30000000-0000-0000-0000-000000000002");
        var executableId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var shellLinkId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var legacy = new LegacyLauncherConfiguration(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(
                    firstGroupId,
                    "Work / Apps",
                    0,
                    [
                        new LegacyAppShortcut(
                            executableId,
                            "Editor",
                            @"C:\Apps\Preview\..\Editor.exe",
                            0)
                    ]),
                new LegacyAppGroup(
                    secondGroupId,
                    "Work / Apps",
                    1,
                    [
                        new LegacyAppShortcut(
                            shellLinkId,
                            "Terminal",
                            @"C:\Links\Terminal.lnk",
                            0)
                    ])
            ]);

        var migrated = V1ConfigurationMigrator.Migrate(legacy);

        Assert.Equal(LauncherConfiguration.CurrentSchemaVersion, migrated.SchemaVersion);
        Assert.Equal(LabelDisplayMode.HoverOrFocus, migrated.LabelDisplayMode);
        Assert.True(migrated.ShowAttentionBadge);
        Assert.Equal([firstGroupId, secondGroupId], migrated.Groups.Select(group => group.Id));
        Assert.Equal([0, 1], migrated.Groups.Select(group => group.SortOrder));
        Assert.Equal(
            [executableId, shellLinkId],
            migrated.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.Id));
        Assert.Equal([0, 0], migrated.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.SortOrder));
        Assert.Equal("Work _ Apps-20000000.lnk", migrated.Groups[0].EntryFileName);
        Assert.Equal("Work _ Apps-30000000.lnk", migrated.Groups[1].EntryFileName);

        var executable = migrated.Groups[0].Shortcuts[0].PlatformBindings.Windows;
        Assert.NotNull(executable);
        Assert.Equal(WindowsTargetKind.Executable, executable.Kind);
        Assert.Equal(@"C:\Apps\Editor.exe", executable.Path);
        Assert.Equal(executable.Path, executable.LastVerifiedResolvedPath);
        Assert.Null(executable.AppUserModelId);
        Assert.Null(executable.PackageFamilyName);

        var shellLink = migrated.Groups[1].Shortcuts[0].PlatformBindings.Windows;
        Assert.NotNull(shellLink);
        Assert.Equal(WindowsTargetKind.ShellLink, shellLink.Kind);
        Assert.Equal(@"C:\Links\Terminal.lnk", shellLink.Path);
        Assert.Null(shellLink.LastVerifiedResolvedPath);

        Assert.Equal(
            ParityFeatureRegistry.Current.Keys.OrderBy(key => key, StringComparer.Ordinal),
            migrated.FeatureContractVersions.Select(version => version.FeatureId));
        Assert.All(migrated.FeatureContractVersions, version =>
            Assert.Equal(ParityFeatureRegistry.Current[version.FeatureId], version));
        Assert.Empty(ConfigurationValidator.Validate(migrated));
        Assert.Equal(
            @"C:\Apps\Preview\..\Editor.exe",
            legacy.Groups[0].Shortcuts[0].TargetPath);
    }

    [Fact]
    public void Migrate_PreservesStableIdsAndSourceOrder()
    {
        var legacy = LegacyConfigurationFixture.CreateTwoGroups();

        var migrated = V1ConfigurationMigrator.Migrate(legacy);

        Assert.Equal(legacy.Groups.Select(group => group.Id), migrated.Groups.Select(group => group.Id));
        Assert.Equal(
            legacy.Groups.SelectMany(group => group.Shortcuts).Select(target => target.Id),
            migrated.Groups.SelectMany(group => group.Shortcuts).Select(target => target.Id));
        Assert.Equal(
            legacy.Groups.Select(group => group.SortOrder),
            migrated.Groups.Select(group => group.SortOrder));
        Assert.Equal(
            legacy.Groups.SelectMany(group => group.Shortcuts).Select(target => target.SortOrder),
            migrated.Groups.SelectMany(group => group.Shortcuts).Select(target => target.SortOrder));
    }

    [Fact]
    public void Migrate_NormalizesArrayOrderFromStableV1SortOrders()
    {
        var firstGroupId = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var secondGroupId = Guid.Parse("20000000-0000-0000-0000-000000000002");
        var firstTargetId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var secondTargetId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var legacy = new LegacyLauncherConfiguration(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(
                    secondGroupId,
                    "Second",
                    1,
                    [
                        new LegacyAppShortcut(
                            secondTargetId,
                            "Second target",
                            @"C:\Apps\Second.exe",
                            1),
                        new LegacyAppShortcut(
                            firstTargetId,
                            "First target",
                            @"C:\Apps\First.exe",
                            0)
                    ]),
                new LegacyAppGroup(
                    firstGroupId,
                    "First",
                    0,
                    [])
            ]);

        var migrated = V1ConfigurationMigrator.Migrate(legacy);

        Assert.Equal([firstGroupId, secondGroupId], migrated.Groups.Select(group => group.Id));
        Assert.Equal(
            [firstTargetId, secondTargetId],
            migrated.Groups[1].Shortcuts.Select(shortcut => shortcut.Id));
        Assert.Equal([0, 1], migrated.Groups.Select(group => group.SortOrder));
        Assert.Equal([0, 1], migrated.Groups[1].Shortcuts.Select(shortcut => shortcut.SortOrder));
    }

    [Fact]
    public void Migrate_WithCollidingShortEntryNames_UsesFullGuidDeterministically()
    {
        var firstId = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var secondId = Guid.Parse("20000000-0000-0000-0000-000000000002");
        var legacy = new LegacyLauncherConfiguration(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(firstId, "Work", 0, []),
                new LegacyAppGroup(secondId, "work", 1, [])
            ]);

        var migrated = V1ConfigurationMigrator.Migrate(legacy);
        var entryFileNames = migrated.Groups.Select(group => group.EntryFileName).ToArray();

        Assert.Equal("Work-20000000.lnk", entryFileNames[0]);
        Assert.Equal(
            $"work-{secondId:N}.lnk",
            entryFileNames[1]);
        Assert.Equal(2, new HashSet<string>(entryFileNames, StringComparer.OrdinalIgnoreCase).Count);
        Assert.Empty(ConfigurationValidator.Validate(migrated));
    }

    [Theory]
    [InlineData("CON.settings", "Taskbar Group-CON.settings")]
    [InlineData("CLOCK$", "Taskbar Group-CLOCK$")]
    [InlineData("CONIN$.settings", "Taskbar Group-CONIN$.settings")]
    [InlineData("CONOUT$", "Taskbar Group-CONOUT$")]
    public void Migrate_WithReservedWindowsNamePrefix_CreatesValidEntryFileName(
        string groupName,
        string sanitizedName)
    {
        var groupId = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var legacy = new LegacyLauncherConfiguration(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(groupId, groupName, 0, [])
            ]);

        var migrated = V1ConfigurationMigrator.Migrate(legacy);
        var entryFileName = Assert.Single(migrated.Groups).EntryFileName;

        Assert.Equal($"{sanitizedName}-20000000.lnk", entryFileName);
        Assert.Empty(ConfigurationValidator.Validate(migrated));
    }

    [Fact]
    public void Migrate_WithInvalidWindowsPath_ThrowsClearValidationWithoutMutatingSource()
    {
        var legacy = new LegacyLauncherConfiguration(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(
                    Guid.NewGuid(),
                    "Utilities",
                    0,
                    [
                        new LegacyAppShortcut(
                            Guid.NewGuid(),
                            "Broken",
                            "relative.exe",
                            0)
                    ])
            ]);
        var originalPath = legacy.Groups[0].Shortcuts[0].TargetPath;
        var originalGroup = legacy.Groups[0];
        var originalShortcut = legacy.Groups[0].Shortcuts[0];

        var exception = Assert.Throws<ArgumentException>(
            () => V1ConfigurationMigrator.Migrate(legacy));

        Assert.Equal("legacyConfiguration", exception.ParamName);
        Assert.Contains("absolute Windows path", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(originalGroup, legacy.Groups[0]);
        Assert.Same(originalShortcut, legacy.Groups[0].Shortcuts[0]);
        Assert.Equal(originalPath, legacy.Groups[0].Shortcuts[0].TargetPath);
    }
}
