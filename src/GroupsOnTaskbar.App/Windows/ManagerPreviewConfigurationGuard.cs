using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.App.Windows;

/// <summary>
/// Guards Manager preview against stale committed configuration snapshots.
/// </summary>
/// <remarks>
/// The child preview fingerprint handoff is the Task16 integration gate and is intentionally not performed here.
/// </remarks>
public static class ManagerPreviewConfigurationGuard
{
    public const string ConfigurationChangedMessage =
        "Configuration changed elsewhere. Close/reopen the Manager before previewing the fan.";

    public const string GroupUnavailableMessage =
        "The selected group is no longer available. Close/reopen the Manager before previewing the fan.";

    public static ManagerCommandResult Compare(
        Guid groupId,
        LauncherConfiguration currentConfiguration,
        LauncherConfiguration committedSnapshot)
    {
        ArgumentNullException.ThrowIfNull(currentConfiguration);
        ArgumentNullException.ThrowIfNull(committedSnapshot);

        if (groupId == Guid.Empty)
        {
            return ManagerCommandResult.Failed(
                "A valid group is required to preview its fan.");
        }

        if (!currentConfiguration.Equals(committedSnapshot))
        {
            return ManagerCommandResult.Failed(
                ConfigurationChangedMessage);
        }

        return currentConfiguration.Groups.Any(
            group => group.Id == groupId)
                ? ManagerCommandResult.Succeeded(
                    "The saved group is ready to preview.")
                : ManagerCommandResult.Failed(
                    GroupUnavailableMessage);
    }
}
