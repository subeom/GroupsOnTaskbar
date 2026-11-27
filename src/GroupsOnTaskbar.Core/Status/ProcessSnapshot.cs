using System.Collections.Frozen;

namespace GroupsOnTaskbar.Core.Status;

public sealed record ProcessSnapshot
{
    private IReadOnlySet<int> _runningProcessIds = FrozenSet<int>.Empty;
    private IReadOnlyDictionary<int, string> _executablePathsByProcessId =
        FrozenDictionary<int, string>.Empty;

    public ProcessSnapshot(
        IReadOnlySet<int> RunningProcessIds,
        IReadOnlyDictionary<int, string> ExecutablePathsByProcessId,
        DateTimeOffset CapturedAtUtc,
        bool HasIncompletePermissionAccess = false)
    {
        this.RunningProcessIds = RunningProcessIds;
        this.ExecutablePathsByProcessId = ExecutablePathsByProcessId;
        this.CapturedAtUtc = CapturedAtUtc;
        this.HasIncompletePermissionAccess = HasIncompletePermissionAccess;
    }

    public IReadOnlySet<int> RunningProcessIds
    {
        get => _runningProcessIds;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _runningProcessIds = value.ToFrozenSet();
        }
    }

    public IReadOnlyDictionary<int, string> ExecutablePathsByProcessId
    {
        get => _executablePathsByProcessId;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _executablePathsByProcessId = value.ToFrozenDictionary();
        }
    }

    public DateTimeOffset CapturedAtUtc { get; init; }

    public bool HasIncompletePermissionAccess { get; init; }

    public static ProcessSnapshot Empty(DateTimeOffset capturedAtUtc)
        => new(
            FrozenSet<int>.Empty,
            FrozenDictionary<int, string>.Empty,
            capturedAtUtc);

    public void Deconstruct(
        out IReadOnlySet<int> RunningProcessIds,
        out IReadOnlyDictionary<int, string> ExecutablePathsByProcessId,
        out DateTimeOffset CapturedAtUtc,
        out bool HasIncompletePermissionAccess)
    {
        RunningProcessIds = this.RunningProcessIds;
        ExecutablePathsByProcessId = this.ExecutablePathsByProcessId;
        CapturedAtUtc = this.CapturedAtUtc;
        HasIncompletePermissionAccess = this.HasIncompletePermissionAccess;
    }
}
