using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public interface IGroupReader
{
    Task<LauncherConfiguration> LoadAsync(
        CancellationToken cancellationToken = default);

    async Task<ConfigurationLoadState> LoadStateAsync(
        CancellationToken cancellationToken = default)
    {
        var configuration = await LoadAsync(cancellationToken).ConfigureAwait(false);
        return new ConfigurationLoadState(
            ConfigurationLoadKind.Loaded,
            configuration,
            string.Empty,
            Array.Empty<string>());
    }
}
