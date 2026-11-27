namespace GroupsOnTaskbar.Core.Launch;

public interface IShellExecutor
{
    ShellExecutionReceipt Execute(string normalizedTargetPath);
}
