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

public sealed record LaunchResult
{
    public LaunchResult(
        LaunchStatus Status,
        int? ProcessId = null,
        int? NativeErrorCode = null,
        string? UserMessage = null,
        DateTimeOffset? ConfirmedAtUtc = null)
    {
        if (!Enum.IsDefined(Status))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Status),
                Status,
                "The launch status is invalid.");
        }

        switch (Status)
        {
            case LaunchStatus.Started:
                RequirePositiveProcessId(ProcessId);
                RequireNoNativeErrorCode(Status, NativeErrorCode);
                RequireConfirmation(Status, ConfirmedAtUtc);
                break;

            case LaunchStatus.ActivatedExisting:
                RequireNoProcessId(Status, ProcessId);
                RequireNoNativeErrorCode(Status, NativeErrorCode);
                RequireConfirmation(Status, ConfirmedAtUtc);
                break;

            case LaunchStatus.AcceptedUnconfirmed:
            case LaunchStatus.TargetMissing:
            case LaunchStatus.Unconfirmed:
                RequireNoProcessId(Status, ProcessId);
                RequireNoNativeErrorCode(Status, NativeErrorCode);
                RequireNoConfirmation(Status, ConfirmedAtUtc);
                break;

            case LaunchStatus.AccessDenied:
                RequireNoProcessId(Status, ProcessId);
                RequireNativeErrorCode(Status, NativeErrorCode, 5);
                RequireNoConfirmation(Status, ConfirmedAtUtc);
                break;

            case LaunchStatus.ElevationRequired:
                RequireNoProcessId(Status, ProcessId);
                RequireNativeErrorCode(Status, NativeErrorCode, 740);
                RequireNoConfirmation(Status, ConfirmedAtUtc);
                break;

            case LaunchStatus.LaunchRejected:
                RequireNoProcessId(Status, ProcessId);
                RequireNoConfirmation(Status, ConfirmedAtUtc);
                if (NativeErrorCode is 5 or 740)
                {
                    throw new ArgumentException(
                        "Native access-denied and elevation errors require their specific launch statuses.",
                        nameof(NativeErrorCode));
                }

                break;
        }

        this.Status = Status;
        this.ProcessId = ProcessId;
        this.NativeErrorCode = NativeErrorCode;
        this.UserMessage = UserMessage;
        this.ConfirmedAtUtc = ConfirmedAtUtc;
    }

    public LaunchResult(LaunchStatus status, string? userMessage)
        : this(status, null, null, userMessage, null)
    {
    }

    public LaunchStatus Status { get; }

    public int? ProcessId { get; }

    public int? NativeErrorCode { get; }

    public string? UserMessage { get; }

    public DateTimeOffset? ConfirmedAtUtc { get; }

    public void Deconstruct(out LaunchStatus status, out string? userMessage)
    {
        status = Status;
        userMessage = UserMessage;
    }

    public void Deconstruct(
        out LaunchStatus Status,
        out int? ProcessId,
        out int? NativeErrorCode,
        out string? UserMessage,
        out DateTimeOffset? ConfirmedAtUtc)
    {
        Status = this.Status;
        ProcessId = this.ProcessId;
        NativeErrorCode = this.NativeErrorCode;
        UserMessage = this.UserMessage;
        ConfirmedAtUtc = this.ConfirmedAtUtc;
    }

    private static void RequirePositiveProcessId(int? processId)
    {
        if (processId is not > 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ProcessId),
                processId,
                "A started launch result requires a positive process ID.");
        }
    }

    private static void RequireNoProcessId(
        LaunchStatus status,
        int? processId)
    {
        if (processId is not null)
        {
            throw new ArgumentException(
                $"A {status} launch result cannot carry a process ID.",
                nameof(ProcessId));
        }
    }

    private static void RequireNoNativeErrorCode(
        LaunchStatus status,
        int? nativeErrorCode)
    {
        if (nativeErrorCode is not null)
        {
            throw new ArgumentException(
                $"A {status} launch result cannot carry a native error code.",
                nameof(NativeErrorCode));
        }
    }

    private static void RequireNativeErrorCode(
        LaunchStatus status,
        int? nativeErrorCode,
        int expectedNativeErrorCode)
    {
        if (nativeErrorCode != expectedNativeErrorCode)
        {
            throw new ArgumentException(
                $"A {status} launch result requires native error code {expectedNativeErrorCode}.",
                nameof(NativeErrorCode));
        }
    }

    private static void RequireConfirmation(
        LaunchStatus status,
        DateTimeOffset? confirmedAtUtc)
    {
        if (confirmedAtUtc is null)
        {
            throw new ArgumentException(
                $"A {status} launch result requires a confirmation timestamp.",
                nameof(ConfirmedAtUtc));
        }
    }

    private static void RequireNoConfirmation(
        LaunchStatus status,
        DateTimeOffset? confirmedAtUtc)
    {
        if (confirmedAtUtc is not null)
        {
            throw new ArgumentException(
                $"A {status} launch result cannot carry a confirmation timestamp.",
                nameof(ConfirmedAtUtc));
        }
    }
}
