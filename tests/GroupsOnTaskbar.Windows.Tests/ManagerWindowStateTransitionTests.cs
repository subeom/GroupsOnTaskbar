using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.App.Windows;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class ManagerWindowStateTransitionTests
{
    public static TheoryData<ManagerState, ConfigurationLoadKind>
        LockedToUsableTransitions => new()
        {
            {
                ManagerState.RuntimeUnavailable,
                ConfigurationLoadKind.Loaded
            },
            {
                ManagerState.ConfigCorrupt,
                ConfigurationLoadKind.MigratedFromV1
            },
            {
                ManagerState.ConfigUnreadable,
                ConfigurationLoadKind.Missing
            },
            {
                ManagerState.UnsupportedSchema,
                ConfigurationLoadKind.Loaded
            }
        };

    [Theory]
    [MemberData(nameof(LockedToUsableTransitions))]
    public void Locked_state_rebuilds_for_usable_incoming_state(
        ManagerState previousState,
        ConfigurationLoadKind incomingKind)
    {
        var currentConfiguration = LauncherConfiguration.Empty;
        var incomingState = CreateLoadState(
            incomingKind,
            currentConfiguration);

        Assert.True(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                previousState,
                incomingState,
                currentConfiguration,
                currentConfiguration,
                hasPendingChanges: false,
                isInteractionLocked: false));
    }

    [Theory]
    [InlineData(ManagerState.RuntimeUnavailable)]
    [InlineData(ManagerState.ConfigCorrupt)]
    [InlineData(ManagerState.ConfigUnreadable)]
    [InlineData(ManagerState.UnsupportedSchema)]
    public void Locked_state_rebuilds_when_no_startup_state_is_supplied(
        ManagerState previousState)
    {
        Assert.True(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                previousState,
                incomingState: null,
                LauncherConfiguration.Empty));
    }

    [Theory]
    [InlineData(ManagerState.Empty)]
    [InlineData(ManagerState.SelectedGroup)]
    [InlineData(ManagerState.MissingTarget)]
    [InlineData(ManagerState.EntryRepairRequired)]
    public void Normal_state_is_preserved_for_usable_incoming_state(
        ManagerState previousState)
    {
        var currentConfiguration = LauncherConfiguration.Empty;

        Assert.False(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                previousState,
                CreateLoadState(
                    ConfigurationLoadKind.Loaded,
                    currentConfiguration),
                currentConfiguration));
    }

    [Fact]
    public void Clean_normal_state_rebuilds_for_different_current_configuration()
    {
        var committedConfiguration = LauncherConfiguration.Empty;
        var currentConfiguration = CreateDifferentConfiguration();

        Assert.True(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                ManagerState.SelectedGroup,
                CreateLoadState(
                    ConfigurationLoadKind.Loaded,
                    currentConfiguration),
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: false,
                isInteractionLocked: false));
    }

    [Fact]
    public void Normal_state_is_preserved_for_same_current_configuration()
    {
        var configuration = CreateDifferentConfiguration();

        Assert.False(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                ManagerState.SelectedGroup,
                CreateLoadState(
                    ConfigurationLoadKind.Loaded,
                    configuration),
                configuration,
                configuration,
                hasPendingChanges: false,
                isInteractionLocked: false));
    }

    [Fact]
    public void Pending_stale_state_reports_conflict_without_rebuild()
    {
        var committedConfiguration = LauncherConfiguration.Empty;
        var currentConfiguration = CreateDifferentConfiguration();
        var incomingState = CreateLoadState(
            ConfigurationLoadKind.Loaded,
            currentConfiguration);

        Assert.False(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                ManagerState.SelectedGroup,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: true,
                isInteractionLocked: false));
        Assert.True(
            ManagerWindowStateTransition.ShouldReportConfigurationConflict(
                ManagerState.SelectedGroup,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: true,
                isInteractionLocked: false));
        Assert.StartsWith(
            "Configuration changed elsewhere.",
            ManagerWindowStateTransition.ConfigurationConflictMessage,
            StringComparison.Ordinal);
        Assert.Contains(
            "Finish or cancel pending changes, then close/reopen",
            ManagerWindowStateTransition.ConfigurationConflictMessage,
            StringComparison.Ordinal);
        Assert.Equal(
            ManagerWindowStateTransition.ConfigurationConflictMessage,
            ManagerWindowStateTransition.GetBlockedTransitionMessage(
                ManagerState.SelectedGroup,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: true,
                isInteractionLocked: false));
    }

    [Theory]
    [MemberData(nameof(LockedToUsableTransitions))]
    public void Pending_unavailable_state_preserves_same_configuration(
        ManagerState previousState,
        ConfigurationLoadKind incomingKind)
    {
        var configuration = LauncherConfiguration.Empty;
        var incomingState = CreateLoadState(
            incomingKind,
            configuration);

        Assert.False(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                previousState,
                incomingState,
                configuration,
                configuration,
                hasPendingChanges: true,
                isInteractionLocked: false));
        Assert.False(
            ManagerWindowStateTransition.ShouldReportConfigurationConflict(
                previousState,
                incomingState,
                configuration,
                configuration,
                hasPendingChanges: true,
                isInteractionLocked: false));
        Assert.Equal(
            ManagerWindowStateTransition.PendingChangesTransitionMessage,
            ManagerWindowStateTransition.GetBlockedTransitionMessage(
                previousState,
                incomingState,
                configuration,
                configuration,
                hasPendingChanges: true,
                isInteractionLocked: false));
    }

    [Theory]
    [InlineData(ManagerState.RuntimeUnavailable)]
    [InlineData(ManagerState.ConfigCorrupt)]
    [InlineData(ManagerState.ConfigUnreadable)]
    [InlineData(ManagerState.UnsupportedSchema)]
    public void Pending_unavailable_state_reports_different_configuration(
        ManagerState previousState)
    {
        var committedConfiguration = LauncherConfiguration.Empty;
        var currentConfiguration = CreateDifferentConfiguration();
        var incomingState = CreateLoadState(
            ConfigurationLoadKind.Loaded,
            currentConfiguration);

        Assert.False(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                previousState,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: true,
                isInteractionLocked: false));
        Assert.True(
            ManagerWindowStateTransition.ShouldReportConfigurationConflict(
                previousState,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: true,
                isInteractionLocked: false));
        Assert.Equal(
            ManagerWindowStateTransition.ConfigurationConflictMessage,
            ManagerWindowStateTransition.GetBlockedTransitionMessage(
                previousState,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: true,
                isInteractionLocked: false));
    }

    [Fact]
    public void Interaction_locked_state_defers_stale_rebuild()
    {
        var committedConfiguration = LauncherConfiguration.Empty;
        var currentConfiguration = CreateDifferentConfiguration();
        var incomingState = CreateLoadState(
            ConfigurationLoadKind.Loaded,
            currentConfiguration);

        Assert.False(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                ManagerState.SelectedGroup,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: false,
                isInteractionLocked: true));
        Assert.False(
            ManagerWindowStateTransition.ShouldReportConfigurationConflict(
                ManagerState.SelectedGroup,
                incomingState,
                currentConfiguration,
                committedConfiguration,
                hasPendingChanges: true,
                isInteractionLocked: true));
    }

    [Theory]
    [InlineData(ConfigurationLoadKind.Corrupt)]
    [InlineData(ConfigurationLoadKind.Unreadable)]
    [InlineData(ConfigurationLoadKind.UnsupportedSchema)]
    public void Locked_state_updates_in_place_for_another_invalid_state(
        ConfigurationLoadKind incomingKind)
    {
        var currentConfiguration = LauncherConfiguration.Empty;

        Assert.False(
            ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                ManagerState.ConfigCorrupt,
                CreateLoadState(incomingKind, currentConfiguration),
                currentConfiguration));
    }

    private static ConfigurationLoadState CreateLoadState(
        ConfigurationLoadKind kind,
        LauncherConfiguration currentConfiguration)
        => new(
            kind,
            kind is ConfigurationLoadKind.Loaded
                or ConfigurationLoadKind.MigratedFromV1
                    ? currentConfiguration
                    : null,
            @"C:\TaskbarGroups\settings-v1.json",
            []);

    private static LauncherConfiguration CreateDifferentConfiguration()
        => new(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                    "External",
                    0,
                    [])
            ]);
}
