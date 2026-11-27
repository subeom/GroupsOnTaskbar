using System.Text.Json.Serialization;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
[JsonSerializable(typeof(LauncherConfiguration))]
[JsonSerializable(typeof(LegacyLauncherConfiguration))]
[JsonSerializable(typeof(ConfigurationResetJournal))]
[JsonSerializable(typeof(LegacyAppGroup))]
[JsonSerializable(typeof(LegacyAppShortcut))]
[JsonSerializable(typeof(AppGroup))]
[JsonSerializable(typeof(AppShortcut))]
[JsonSerializable(typeof(TargetPlatformBindings))]
[JsonSerializable(typeof(WindowsTargetBinding))]
[JsonSerializable(typeof(MacOsTargetBinding))]
[JsonSerializable(typeof(FeatureContractVersion))]
[JsonSerializable(typeof(FeatureContractVersion[]))]
internal sealed partial class LauncherConfigurationJsonContext : JsonSerializerContext
{
}
