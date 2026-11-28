using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.App.Windows;

public static class ManagerWindowStateTransition
{
    public const string ConfigurationConflictMessage =
        "Configuration changed elsewhere. Save your pending changes, close, and reopen the Manager.";

    public static bool ShouldRebuildManagerViewModel(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig)
    {
        ArgumentNullException.ThrowIfNull(currentConfig);

        return IsUnavailableState(previousState)
            && IsUsableIncomingState(incomingState);
    }

    public static bool ShouldRebuildManagerViewModel(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig,
        ManagerViewModel existingViewModel)
    {
        ArgumentNullException.ThrowIfNull(existingViewModel);

        return ShouldRebuildManagerViewModel(
            previousState,
            incomingState,
            currentConfig,
            existingViewModel.CommittedSnapshot,
            existingViewModel.HasPendingChanges,
            existingViewModel.IsInteractionLocked);
    }

    public static bool ShouldRebuildManagerViewModel(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig,
        LauncherConfiguration committedSnapshot,
        bool hasPendingChanges,
        bool isInteractionLocked)
    {
        ArgumentNullException.ThrowIfNull(currentConfig);
        ArgumentNullException.ThrowIfNull(committedSnapshot);

        if (!IsUsableIncomingState(incomingState)
            || isInteractionLocked)
        {
            return false;
        }

        if (hasPendingChanges
            && !currentConfig.Equals(committedSnapshot))
        {
            return false;
        }

        if (IsUnavailableState(previousState))
        {
            return true;
        }

        return IsNormalState(previousState)
            && !hasPendingChanges
            && !currentConfig.Equals(committedSnapshot);
    }

    public static bool ShouldReportConfigurationConflict(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig,
        ManagerViewModel existingViewModel)
    {
        ArgumentNullException.ThrowIfNull(existingViewModel);

        return ShouldReportConfigurationConflict(
            previousState,
            incomingState,
            currentConfig,
            existingViewModel.CommittedSnapshot,
            existingViewModel.HasPendingChanges,
            existingViewModel.IsInteractionLocked);
    }

    public static bool ShouldReportConfigurationConflict(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig,
        LauncherConfiguration committedSnapshot,
        bool hasPendingChanges,
        bool isInteractionLocked)
    {
        ArgumentNullException.ThrowIfNull(currentConfig);
        ArgumentNullException.ThrowIfNull(committedSnapshot);

        return (IsNormalState(previousState)
                || previousState is ManagerState.RuntimeUnavailable)
            && IsUsableIncomingState(incomingState)
            && hasPendingChanges
            && !isInteractionLocked
            && !currentConfig.Equals(committedSnapshot);
    }

    private static bool IsNormalState(ManagerState state)
        => state is ManagerState.Empty
            or ManagerState.SelectedGroup
            or ManagerState.MissingTarget
            or ManagerState.EntryRepairRequired;

    private static bool IsUnavailableState(ManagerState state)
        => state is ManagerState.RuntimeUnavailable
            or ManagerState.ConfigCorrupt
            or ManagerState.ConfigUnreadable
            or ManagerState.UnsupportedSchema;

    private static bool IsUsableIncomingState(
        ConfigurationLoadState? incomingState)
        => incomingState is null
            || incomingState.Kind is ConfigurationLoadKind.Loaded
                or ConfigurationLoadKind.MigratedFromV1
                or ConfigurationLoadKind.Missing;
}
