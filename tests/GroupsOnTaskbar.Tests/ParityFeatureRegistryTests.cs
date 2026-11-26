using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

public sealed class ParityFeatureRegistryTests
{
    [Fact]
    public void Current_ContainsAllParityFeaturesAtVersionOne()
    {
        string[] expectedFeatureIds =
        [
            "config.atomic",
            "entry.independent",
            "fan.multi-tier",
            "fan.radial",
            "placement.monitor",
            "status.attention",
            "status.running"
        ];

        Assert.Equal(
            expectedFeatureIds,
            ParityFeatureRegistry.Current.Keys.OrderBy(id => id, StringComparer.Ordinal));
        Assert.All(
            ParityFeatureRegistry.Current,
            pair =>
            {
                Assert.Equal(pair.Key, pair.Value.FeatureId);
                Assert.Equal(1, pair.Value.Major);
                Assert.Equal(0, pair.Value.Minor);
            });
    }

    [Fact]
    public void Current_UsesOrdinalKeysAndCannotBeMutated()
    {
        Assert.True(ParityFeatureRegistry.Current.ContainsKey("entry.independent"));
        Assert.False(ParityFeatureRegistry.Current.ContainsKey("ENTRY.INDEPENDENT"));

        var dictionary = Assert.IsAssignableFrom<IDictionary<string, FeatureContractVersion>>(
            ParityFeatureRegistry.Current);
        Assert.True(dictionary.IsReadOnly);
        Assert.Throws<NotSupportedException>(
            () => dictionary.Add(
                "custom.feature",
                FeatureContractVersion.Create("custom.feature", 1, 0)));
    }
}
