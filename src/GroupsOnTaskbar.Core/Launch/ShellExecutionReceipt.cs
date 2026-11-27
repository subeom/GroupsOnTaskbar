namespace GroupsOnTaskbar.Core.Launch;

public enum ShellExecutionStatus
{
    Started,
    ActivatedExisting,
    AcceptedUnconfirmed,
    Rejected
}

public sealed record ShellExecutionReceipt
{
    public ShellExecutionReceipt(
        ShellExecutionStatus Status,
        int? ProcessId = null,
        int? NativeErrorCode = null)
    {
        if (!Enum.IsDefined(Status))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Status),
                Status,
                "The shell execution status is invalid.");
        }

        switch (Status)
        {
            case ShellExecutionStatus.Started:
                if (ProcessId is not > 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(ProcessId),
                        ProcessId,
                        "A started shell execution requires a positive process ID.");
                }

                if (NativeErrorCode is not null)
                {
                    throw new ArgumentException(
                        "A started shell execution cannot carry a native error code.",
                        nameof(NativeErrorCode));
                }

                break;

            case ShellExecutionStatus.Rejected:
                RequireNoProcessId(Status, ProcessId);
                break;

            default:
                RequireNoProcessId(Status, ProcessId);
                if (NativeErrorCode is not null)
                {
                    throw new ArgumentException(
                        "Only a rejected shell execution can carry a native error code.",
                        nameof(NativeErrorCode));
                }

                break;
        }

        this.Status = Status;
        this.ProcessId = ProcessId;
        this.NativeErrorCode = NativeErrorCode;
    }

    public ShellExecutionStatus Status { get; }

    public int? ProcessId { get; }

    public int? NativeErrorCode { get; }

    public static ShellExecutionReceipt Started(int processId)
    {
        if (processId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processId),
                processId,
                "A started shell execution requires a positive process ID.");
        }

        return new(ShellExecutionStatus.Started, processId);
    }

    public static ShellExecutionReceipt ActivatedExisting()
        => new(ShellExecutionStatus.ActivatedExisting);

    public static ShellExecutionReceipt AcceptedUnconfirmed()
        => new(ShellExecutionStatus.AcceptedUnconfirmed);

    private static void RequireNoProcessId(
        ShellExecutionStatus status,
        int? processId)
    {
        if (processId is not null)
        {
            throw new ArgumentException(
                $"A {status} shell execution cannot carry a process ID.",
                nameof(processId));
        }
    }
}
