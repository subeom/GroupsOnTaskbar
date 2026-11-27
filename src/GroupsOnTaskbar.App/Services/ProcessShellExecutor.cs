using System.Diagnostics;
using GroupsOnTaskbar.Core.Launch;

namespace GroupsOnTaskbar.App.Services;

public sealed class ProcessShellExecutor : IShellExecutor
{
    public ShellExecutionReceipt Execute(string normalizedTargetPath)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = normalizedTargetPath,
            UseShellExecute = true
        });

        return process is null
            ? ShellExecutionReceipt.AcceptedUnconfirmed()
            : ShellExecutionReceipt.Started(process.Id);
    }
}
