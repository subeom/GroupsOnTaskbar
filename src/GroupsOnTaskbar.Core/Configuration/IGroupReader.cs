using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public interface IGroupReader
{
    Task<LauncherConfiguration> LoadAsync(
        CancellationToken cancellationToken = default);

    Task<ConfigurationLoadState> LoadStateAsync(
        CancellationToken cancellationToken = default);
}
