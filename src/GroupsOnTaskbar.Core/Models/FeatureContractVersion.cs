namespace GroupsOnTaskbar.Core.Models;

public sealed record FeatureContractVersion(
    string FeatureId,
    int Major,
    int Minor)
{
    public static FeatureContractVersion Create(
        string featureId,
        int major,
        int minor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(featureId);
        ArgumentOutOfRangeException.ThrowIfNegative(major);
        ArgumentOutOfRangeException.ThrowIfNegative(minor);
        return new(featureId, major, minor);
    }

    public override string ToString() => $"{FeatureId}@{Major}.{Minor}";
}
