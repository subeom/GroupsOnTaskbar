namespace GroupsOnTaskbar.Core.Launch;

public enum LaunchStatus
{
    Started,
    ActivatedExisting,
    AcceptedUnconfirmed,
    TargetMissing,
    AccessDenied,
    ElevationRequired,
    LaunchRejected,
    Unconfirmed
}

public sealed record LaunchResult(
    LaunchStatus Status,
    int? ProcessId = null,
    int? NativeErrorCode = null,
    string? UserMessage = null,
    DateTimeOffset? ConfirmedAtUtc = null)
{
    public LaunchResult(LaunchStatus status, string? userMessage)
        : this(status, null, null, userMessage, null)
    {
    }

    public void Deconstruct(out LaunchStatus status, out string? userMessage)
    {
        status = Status;
        userMessage = UserMessage;
    }
}
