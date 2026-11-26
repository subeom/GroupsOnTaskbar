using System.Collections.ObjectModel;

namespace GroupsOnTaskbar.Core.Models;

public static class ParityFeatureRegistry
{
    public static IReadOnlyDictionary<string, FeatureContractVersion> Current { get; } =
        new ReadOnlyDictionary<string, FeatureContractVersion>(
            new Dictionary<string, FeatureContractVersion>(StringComparer.Ordinal)
            {
                ["entry.independent"] = FeatureContractVersion.Create("entry.independent", 1, 0),
                ["fan.radial"] = FeatureContractVersion.Create("fan.radial", 1, 0),
                ["fan.multi-tier"] = FeatureContractVersion.Create("fan.multi-tier", 1, 0),
                ["placement.monitor"] = FeatureContractVersion.Create("placement.monitor", 1, 0),
                ["status.running"] = FeatureContractVersion.Create("status.running", 1, 0),
                ["status.attention"] = FeatureContractVersion.Create("status.attention", 1, 0),
                ["config.atomic"] = FeatureContractVersion.Create("config.atomic", 1, 0)
            });
}
