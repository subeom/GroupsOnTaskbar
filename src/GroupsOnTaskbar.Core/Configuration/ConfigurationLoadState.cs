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

public sealed record ConfigurationLoadState
{
    private IReadOnlyList<string> _reasons = null!;

    public ConfigurationLoadState(
        ConfigurationLoadKind Kind,
        LauncherConfiguration? Configuration,
        string SettingsPath,
        IReadOnlyList<string> Reasons,
        ConfigurationSourceFingerprint? SourceFingerprint = null)
    {
        ArgumentNullException.ThrowIfNull(SettingsPath);
        ArgumentNullException.ThrowIfNull(Reasons);

        this.Kind = Kind;
        this.Configuration = Configuration;
        this.SettingsPath = SettingsPath;
        this.Reasons = Reasons;
        this.SourceFingerprint = SourceFingerprint;
    }

    public ConfigurationLoadKind Kind { get; init; }

    public LauncherConfiguration? Configuration { get; init; }

    public string SettingsPath { get; init; }

    public IReadOnlyList<string> Reasons
    {
        get => _reasons;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _reasons = Array.AsReadOnly(value.ToArray());
        }
    }

    public ConfigurationSourceFingerprint? SourceFingerprint { get; init; }

    public bool Equals(ConfigurationLoadState? other)
    {
        return ReferenceEquals(this, other)
            || (other is not null
                && Kind == other.Kind
                && Configuration == other.Configuration
                && string.Equals(SettingsPath, other.SettingsPath, StringComparison.Ordinal)
                && Reasons.SequenceEqual(other.Reasons, StringComparer.Ordinal)
                && SourceFingerprint == other.SourceFingerprint);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(Configuration);
        hash.Add(SettingsPath, StringComparer.Ordinal);
        foreach (var reason in Reasons)
        {
            hash.Add(reason, StringComparer.Ordinal);
        }

        hash.Add(SourceFingerprint);
        return hash.ToHashCode();
    }

    public void Deconstruct(
        out ConfigurationLoadKind Kind,
        out LauncherConfiguration? Configuration,
        out string SettingsPath,
        out IReadOnlyList<string> Reasons,
        out ConfigurationSourceFingerprint? SourceFingerprint)
    {
        Kind = this.Kind;
        Configuration = this.Configuration;
        SettingsPath = this.SettingsPath;
        Reasons = this.Reasons;
        SourceFingerprint = this.SourceFingerprint;
    }
}
