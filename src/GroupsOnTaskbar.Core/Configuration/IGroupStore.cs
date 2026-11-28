using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public interface IGroupStore : IGroupReader
{
    new Task<LauncherConfiguration> LoadAsync(
        CancellationToken cancellationToken = default);

    Task<LauncherConfiguration> IGroupReader.LoadAsync(
        CancellationToken cancellationToken)
        => LoadAsync(cancellationToken);

    Task SaveAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default);

    async Task<LauncherConfiguration> SaveAndGetAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        cancellationToken.ThrowIfCancellationRequested();

        await SaveAsync(configuration, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return await LoadAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task<LauncherConfiguration> SaveAndGetIfUnchangedAsync(
        LauncherConfiguration expectedConfiguration,
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedConfiguration);
        ArgumentNullException.ThrowIfNull(configuration);
        cancellationToken.ThrowIfCancellationRequested();

        var loadState = await LoadStateAsync(cancellationToken)
            .ConfigureAwait(false);
        var currentConfiguration = loadState?.Kind switch
        {
            ConfigurationLoadKind.Missing => LauncherConfiguration.Empty,
            ConfigurationLoadKind.Loaded
                or ConfigurationLoadKind.MigratedFromV1
                => loadState.Configuration,
            _ => null
        };
        if (loadState is null
            || currentConfiguration is null
            || !currentConfiguration.Equals(expectedConfiguration))
        {
            throw new IOException(
                "The saved settings changed before this edit could be saved. Reopen Settings and try again.");
        }

        return await SaveAndGetAsync(
            configuration,
            cancellationToken).ConfigureAwait(false);
    }

    Task<string> BackUpAndResetAsync(
        CancellationToken cancellationToken = default);

    Task<string> BackUpAndResetAsync(
        ConfigurationSourceFingerprint expectedSource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedSource);
        throw new NotSupportedException(
            "This group store does not support fingerprint-guarded backup and reset.");
    }
}
