using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

internal static class TestConfiguration
{
    public static LauncherConfiguration V2(params AppGroup[] groups)
        => new(
            LauncherConfiguration.CurrentSchemaVersion,
            groups,
            LabelDisplayMode.HoverOrFocus,
            ShowAttentionBadge: true,
            FeatureContractVersions: []);

    public static LauncherConfiguration EmptyV2 => V2();

    public static AppGroup Group(
        Guid id,
        string name,
        params AppShortcut[] shortcuts)
        => Group(id, name, 0, shortcuts);

    public static AppGroup Group(
        Guid id,
        string name,
        int order,
        params AppShortcut[] shortcuts)
    {
        var idStem = id.ToString("N")[..8];
        return new(
            id,
            name,
            order,
            $"Taskbar Group-{idStem}.lnk",
            shortcuts,
            GroupIconAppearance.Default);
    }

    public static AppShortcut WindowsShortcut(
        Guid id,
        string displayName,
        string path = @"C:\Apps\Test App.exe",
        int order = 0)
        => new(
            id,
            displayName,
            order,
            new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.Executable,
                    path,
                    path,
                    null),
                null));

    public static WindowsTargetBinding WindowsBinding(string path)
        => new(
            WindowsTargetKind.Executable,
            path,
            path,
            null);

    public static AppGroup ReorderLastFirst(AppGroup group)
    {
        var ordered = group.Shortcuts.Reverse().Select(
            (shortcut, index) => shortcut with { SortOrder = index }).ToArray();
        return group with { Shortcuts = ordered };
    }
}
