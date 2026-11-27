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

    public Task<string> BackUpAndResetAsync(
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(
            "Reset is not available in the failing writer fixture.");
}
