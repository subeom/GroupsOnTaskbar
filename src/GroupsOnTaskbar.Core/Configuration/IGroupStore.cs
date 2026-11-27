using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public interface IGroupStore : IGroupReader
{
    Task SaveAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default);

    Task<string> BackUpAndResetAsync(
        CancellationToken cancellationToken = default);

    Task<string> BackUpAndResetAsync(
        ConfigurationSourceFingerprint expectedSource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedSource);
        return BackUpAndResetAsync(cancellationToken);
    }
}
