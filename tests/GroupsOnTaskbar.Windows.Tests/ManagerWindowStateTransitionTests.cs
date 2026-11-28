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
                currentConfiguration));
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
}
