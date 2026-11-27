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
    int? ProcessId,
    int? NativeErrorCode,
    string? UserMessage,
    DateTimeOffset? ConfirmedAtUtc)
{
    public LaunchResult(LaunchStatus status, string? userMessage = null)
        : this(status, null, null, userMessage, null)
    {
    }
}
