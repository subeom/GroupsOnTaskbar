using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.App.Windows;

public static class ManagerWindowStateTransition
{
    public static bool ShouldRebuildManagerViewModel(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig)
    {
        ArgumentNullException.ThrowIfNull(currentConfig);

        if (previousState is not ManagerState.RuntimeUnavailable
            and not ManagerState.ConfigCorrupt
            and not ManagerState.ConfigUnreadable
            and not ManagerState.UnsupportedSchema)
        {
            return false;
        }

        return incomingState is null
            || incomingState.Kind is ConfigurationLoadKind.Loaded
                or ConfigurationLoadKind.MigratedFromV1
                or ConfigurationLoadKind.Missing;
    }
}
