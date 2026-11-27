namespace GroupsOnTaskbar.Core.Status;

public enum AppLiveStatusKind
{
    RunningConfirmed,
    RecentlyStarted,
    NotRunning,
    Unknown,
    Unavailable
}

public sealed record AppLiveStatus
{
    public AppLiveStatus(
        AppLiveStatusKind Kind,
        int? ProcessId,
        DateTimeOffset ObservedAtUtc,
        string AccessibilityText)
    {
        if (!Enum.IsDefined(Kind))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Kind),
                Kind,
                "The application live status kind is invalid.");
        }

        if (Kind is AppLiveStatusKind.RunningConfirmed
            or AppLiveStatusKind.RecentlyStarted)
        {
            if (ProcessId is not > 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ProcessId),
                    ProcessId,
                    $"A {Kind} status requires a positive process ID.");
            }
        }
        else if (ProcessId is not null)
        {
            throw new ArgumentException(
                $"A {Kind} status cannot carry a process ID.",
                nameof(ProcessId));
        }

        if (string.IsNullOrWhiteSpace(AccessibilityText))
        {
            throw new ArgumentException(
                "Accessibility text is required.",
                nameof(AccessibilityText));
        }

        this.Kind = Kind;
        this.ProcessId = ProcessId;
        this.ObservedAtUtc = ObservedAtUtc;
        this.AccessibilityText = AccessibilityText;
    }

    public AppLiveStatusKind Kind { get; }

    public int? ProcessId { get; }

    public DateTimeOffset ObservedAtUtc { get; }

    public string AccessibilityText { get; }

    public void Deconstruct(
        out AppLiveStatusKind Kind,
        out int? ProcessId,
        out DateTimeOffset ObservedAtUtc,
        out string AccessibilityText)
    {
        Kind = this.Kind;
        ProcessId = this.ProcessId;
        ObservedAtUtc = this.ObservedAtUtc;
        AccessibilityText = this.AccessibilityText;
    }
}
