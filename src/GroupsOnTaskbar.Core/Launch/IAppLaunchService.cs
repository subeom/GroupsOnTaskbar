using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Launch;

public interface IAppLaunchService
{
    Task<LaunchResult> LaunchAsync(
        WindowsTargetBinding binding,
        CancellationToken cancellationToken);

    LaunchResult Launch(string targetPath)
    {
        var kind = targetPath?.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) == true
            ? WindowsTargetKind.ShellLink
            : WindowsTargetKind.Executable;
        var binding = new WindowsTargetBinding(kind, targetPath!, null, null);

        return LaunchAsync(binding, CancellationToken.None).GetAwaiter().GetResult();
    }
}
