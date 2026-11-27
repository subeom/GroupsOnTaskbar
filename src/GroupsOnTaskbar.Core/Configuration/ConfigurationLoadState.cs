using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public enum ConfigurationLoadKind
{
    Loaded,
    Missing,
    MigratedFromV1,
    Corrupt,
    Unreadable,
    UnsupportedSchema
}

public sealed record ConfigurationLoadState(
    ConfigurationLoadKind Kind,
    LauncherConfiguration? Configuration,
    string SettingsPath,
    IReadOnlyList<string> Reasons,
    ConfigurationSourceFingerprint? SourceFingerprint = null);
