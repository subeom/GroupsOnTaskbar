namespace GroupsOnTaskbar.Core.Configuration;

internal sealed record ConfigurationResetJournal(
    string DisplacedPath,
    string BackupPath,
    ConfigurationSourceFingerprint SourceFingerprint);
