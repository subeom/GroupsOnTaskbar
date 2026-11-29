using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.App.Windows;

public static class ManagerWindowStateTransition
{
    public const string ConfigurationConflictMessage =
        "Configuration changed elsewhere. Finish or cancel pending changes, then close/reopen the Manager.";

    public const string PendingChangesTransitionMessage =
        "The configuration is available again, but pending Manager changes are preserved. Finish or cancel them, then close/reopen the Manager.";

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

        if (hasPendingChanges)
        {
            return false;
        }

        if (!IsUsableIncomingState(incomingState)
            || isInteractionLocked)
        {
            return false;
        }

        if (IsUnavailableState(previousState))
        {
            return true;
        }

        return IsNormalState(previousState)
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

        if (!IsNormalState(previousState)
            && !IsUnavailableState(previousState))
        {
            return false;
        }

        return IsUsableIncomingState(incomingState)
            && hasPendingChanges
            && !isInteractionLocked
            && !currentConfig.Equals(committedSnapshot);
    }

    public static string? GetBlockedTransitionMessage(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig,
        ManagerViewModel existingViewModel)
    {
        ArgumentNullException.ThrowIfNull(existingViewModel);

        return GetBlockedTransitionMessage(
            previousState,
            incomingState,
            currentConfig,
            existingViewModel.CommittedSnapshot,
            existingViewModel.HasPendingChanges,
            existingViewModel.IsInteractionLocked);
    }

    public static bool ShouldRefreshTargetAvailability(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig,
        ManagerViewModel existingViewModel,
        string? runtimeUnavailableMessage)
    {
        ArgumentNullException.ThrowIfNull(currentConfig);
        ArgumentNullException.ThrowIfNull(existingViewModel);

        return runtimeUnavailableMessage is null
            && IsNormalState(previousState)
            && IsUsableIncomingState(incomingState)
            && currentConfig.Equals(existingViewModel.CommittedSnapshot)
            && !ShouldRebuildManagerViewModel(
                previousState,
                incomingState,
                currentConfig,
                existingViewModel);
    }

    public static string? GetBlockedTransitionMessage(
        ManagerState previousState,
        ConfigurationLoadState? incomingState,
        LauncherConfiguration currentConfig,
        LauncherConfiguration committedSnapshot,
        bool hasPendingChanges,
        bool isInteractionLocked)
    {
        ArgumentNullException.ThrowIfNull(currentConfig);
        ArgumentNullException.ThrowIfNull(committedSnapshot);

        if (ShouldReportConfigurationConflict(
                previousState,
                incomingState,
                currentConfig,
                committedSnapshot,
                hasPendingChanges,
                isInteractionLocked))
        {
            return ConfigurationConflictMessage;
        }

        return IsUnavailableState(previousState)
            && IsUsableIncomingState(incomingState)
            && hasPendingChanges
                ? PendingChangesTransitionMessage
                : null;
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
