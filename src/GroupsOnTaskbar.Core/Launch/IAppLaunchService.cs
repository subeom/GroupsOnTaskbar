using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Launch;

public interface IAppLaunchService
{
    Task<LaunchResult> LaunchAsync(
        WindowsTargetBinding binding,
        CancellationToken cancellationToken = default);
}
