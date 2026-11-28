using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class ConfigurationValidatorTests
{
    [Fact]
    public void Validate_WhenConfigurationIsEmpty_ReturnsNoIssues()
    {
        var configuration = LauncherConfiguration.Empty;

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Empty(issues);
    }

    [Fact]
    public void Validate_WhenSchemaVersionIsUnsupported_ReturnsSingleSchemaVersionIssue()
    {
        var configuration = new LauncherConfiguration(99, []);

        var issues = ConfigurationValidator.Validate(configuration);

        var issue = Assert.Single(issues);
        Assert.Equal("schemaVersion", issue.Field);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    public void Validate_WhenLabelDisplayModeIsUndefined_ReturnsLabelDisplayModeIssue(int value)
    {
        var configuration = LauncherConfiguration.Empty with
        {
            LabelDisplayMode = (LabelDisplayMode)value
        };

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(issues, issue => issue.Field == "labelDisplayMode");
    }

    [Fact]
    public void Validate_WhenGroupNameAndTargetAreInvalid_ReturnsIssuesForBothFields()
    {
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    "   ",
                    0,
                    [
                        TestConfiguration.WindowsShortcut(
                            Guid.NewGuid(),
                            "Paint",
                            "relative.cmd")
                    ])
            ]);

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(issues, issue => issue.Field.EndsWith(".name", StringComparison.Ordinal));
        Assert.Contains(
            issues,
            issue => issue.Field.EndsWith(".platformBindings.windows.path", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_WhenGroupContainsDuplicateTargets_ReturnsDuplicateIssue()
    {
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    "Utilities",
                    0,
                    [
                        new AppShortcut(Guid.NewGuid(), "Paint", @"C:\Apps\Paint.exe", 0),
                        new AppShortcut(Guid.NewGuid(), "Paint Link", @"C:\Apps\.\Paint.exe", 1)
                    ])
            ]);

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[1].platformBindings.windows.path"
                && issue.Message == "The target already exists in this group.");
    }

    [Fact]
    public void Validate_WhenNamesExceedMaximumLengths_ReturnsNameLengthIssues()
    {
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    new string('G', ConfigurationValidator.MaximumGroupNameLength + 1),
                    0,
                    [
                        new AppShortcut(
                            Guid.NewGuid(),
                            new string('S', ConfigurationValidator.MaximumShortcutNameLength + 1),
                            @"C:\Apps\Paint.exe",
                            0)
                    ])
            ]);

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(issues, issue => issue.Field == "groups[0].name");
        Assert.Contains(issues, issue => issue.Field == "groups[0].shortcuts[0].displayName");
    }

    [Fact]
    public void Validate_WhenGroupAndTargetIdsAreDuplicated_ReturnsIdentityIssues()
    {
        var groupId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(
                groupId,
                "First",
                0,
                TestConfiguration.WindowsShortcut(targetId, "First app", order: 0)),
            TestConfiguration.Group(
                groupId,
                "Second",
                1,
                TestConfiguration.WindowsShortcut(targetId, "Second app", order: 0)));

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(issues, issue => issue.Field == "groups[1].id");
        Assert.Contains(issues, issue => issue.Field == "groups[1].shortcuts[0].id");
    }

    [Fact]
    public void Validate_WhenIdsAreEmpty_ReturnsIdentityIssues()
    {
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(
                Guid.Empty,
                "Group",
                0,
                TestConfiguration.WindowsShortcut(Guid.Empty, "App", order: 0)));

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(issues, issue => issue.Field == "groups[0].id");
        Assert.Contains(issues, issue => issue.Field == "groups[0].shortcuts[0].id");
    }

    [Fact]
    public void Validate_WhenWindowsBindingHasNoPath_ReturnsWindowsPathIssue()
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "App") with
        {
            PlatformBindings = new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.Executable,
                    " ",
                    null,
                    null),
                null)
        };
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut));

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings.windows.path");
    }

    [Fact]
    public void Validate_WhenPlatformBindingsAreNotWindowsOnly_ReturnsBindingIssues()
    {
        var missing = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "Missing", order: 0) with
        {
            PlatformBindings = new TargetPlatformBindings(null, null)
        };
        var macOnly = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "Mac", order: 1) with
        {
            PlatformBindings = new TargetPlatformBindings(
                null,
                new MacOsTargetBinding("/Applications/App.app", "test.app", null))
        };
        var both = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "Both", order: 2) with
        {
            PlatformBindings = new TargetPlatformBindings(
                TestConfiguration.WindowsBinding(@"C:\Apps\Both.exe"),
                new MacOsTargetBinding("/Applications/Both.app", "test.both", null))
        };

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(
                    Guid.NewGuid(),
                    "Group",
                    0,
                    missing,
                    macOnly,
                    both)));

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings");
        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[1].platformBindings");
        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[2].platformBindings");
    }

    [Theory]
    [InlineData("relative.exe")]
    [InlineData(@"C:\Apps\App.cmd")]
    public void Validate_WhenWindowsPathIsNotAnAbsoluteSupportedTarget_ReturnsWindowsPathIssue(
        string path)
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "App", path);
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut));

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings.windows.path");
    }

    [Fact]
    public void Validate_WhenPackagedBindingMetadataIsMissing_ReturnsPackageFieldIssues()
    {
        var shortcut = new AppShortcut(
            Guid.NewGuid(),
            "Packaged",
            0,
            new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.PackagedApplication,
                    @"C:\Program Files\WindowsApps\App.exe",
                    null,
                    " ",
                    ""),
                null));

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut)));

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings.windows.appUserModelId");
        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings.windows.packageFamilyName");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    public void Validate_WhenWindowsTargetKindIsUndefined_ReturnsKindIssue(int value)
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "App") with
        {
            PlatformBindings = new TargetPlatformBindings(
                new WindowsTargetBinding(
                    (WindowsTargetKind)value,
                    @"C:\Apps\App.exe",
                    null,
                    null),
                null)
        };

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut)));

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings.windows.kind");
    }

    [Theory]
    [InlineData(WindowsTargetKind.Executable, @"C:\Apps\App.lnk")]
    [InlineData(WindowsTargetKind.ShellLink, @"C:\Apps\App.exe")]
    public void Validate_WhenWindowsTargetKindDoesNotMatchPath_ReturnsPathIssue(
        WindowsTargetKind kind,
        string path)
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "App") with
        {
            PlatformBindings = new TargetPlatformBindings(
                new WindowsTargetBinding(kind, path, null, null),
                null)
        };

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut)));

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings.windows.path");
    }

    [Theory]
    [InlineData(WindowsTargetKind.Executable, @"C:\Apps\App.exe", @"relative\App.exe")]
    [InlineData(WindowsTargetKind.ShellLink, @"C:\Links\App.lnk", @"C:\Apps\Bad|Name.exe")]
    public void Validate_WhenWindowsResolvedPathIsNotAbsolute_ReturnsResolvedPathIssue(
        WindowsTargetKind kind,
        string targetPath,
        string resolvedPath)
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "App") with
        {
            PlatformBindings = new TargetPlatformBindings(
                new WindowsTargetBinding(kind, targetPath, resolvedPath, null),
                null)
        };

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut)));

        Assert.Contains(
            issues,
            issue => issue.Field
                == "groups[0].shortcuts[0].platformBindings.windows.lastVerifiedResolvedPath");
    }

    [Theory]
    [InlineData(
        WindowsTargetKind.Executable,
        @"C:\Alias\App.exe",
        @"C:\Physical\App.exe")]
    [InlineData(
        WindowsTargetKind.ShellLink,
        @"C:\Links\App.lnk",
        @"C:\Physical\App.exe")]
    public void Validate_WhenWindowsResolvedPathIsAbsoluteAndDistinct_ReturnsNoResolvedPathIssue(
        WindowsTargetKind kind,
        string targetPath,
        string resolvedPath)
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "App") with
        {
            PlatformBindings = new TargetPlatformBindings(
                new WindowsTargetBinding(kind, targetPath, resolvedPath, null),
                null)
        };

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut)));

        Assert.DoesNotContain(
            issues,
            issue => issue.Field
                == "groups[0].shortcuts[0].platformBindings.windows.lastVerifiedResolvedPath");
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData(WindowsTargetKind.Executable, @"C:\Apps\App.EXE")]
    [InlineData(WindowsTargetKind.ShellLink, @"C:\Apps\App.LNK")]
    [InlineData(WindowsTargetKind.PackagedApplication, @"C:\Apps\Packaged.EXE")]
    [InlineData(WindowsTargetKind.PackagedApplication, @"C:\Apps\Packaged.LNK")]
    public void Validate_WhenWindowsTargetKindMatchesSupportedPath_ReturnsNoIssues(
        WindowsTargetKind kind,
        string path)
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "App") with
        {
            PlatformBindings = new TargetPlatformBindings(
                new WindowsTargetBinding(
                    kind,
                    path,
                    null,
                    kind == WindowsTargetKind.PackagedApplication ? "Contoso.App!App" : null,
                    kind == WindowsTargetKind.PackagedApplication ? "Contoso.App_123" : null),
                null)
        };

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut)));

        Assert.Empty(issues);
    }

    [Fact]
    public void Validate_WhenPackagedBindingPathHasUnsupportedExtension_ReturnsPathIssue()
    {
        var shortcut = TestConfiguration.WindowsShortcut(Guid.NewGuid(), "Packaged") with
        {
            PlatformBindings = new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.PackagedApplication,
                    @"C:\Apps\Packaged.cmd",
                    null,
                    "Contoso.App!App",
                    "Contoso.App_123"),
                null)
        };

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "Group", 0, shortcut)));

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].shortcuts[0].platformBindings.windows.path");
    }

    [Fact]
    public void Validate_WhenOrdersAreNotDense_ReturnsOrderIssues()
    {
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(
                Guid.NewGuid(),
                "First",
                1,
                TestConfiguration.WindowsShortcut(Guid.NewGuid(), "First app", order: 2)),
            TestConfiguration.Group(Guid.NewGuid(), "Second", 2));

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(issues, issue => issue.Field == "groups[0].sortOrder");
        Assert.Contains(issues, issue => issue.Field == "groups[0].shortcuts[0].sortOrder");
        Assert.Contains(issues, issue => issue.Field == "groups[1].sortOrder");
    }

    [Theory]
    [InlineData("")]
    [InlineData("Group.lnk/child")]
    [InlineData(@"Group.lnk\child")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("Group.exe")]
    [InlineData("C:escape.lnk")]
    [InlineData("Group.lnk:stream.lnk")]
    [InlineData("bad<.lnk")]
    [InlineData("bad>.lnk")]
    [InlineData("bad\".lnk")]
    [InlineData("bad|.lnk")]
    [InlineData("bad?.lnk")]
    [InlineData("bad*.lnk")]
    [InlineData("bad\0.lnk")]
    [InlineData("bad\u001F.lnk")]
    [InlineData("CON.lnk")]
    [InlineData("prn.lnk")]
    [InlineData("AUX.lnk")]
    [InlineData("NUL.lnk")]
    [InlineData("CLOCK$.lnk")]
    [InlineData("CONIN$.lnk")]
    [InlineData("conin$.lnk")]
    [InlineData("CONOUT$.lnk")]
    [InlineData("conout$.lnk")]
    [InlineData("conin$.backup.lnk")]
    [InlineData("CONOUT$.backup.lnk")]
    [InlineData("COM1.lnk")]
    [InlineData("COM9.lnk")]
    [InlineData("LPT1.lnk")]
    [InlineData("LPT9.lnk")]
    [InlineData("COM¹")]
    [InlineData("COM²")]
    [InlineData("COM³")]
    [InlineData("LPT¹")]
    [InlineData("LPT²")]
    [InlineData("LPT³")]
    [InlineData("com¹.lnk")]
    [InlineData("Com².LNK")]
    [InlineData("com³.lnk")]
    [InlineData("lpt¹.lnk")]
    [InlineData("Lpt².LNK")]
    [InlineData("lpt³.lnk")]
    [InlineData("COM¹.preview.lnk")]
    [InlineData("foo.lnk.")]
    [InlineData("foo.lnk ")]
    public void Validate_WhenEntryFileNameIsInvalid_ReturnsEntryFileNameIssue(string entryFileName)
    {
        var group = new AppGroup(
            Guid.NewGuid(),
            "Group",
            0,
            entryFileName,
            [],
            GroupIconAppearance.Default);

        var issues = ConfigurationValidator.Validate(TestConfiguration.V2(group));

        Assert.Contains(issues, issue => issue.Field == "groups[0].entryFileName");
    }

    [Fact]
    public void Validate_WhenEntryFileNameIs256Utf16CodeUnits_ReturnsEntryFileNameIssue()
    {
        var entryFileName = new string('a', 252) + ".lnk";
        var group = new AppGroup(
            Guid.NewGuid(),
            "Group",
            0,
            entryFileName,
            [],
            GroupIconAppearance.Default);

        Assert.Equal(256, entryFileName.Length);

        var issues = ConfigurationValidator.Validate(TestConfiguration.V2(group));

        Assert.Contains(issues, issue => issue.Field == "groups[0].entryFileName");
    }

    [Fact]
    public void Validate_WhenEntryFileNameIs255Utf16CodeUnits_ReturnsNoEntryFileNameIssue()
    {
        var entryFileName = new string('a', 251) + ".lnk";
        var group = new AppGroup(
            Guid.NewGuid(),
            "Group",
            0,
            entryFileName,
            [],
            GroupIconAppearance.Default);

        Assert.Equal(255, entryFileName.Length);

        var issues = ConfigurationValidator.Validate(TestConfiguration.V2(group));

        Assert.DoesNotContain(
            issues,
            issue => issue.Field == "groups[0].entryFileName");
    }

    [Theory]
    [InlineData("bad .lnk")]
    [InlineData("Work.LNK")]
    [InlineData("COM¹x.lnk")]
    [InlineData("Work.COM¹.lnk")]
    [InlineData("CONIN$-console.lnk")]
    [InlineData("Work.CONOUT$.lnk")]
    public void Validate_WhenEntryFileNameIsValid_ReturnsNoEntryFileNameIssue(string entryFileName)
    {
        var group = new AppGroup(
            Guid.NewGuid(),
            "Group",
            0,
            entryFileName,
            [],
            GroupIconAppearance.Default);

        var issues = ConfigurationValidator.Validate(TestConfiguration.V2(group));

        Assert.DoesNotContain(
            issues,
            issue => issue.Field == "groups[0].entryFileName");
    }

    [Fact]
    public void Validate_WhenEntryFileNameDiffersOnlyByCase_ReportsDuplicateGroupField()
    {
        var first = new AppGroup(
            Guid.NewGuid(),
            "First",
            0,
            "Work.lnk",
            [],
            GroupIconAppearance.Default);
        var duplicate = new AppGroup(
            Guid.NewGuid(),
            "Second",
            1,
            "work.LNK",
            [],
            GroupIconAppearance.Default);

        var issues = ConfigurationValidator.Validate(TestConfiguration.V2(first, duplicate));

        var issue = Assert.Single(issues);
        Assert.Equal("groups[1].entryFileName", issue.Field);
    }

    [Theory]
    [InlineData("Taskbar Groups Manager.lnk")]
    [InlineData("TASKBAR GROUPS MANAGER.LNK")]
    public void Validate_WhenEntryFileNameUsesReservedManagerName_ReportsGroupField(
        string entryFileName)
    {
        var group = new AppGroup(
            Guid.NewGuid(),
            "Group",
            0,
            entryFileName,
            [],
            GroupIconAppearance.Default);

        var issues = ConfigurationValidator.Validate(
            TestConfiguration.V2(group));

        Assert.Contains(
            issues,
            issue => issue.Field == "groups[0].entryFileName");
    }

    [Fact]
    public void Validate_AllowsDuplicateGroupNames()
    {
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(Guid.NewGuid(), "Utilities"),
            TestConfiguration.Group(Guid.NewGuid(), "Utilities", 1));

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Empty(issues);
    }

    [Fact]
    public void Validate_WhenFeatureIdsAreDuplicated_ReturnsCollectionIssue()
    {
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(Guid.NewGuid(), "Group")) with
        {
            FeatureContractVersions =
            [
                FeatureContractVersion.Create("entry.independent", 1, 0),
                FeatureContractVersion.Create("entry.independent", 1, 1)
            ]
        };

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(
            issues,
            issue => issue.Field == "featureContractVersions");
    }

    [Fact]
    public void Validate_WhenFeatureVersionsAreNegative_ReturnsVersionFieldIssues()
    {
        var configuration = LauncherConfiguration.Empty with
        {
            FeatureContractVersions =
            [
                new FeatureContractVersion("custom.feature", -1, -2)
            ]
        };

        var issues = ConfigurationValidator.Validate(configuration);

        Assert.Contains(issues, issue => issue.Field == "featureContractVersions[0].major");
        Assert.Contains(issues, issue => issue.Field == "featureContractVersions[0].minor");
    }

    [Fact]
    public void Normalize_SortsTrimsAndMergesFeatureVersionsWithOrdinalOverrides()
    {
        var firstGroupId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var secondGroupId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var firstTargetId = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var secondTargetId = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var overrideVersion = FeatureContractVersion.Create("fan.radial", 7, 3);
        var customVersion = FeatureContractVersion.Create("custom.feature", 2, 4);
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                TestConfiguration.Group(
                    firstGroupId,
                    "  Second  ",
                    2,
                    TestConfiguration.WindowsShortcut(
                        firstTargetId,
                        "  Later  ",
                        @"C:\Apps\Later.exe",
                        5),
                    TestConfiguration.WindowsShortcut(
                        secondTargetId,
                        "  Earlier  ",
                        @"C:\Apps\Earlier.exe",
                        1)),
                TestConfiguration.Group(secondGroupId, "  First  ", 0)
            ],
            LabelDisplayMode.Hidden,
            false,
            [overrideVersion, customVersion]);

        var normalized = ConfigurationValidator.Normalize(configuration);

        Assert.Equal([secondGroupId, firstGroupId], normalized.Groups.Select(group => group.Id));
        Assert.Equal(["First", "Second"], normalized.Groups.Select(group => group.Name));
        Assert.Equal([0, 1], normalized.Groups.Select(group => group.SortOrder));
        Assert.Equal(
            [secondTargetId, firstTargetId],
            normalized.Groups[1].Shortcuts.Select(shortcut => shortcut.Id));
        Assert.Equal(
            ["Earlier", "Later"],
            normalized.Groups[1].Shortcuts.Select(shortcut => shortcut.DisplayName));
        Assert.Equal([0, 1], normalized.Groups[1].Shortcuts.Select(shortcut => shortcut.SortOrder));
        Assert.Equal(LabelDisplayMode.Hidden, normalized.LabelDisplayMode);
        Assert.False(normalized.ShowAttentionBadge);
        Assert.Equal(overrideVersion, normalized.FeatureContractVersions.Single(
            version => version.FeatureId == "fan.radial"));
        Assert.Contains(customVersion, normalized.FeatureContractVersions);
        Assert.Equal(
            normalized.FeatureContractVersions
                .Select(version => version.FeatureId)
                .OrderBy(featureId => featureId, StringComparer.Ordinal),
            normalized.FeatureContractVersions.Select(version => version.FeatureId));
        Assert.Equal(
            ParityFeatureRegistry.Current.Keys
                .Append("custom.feature")
                .OrderBy(featureId => featureId, StringComparer.Ordinal),
            normalized.FeatureContractVersions.Select(version => version.FeatureId));
    }

    [Theory]
    [InlineData(
        WindowsTargetKind.Executable,
        @"C:\Alias\App.exe",
        @"C:/Physical/Folder/../App.exe",
        @"C:\Physical\App.exe")]
    [InlineData(
        WindowsTargetKind.ShellLink,
        @"C:\Links\App.lnk",
        @"C:\Physical\.\App.exe",
        @"C:\Physical\App.exe")]
    public void Normalize_WhenResolvedPathHasEquivalentSpelling_CanonicalizesPhysicalPath(
        WindowsTargetKind kind,
        string targetPath,
        string resolvedPath,
        string expectedResolvedPath)
    {
        var binding = new WindowsTargetBinding(kind, targetPath, resolvedPath, null);
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(
                Guid.NewGuid(),
                "Group",
                0,
                new AppShortcut(
                    Guid.NewGuid(),
                    "App",
                    0,
                    new TargetPlatformBindings(binding, null))));

        var normalized = ConfigurationValidator.Normalize(configuration);

        var normalizedBinding = Assert.Single(
            Assert.Single(normalized.Groups).Shortcuts).PlatformBindings.Windows;
        Assert.NotNull(normalizedBinding);
        Assert.Equal(targetPath, normalizedBinding.Path);
        Assert.Equal(expectedResolvedPath, normalizedBinding.LastVerifiedResolvedPath);
    }

    [Fact]
    public void Normalize_WhenResolvedPathIsInvalid_ClearsUnverifiedPath()
    {
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.Executable,
            @"C:\Apps\App.exe",
            @"relative\App.exe",
            null);
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(
                Guid.NewGuid(),
                "Group",
                0,
                new AppShortcut(
                    Guid.NewGuid(),
                    "App",
                    0,
                    new TargetPlatformBindings(binding, null))));

        var normalized = ConfigurationValidator.Normalize(configuration);

        Assert.Null(
            Assert.Single(Assert.Single(normalized.Groups).Shortcuts)
                .PlatformBindings.Windows!
                .LastVerifiedResolvedPath);
    }
}
