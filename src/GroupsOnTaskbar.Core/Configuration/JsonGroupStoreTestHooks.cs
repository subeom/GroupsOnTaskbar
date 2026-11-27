namespace GroupsOnTaskbar.Core.Configuration;

internal sealed class JsonGroupStoreTestHooks
{
    public Action<string, string>? BeforeMove { get; init; }

    public Action<string>? BeforeBackupVerification { get; init; }
}
