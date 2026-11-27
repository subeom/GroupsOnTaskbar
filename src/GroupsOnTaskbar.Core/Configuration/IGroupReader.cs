using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public interface IGroupReader
{
    Task<LauncherConfiguration> LoadAsync(
        CancellationToken cancellationToken = default);

    async Task<ConfigurationLoadState> LoadStateAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var configuration = await LoadAsync(cancellationToken).ConfigureAwait(false);
            return new ConfigurationLoadState(
                ConfigurationLoadKind.Loaded,
                configuration,
                string.Empty,
                Array.Empty<string>());
        }
        catch (CorruptConfigurationException exception)
        {
            return new ConfigurationLoadState(
                ConfigurationLoadKind.Corrupt,
                null,
                exception.SettingsPath,
                exception.Reasons,
                SourceFingerprint: null);
        }
    }
}
