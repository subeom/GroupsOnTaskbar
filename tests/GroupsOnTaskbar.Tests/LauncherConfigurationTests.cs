using System.Text.Json;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class LauncherConfigurationTests
{
    [Theory]
    [InlineData(@"C:\Apps\Editor.exe", WindowsTargetKind.Executable, @"C:\Apps\Editor.exe")]
    [InlineData(@"C:\Links\Editor.lnk", WindowsTargetKind.ShellLink, null)]
    public void Compatibility_constructor_infers_windows_target_semantics(
        string targetPath,
        WindowsTargetKind expectedKind,
        string? expectedResolvedPath)
    {
        var shortcut = new AppShortcut(Guid.NewGuid(), "Editor", targetPath, 0);

        var binding = shortcut.PlatformBindings.Windows;
        Assert.NotNull(binding);
        Assert.Equal(expectedKind, binding.Kind);
        Assert.Equal(targetPath, binding.Path);
        Assert.Equal(expectedResolvedPath, binding.LastVerifiedResolvedPath);
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Contoso.App\App.exe")]
    [InlineData(@"c:/program files/windowsapps/contoso.app/./app.exe")]
    public void TargetPath_setter_preserves_complete_packaged_binding_for_equivalent_path(
        string targetPath)
    {
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.PackagedApplication,
            @"C:\Program Files\WindowsApps\Contoso.App\App.exe",
            @"C:\Program Files\WindowsApps\Contoso.App_1.0\App.exe",
            "Contoso.App_123!App",
            "Contoso.App_123");
        var shortcut = new AppShortcut(
            Guid.NewGuid(),
            "Packaged app",
            0,
            new TargetPlatformBindings(binding, null));

        var updated = shortcut with { TargetPath = targetPath };

        Assert.Equal(binding, updated.PlatformBindings.Windows);
    }

    [Theory]
    [InlineData(
        @"C:\Apps\Replacement.exe",
        WindowsTargetKind.Executable,
        @"C:\Apps\Replacement.exe")]
    [InlineData(@"C:\Links\Replacement.lnk", WindowsTargetKind.ShellLink, null)]
    public void TargetPath_setter_creates_fresh_filesystem_binding_when_path_changes(
        string targetPath,
        WindowsTargetKind expectedKind,
        string? expectedResolvedPath)
    {
        var shortcut = new AppShortcut(
            Guid.NewGuid(),
            "Packaged app",
            0,
            new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.PackagedApplication,
                    @"C:\Program Files\WindowsApps\Contoso.App\App.exe",
                    @"C:\Program Files\WindowsApps\Contoso.App_1.0\App.exe",
                    "Contoso.App_123!App",
                    "Contoso.App_123"),
                null));

        var updated = shortcut with { TargetPath = targetPath };
        var binding = updated.PlatformBindings.Windows;

        Assert.NotNull(binding);
        Assert.Equal(expectedKind, binding.Kind);
        Assert.Equal(targetPath, binding.Path);
        Assert.Equal(expectedResolvedPath, binding.LastVerifiedResolvedPath);
        Assert.Null(binding.AppUserModelId);
        Assert.Null(binding.PackageFamilyName);
    }

    [Fact]
    public void TargetPath_setter_preserves_resolved_shell_link_for_equivalent_path()
    {
        var binding = new WindowsTargetBinding(
            WindowsTargetKind.ShellLink,
            @"C:\Links\Editor.lnk",
            @"C:\Apps\Editor.exe",
            "Contoso.Editor!App",
            "Contoso.Editor_123");
        var shortcut = new AppShortcut(
            Guid.NewGuid(),
            "Editor",
            0,
            new TargetPlatformBindings(binding, null));

        var updated = shortcut with
        {
            TargetPath = @"c:/links/./editor.lnk"
        };

        Assert.Equal(binding, updated.PlatformBindings.Windows);
    }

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
