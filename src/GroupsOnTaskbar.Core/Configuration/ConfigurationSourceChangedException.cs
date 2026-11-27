namespace GroupsOnTaskbar.Core.Configuration;

public sealed class ConfigurationSourceChangedException : IOException
{
    public ConfigurationSourceChangedException(
        string settingsPath,
        Exception? innerException = null)
        : base(CreateMessage(settingsPath), innerException)
    {
        SettingsPath = settingsPath;
    }

    public string SettingsPath { get; }

    private static string CreateMessage(string settingsPath)
    {
        ArgumentNullException.ThrowIfNull(settingsPath);
        return $"The configuration file '{settingsPath}' changed, went missing, or became unreadable after it was loaded, so no reset was performed.";
    }
}
