using System.Text.Json;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class LauncherConfigurationTests
{
    [Fact]
    public void V2_configuration_round_trips_platform_bindings()
    {
        var targetId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var groupId = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    groupId,
                    "Work",
                    0,
                    "Work-200000000000.lnk",
                    [
                        new AppShortcut(
                            targetId,
                            "Editor",
                            0,
                            new TargetPlatformBindings(
                                Windows: new WindowsTargetBinding(
                                    WindowsTargetKind.Executable,
                                    @"C:\Apps\Editor.exe",
                                    @"C:\Apps\Editor.exe",
                                    AppUserModelId: null),
                                MacOs: null))
                    ],
                    GroupIconAppearance.Default)
            ],
            LabelDisplayMode.HoverOrFocus,
            ShowAttentionBadge: true,
            [FeatureContractVersion.Create("entry.independent", 1, 0)]);

        var json = JsonSerializer.Serialize(configuration);
        var restored = JsonSerializer.Deserialize<LauncherConfiguration>(json);

        Assert.Equal(configuration, restored);
        Assert.Equal(
            @"C:\Apps\Editor.exe",
            restored!.Groups[0].Shortcuts[0].PlatformBindings.Windows!.Path);
    }

    [Fact]
    public void V2_rejects_empty_entry_filename()
    {
        var group = new AppGroup(
            Guid.NewGuid(),
            "Work",
            0,
            " ",
            [],
            GroupIconAppearance.Default);

        var issues = ConfigurationValidator.Validate(
            new LauncherConfiguration(
                LauncherConfiguration.CurrentSchemaVersion,
                [group],
                LabelDisplayMode.HoverOrFocus,
                true,
                []));

        Assert.Contains(issues, issue => issue.Field == "groups[0].entryFileName");
    }
}
