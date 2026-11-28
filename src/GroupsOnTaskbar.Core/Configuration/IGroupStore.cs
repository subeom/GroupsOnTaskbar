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
