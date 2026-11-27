using GroupsOnTaskbar.Core.Launch;

namespace GroupsOnTaskbar.Tests;

public sealed class RecordingShellExecutor : IShellExecutor
{
    public List<string> Calls { get; } = [];

    public ShellExecutionReceipt? Receipt { get; set; } = ShellExecutionReceipt.Started(4242);

    public Exception? ExceptionToThrow { get; init; }

    public ShellExecutionReceipt Execute(string normalizedTargetPath)
    {
        Calls.Add(normalizedTargetPath);

        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        return Receipt!;
    }
}
