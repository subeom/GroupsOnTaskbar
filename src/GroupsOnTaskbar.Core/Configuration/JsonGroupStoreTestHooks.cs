namespace GroupsOnTaskbar.Core.Configuration;

internal sealed class JsonGroupStoreTestHooks
{
    public Action<string, string>? BeforeMove { get; init; }

    public Action<string>? BeforeReadSourceForReset { get; init; }

    public Action<string>? BeforeBackupVerification { get; init; }

    public Action<string>? BeforeOpenBackupForVerification { get; init; }

    public Action<string>? BeforeFinalBackupVerification { get; init; }

    public Action<string>? BeforeResetPublish { get; init; }

    public Action<string>? BeforeDeleteResetJournal { get; init; }
}
