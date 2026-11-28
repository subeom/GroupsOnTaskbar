using System.Runtime.CompilerServices;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public sealed class StartupConfigurationLoader(IGroupStore groupStore)
{
    private readonly IGroupStore _groupStore = groupStore ?? throw new ArgumentNullException(nameof(groupStore));

    public async Task<StartupConfigurationLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        var state = await _groupStore.LoadStateAsync(cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            throw new IOException("The settings store did not return a configuration load state.");
        }

        return state.Kind switch
        {
            ConfigurationLoadKind.Missing
                => StartupConfigurationLoadResult.Loaded(LauncherConfiguration.Empty),
            ConfigurationLoadKind.Loaded or ConfigurationLoadKind.MigratedFromV1
                => state.Configuration is not null
                    ? StartupConfigurationLoadResult.Loaded(state.Configuration)
                    : throw CreateLoadFailure(
                        state,
                        "The settings store reported a loaded configuration without configuration data."),
            ConfigurationLoadKind.Unreadable
                => throw CreateLoadFailure(
                    state,
                    "The settings file could not be opened."),
            ConfigurationLoadKind.Corrupt or ConfigurationLoadKind.UnsupportedSchema
                => StartupConfigurationLoadResult.RequiresDecision(
                    new StartupConfigurationRecovery(
                        _groupStore,
                        state.SettingsPath,
                        state.Reasons,
                        state.SourceFingerprint)),
            _ => throw CreateLoadFailure(
                state,
                $"The settings store reported an unknown load state ({(int)state.Kind}).")
        };
    }

    private static IOException CreateLoadFailure(
        ConfigurationLoadState state,
        string summary)
    {
        var details = state.Reasons.Count > 0
            ? $" Details: {string.Join("; ", state.Reasons)}"
            : string.Empty;
        return new IOException(
            $"{summary} Settings path: '{state.SettingsPath}'.{details}");
    }
}

public enum StartupConfigurationLoadStatus
{
    Loaded,
    RequiresDecision
}

public sealed class StartupConfigurationLoadResult
{
    private StartupConfigurationLoadResult(
        StartupConfigurationLoadStatus status,
        LauncherConfiguration? configuration,
        StartupConfigurationRecovery? recovery)
    {
        Status = status;
        Configuration = configuration;
        Recovery = recovery;
    }

    public StartupConfigurationLoadStatus Status { get; }

    public LauncherConfiguration? Configuration { get; }

    public StartupConfigurationRecovery? Recovery { get; }

    public static StartupConfigurationLoadResult Loaded(LauncherConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new StartupConfigurationLoadResult(StartupConfigurationLoadStatus.Loaded, configuration, null);
    }

    public static StartupConfigurationLoadResult RequiresDecision(StartupConfigurationRecovery recovery)
    {
        ArgumentNullException.ThrowIfNull(recovery);
        return new StartupConfigurationLoadResult(StartupConfigurationLoadStatus.RequiresDecision, null, recovery);
    }
}

public enum StartupConfigurationRecoveryChoice
{
    BackUpAndReset,
    Exit
}

public sealed class StartupConfigurationRecovery : IEquatable<StartupConfigurationRecovery>
{
    private readonly IGroupStore _groupStore;

    internal StartupConfigurationRecovery(
        IGroupStore groupStore,
        string settingsPath,
        IReadOnlyList<string> reasons,
        ConfigurationSourceFingerprint? sourceFingerprint = null)
    {
        _groupStore = groupStore ?? throw new ArgumentNullException(nameof(groupStore));
        SettingsPath = settingsPath ?? throw new ArgumentNullException(nameof(settingsPath));
        ArgumentNullException.ThrowIfNull(reasons);
        Reasons = Array.AsReadOnly(reasons.ToArray());
        SourceFingerprint = sourceFingerprint;
    }

    public string SettingsPath { get; }

    public IReadOnlyList<string> Reasons { get; }

    public ConfigurationSourceFingerprint? SourceFingerprint { get; }

    public bool CanBackUpAndReset => SourceFingerprint is not null;

    public async Task<StartupConfigurationRecoveryResult> BackUpAndResetAsync(CancellationToken cancellationToken = default)
    {
        if (SourceFingerprint is null)
        {
            throw new InvalidOperationException(
                "This recovery decision has no source fingerprint, so the settings file cannot be backed up and reset. Make the file readable, then restart the app to reload it.");
        }

        var backupPath = await _groupStore
            .BackUpAndResetAsync(SourceFingerprint, cancellationToken)
            .ConfigureAwait(false);
        return StartupConfigurationRecoveryResult.FromBackUpAndReset(LauncherConfiguration.Empty, backupPath);
    }

    public StartupConfigurationRecoveryResult Exit()
        => StartupConfigurationRecoveryResult.FromExit();

    public bool Equals(StartupConfigurationRecovery? other)
    {
        return ReferenceEquals(this, other)
            || (other is not null
                && ReferenceEquals(_groupStore, other._groupStore)
                && string.Equals(SettingsPath, other.SettingsPath, StringComparison.Ordinal)
                && Reasons.SequenceEqual(other.Reasons, StringComparer.Ordinal)
                && SourceFingerprint == other.SourceFingerprint);
    }

    public override bool Equals(object? obj)
        => Equals(obj as StartupConfigurationRecovery);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(_groupStore));
        hash.Add(SettingsPath, StringComparer.Ordinal);
        foreach (var reason in Reasons)
        {
            hash.Add(reason, StringComparer.Ordinal);
        }

        hash.Add(SourceFingerprint);
        return hash.ToHashCode();
    }

    public static bool operator ==(
        StartupConfigurationRecovery? left,
        StartupConfigurationRecovery? right)
        => left?.Equals(right) ?? right is null;

    public static bool operator !=(
        StartupConfigurationRecovery? left,
        StartupConfigurationRecovery? right)
        => !(left == right);
}

public sealed class StartupConfigurationRecoveryResult
{
    private StartupConfigurationRecoveryResult(
        StartupConfigurationRecoveryChoice choice,
        LauncherConfiguration? configuration,
        string? backupPath)
    {
        Choice = choice;
        Configuration = configuration;
        BackupPath = backupPath;
    }

    public StartupConfigurationRecoveryChoice Choice { get; }

    public LauncherConfiguration? Configuration { get; }

    public string? BackupPath { get; }

    public static StartupConfigurationRecoveryResult FromBackUpAndReset(
        LauncherConfiguration configuration,
        string backupPath)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new StartupConfigurationRecoveryResult(
            StartupConfigurationRecoveryChoice.BackUpAndReset,
            configuration,
            backupPath);
    }

    public static StartupConfigurationRecoveryResult FromExit()
        => new(StartupConfigurationRecoveryChoice.Exit, null, null);
}
