namespace GroupsOnTaskbar.Core.Models;

public sealed record LegacyLauncherConfiguration(
    int SchemaVersion,
    LegacyAppGroup[] Groups)
{
    public const int SchemaVersionOne = 1;
}

public sealed record LegacyAppGroup(
    Guid Id,
    string Name,
    int SortOrder,
    LegacyAppShortcut[] Shortcuts);

public sealed record LegacyAppShortcut(
    Guid Id,
    string DisplayName,
    string TargetPath,
    int SortOrder);
