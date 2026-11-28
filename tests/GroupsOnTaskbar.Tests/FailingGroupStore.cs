using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

internal sealed class FailingGroupStore(
    LauncherConfiguration original) : IGroupStore
{
    public Task<LauncherConfiguration> LoadAsync(
        CancellationToken cancellationToken = default)
        => Task.FromResult(original);

    public Task<ConfigurationLoadState> LoadStateAsync(
        CancellationToken cancellationToken = default)
        => Task.FromResult(
            new ConfigurationLoadState(
                ConfigurationLoadKind.Loaded,
                original,
                "injected-settings.json",
                []));

    public Task SaveAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default)
        => throw new IOException("Injected save failure");

    public async Task<LauncherConfiguration> SaveAndGetIfUnchangedAsync(
        LauncherConfiguration expectedConfiguration,
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedConfiguration);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!original.Equals(expectedConfiguration))
        {
            throw new IOException(
                "The saved settings changed before this edit could be saved.");
        }

        await SaveAsync(configuration, cancellationToken);
        return configuration;
    }

    public Task<string> BackUpAndResetAsync(
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(
            "Reset is not available in the failing writer fixture.");
}
