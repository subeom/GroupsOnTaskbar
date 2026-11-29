using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.App.Windows;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class ManagerViewModelShortcutSyncTests
{
    [Fact]
    public async Task SaveAsync_PersistsConfigurationBeforeSynchronizingExactPreviousEntries()
    {
        var removed = new AppGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Removed",
            0,
            []);
        var retained = new AppGroup(Guid.NewGuid(), "Retained", 1, []);
        var previous = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [removed, retained]);
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            PersistWasRequiredBeforeStage = () => store.SaveCallCount == 0,
            PersistWasRequiredBeforeSync = () => store.SaveCallCount == 1
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.SelectedGroup = viewModel.Groups.Single(
            group => group.Id == removed.Id);
        viewModel.DeleteSelectedGroup();

        var saved = await viewModel.SaveAsync();

        Assert.Single(store.SavedConfigurations);
        Assert.Equal(saved, store.SavedConfigurations[0]);
        Assert.Equal(previous, service.Previous);
        Assert.Equal(saved, service.Current);
        Assert.True(service.StageObservedUnpersistedConfiguration);
        Assert.True(service.SyncObservedPersistedConfiguration);
        Assert.False(viewModel.HasEntryShortcutSyncErrors);
        Assert.True(viewModel.HasCommittedSave);
        Assert.Equal("Close", viewModel.CancelButtonText);
        Assert.False(viewModel.CanDiscardChanges);
        Assert.All(
            viewModel.LastEntryShortcutSyncResults,
            result => Assert.True(result.IsSuccess));
    }

    [Fact]
    public async Task SaveAsync_ReportsRepairAfterKeepingSavedConfiguration()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore();
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            Result = EntryShortcutSyncResult.RepairRequired(
                @"C:\Start\Taskbar Groups\Group.lnk",
                "The icon must be repaired.")
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Work";
        viewModel.AddGroup();

        var saved = await viewModel.SaveAsync();

        Assert.Single(store.SavedConfigurations);
        Assert.Equal(saved, store.SavedConfigurations[0]);
        Assert.True(viewModel.HasEntryShortcutSyncErrors);
        Assert.StartsWith(
            "Entry repair required.",
            viewModel.ErrorMessage,
            StringComparison.Ordinal);
        Assert.Single(viewModel.LastEntryShortcutSyncResults);
    }

    [Fact]
    public async Task SaveAsync_ConfigSaveUsesPersistedSnapshotForSyncAndNextBaseline()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous)
        {
            NormalizeOnSave = true
        };
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService();
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Utilities";
        viewModel.AddGroup();
        var firstSnapshot = session.Snapshot;

        var firstSaved = await viewModel.SaveAsync();

        Assert.Empty(firstSnapshot.FeatureContractVersions);
        Assert.Equal(store.PersistedConfiguration, firstSaved);
        Assert.Equal(
            ConfigurationValidator.Normalize(firstSnapshot),
            firstSaved);
        Assert.Equal(firstSaved, service.SyncCalls[0].Current);
        Assert.Null(session.ErrorMessage);

        viewModel.GroupNameInput = "Work";
        viewModel.AddGroup();
        var secondSaved = await viewModel.SaveAsync();

        Assert.Equal(store.PersistedConfiguration, secondSaved);
        Assert.Equal(firstSaved, service.StageCalls[1].Previous);
        Assert.Equal(firstSaved, service.SyncCalls[1].Previous);
        Assert.Equal(2, store.SaveCallCount);
        Assert.Null(session.ErrorMessage);
    }

    [Fact]
    public async Task SaveAsync_FreezesSnapshotAndGuardsMutationsWhileSaving()
    {
        var saveEntered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous)
        {
            BeforeSaveAsync = async () =>
            {
                saveEntered.TrySetResult();
                await releaseSave.Task;
            }
        };
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService();
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Captured";
        viewModel.AddGroup();
        viewModel.AddShortcut("Pinned app", @"C:\Apps\Pinned.exe");
        var selectedGroup = viewModel.SelectedGroup;
        var selectedShortcut = viewModel.SelectedShortcut;
        var captured = session.Snapshot;

        var save = viewModel.SaveAsync();
        await saveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            Assert.True(viewModel.IsSaving);
            Assert.True(viewModel.IsInteractionLocked);
            Assert.False(viewModel.CanEditSettings);
            Assert.False(viewModel.CanSelectItems);
            Assert.False(viewModel.CanSave);
            Assert.False(viewModel.CanAddGroup);
            Assert.False(viewModel.CanDeleteGroup);
            Assert.False(viewModel.CanAddShortcut);

            var reentrant = await Assert.ThrowsAsync<InvalidOperationException>(
                () => viewModel.SaveAsync());
            Assert.Contains(
                "already saving",
                reentrant.Message,
                StringComparison.OrdinalIgnoreCase);

            viewModel.GroupNameInput = "Later";
            viewModel.AddGroup();
            Assert.Single(session.Snapshot.Groups);
            Assert.DoesNotContain(
                session.Snapshot.Groups,
                group => group.Name == "Later");
            viewModel.SelectedGroup = null;
            viewModel.SelectedShortcut = null;
            Assert.Same(selectedGroup, viewModel.SelectedGroup);
            Assert.Same(selectedShortcut, viewModel.SelectedShortcut);
        }
        finally
        {
            releaseSave.TrySetResult();
        }

        var saved = await save;

        Assert.Equal(captured, saved);
        Assert.Equal(captured, Assert.Single(store.SavedConfigurations));
        Assert.Equal(captured, Assert.Single(service.StageCalls).Current);
        Assert.Equal(captured, Assert.Single(service.SyncCalls).Current);
        Assert.False(viewModel.IsSaving);
        Assert.False(viewModel.IsInteractionLocked);
        Assert.True(viewModel.CanEditSettings);
        Assert.True(viewModel.CanSelectItems);
        Assert.True(viewModel.CanSave);
        Assert.False(viewModel.HasEntryShortcutSyncErrors);
    }

    [Fact]
    public async Task SaveAsync_FailureReleasesInteractionLockAndNotifiesProperties()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous)
        {
            SaveFailuresRemaining = 1
        };
        var session = new SettingsSession(previous, store, _ => true);
        var viewModel = new ManagerViewModel(session);
        viewModel.GroupNameInput = "Work";
        viewModel.AddGroup();
        var changes = new List<InteractionStateChange>();
        viewModel.PropertyChanged += (_, e) =>
            changes.Add(new InteractionStateChange(
                e.PropertyName,
                viewModel.IsSaving));

        await Assert.ThrowsAsync<IOException>(
            () => viewModel.SaveAsync());

        Assert.False(viewModel.IsSaving);
        Assert.False(viewModel.IsInteractionLocked);
        Assert.True(viewModel.CanEditSettings);
        Assert.True(viewModel.CanSelectItems);
        Assert.All(
            [
                nameof(ManagerViewModel.IsSaving),
                nameof(ManagerViewModel.IsInteractionLocked),
                nameof(ManagerViewModel.CanEditSettings),
                nameof(ManagerViewModel.CanSelectItems),
                nameof(ManagerViewModel.CanSave)
            ],
            propertyName =>
            {
                Assert.Contains(
                    changes,
                    change => change.PropertyName == propertyName
                        && change.IsSaving);
                Assert.Contains(
                    changes,
                    change => change.PropertyName == propertyName
                        && !change.IsSaving);
            });
    }

    [Fact]
    public async Task SaveAsync_StageFailureAbortsConfigurationSave()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            StageResult = EntryShortcutSyncResult.Failed(
                "entry-shortcut-deletions.json",
                new IOException("simulated stage failure"),
                "The pending Start shortcut deletions could not be recorded.")
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Work";
        viewModel.AddGroup();

        var exception = await Assert.ThrowsAsync<IOException>(
            () => viewModel.SaveAsync());

        Assert.Contains(
            "could not be recorded",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, store.SaveCallCount);
        Assert.Empty(store.SavedConfigurations);
        Assert.True(viewModel.HasEntryShortcutSyncErrors);
        Assert.False(viewModel.IsSaving);
        Assert.StartsWith(
            "Entry repair required.",
            viewModel.ErrorMessage,
            StringComparison.Ordinal);
        Assert.Single(viewModel.LastEntryShortcutSyncResults);
    }

    [Fact]
    public async Task SaveAsync_ConfigSaveFailureRetainsOldBaselineAndRetriesStage()
    {
        var removed = new AppGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Removed",
            0,
            []);
        var previous = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [removed]);
        var store = new RecordingGroupStore(previous)
        {
            SaveFailuresRemaining = 1
        };
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService();
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.SelectedGroup = viewModel.Groups.Single();
        viewModel.DeleteSelectedGroup();

        await Assert.ThrowsAsync<IOException>(
            () => viewModel.SaveAsync());

        Assert.False(viewModel.IsSaving);
        Assert.Equal(previous, store.PersistedConfiguration);
        Assert.Empty(store.SavedConfigurations);
        Assert.Empty(service.SyncCalls);
        Assert.Single(service.StageCalls);
        Assert.Equal(previous, service.StageCalls[0].Previous);

        var saved = await viewModel.SaveAsync();

        Assert.Equal(saved, store.PersistedConfiguration);
        Assert.Empty(saved.Groups);
        Assert.Equal(2, service.StageCalls.Count);
        Assert.Equal(previous, service.StageCalls[1].Previous);
        Assert.Single(service.SyncCalls);
        Assert.Equal(previous, service.SyncCalls[0].Previous);
        Assert.Equal(saved, service.SyncCalls[0].Current);
    }

    [Fact]
    public async Task SaveAsync_StaleStoreRejectsOneSaveWithoutSynchronizing()
    {
        var previous = LauncherConfiguration.Empty;
        var stale = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "External", 0, [])]);
        var store = new RecordingGroupStore(stale);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService();
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Local";
        viewModel.AddGroup();

        var exception = await Assert.ThrowsAsync<IOException>(
            () => viewModel.SaveAsync());

        Assert.Contains(
            "changed",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, store.LoadStateCallCount);
        Assert.Equal(0, store.SaveCallCount);
        Assert.Empty(service.SyncCalls);
        Assert.Single(service.StageCalls);
        Assert.False(viewModel.HasEntryShortcutSyncErrors);
        Assert.Contains(
            "changed",
            viewModel.ErrorMessage,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveAsync_StaleStoreErrorSupersedesExistingRepairError()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            Result = EntryShortcutSyncResult.RepairRequired(
                @"C:\Start\Taskbar Groups\Added.lnk",
                "The shortcut needs repair.")
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Added";
        viewModel.AddGroup();
        var saved = await viewModel.SaveAsync();
        Assert.StartsWith(
            "Entry repair required.",
            viewModel.ErrorMessage,
            StringComparison.Ordinal);

        viewModel.GroupNameInput = "Renamed";
        viewModel.ApplyGroupName();
        store.ReplacePersistedConfiguration(
            saved with
            {
                Groups =
                [
                    new AppGroup(
                        Guid.NewGuid(),
                        "External",
                        0,
                        [])
                ]
            });

        var exception = await Assert.ThrowsAsync<IOException>(
            () => viewModel.SaveAsync());

        Assert.Contains(
            "changed",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "changed",
            viewModel.ErrorMessage,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "Entry repair required.",
            viewModel.ErrorMessage,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAsync_AdvancesBaselineAfterMixedSyncFailure()
    {
        var retained = new AppGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Retained",
            0,
            []);
        var previous = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [retained]);
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            SyncResults =
            [
                EntryShortcutSyncResult.Failed(
                    @"C:\Start\Taskbar Groups\Added.lnk",
                    new IOException("simulated mixed synchronization failure")),
                EntryShortcutSyncResult.Unchanged(
                    @"C:\Start\Taskbar Groups\Manager.lnk")
            ]
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Added";
        viewModel.AddGroup();
        var added = session.Snapshot.Groups.Single(
            group => group.Id != retained.Id);

        var withAdded = await viewModel.SaveAsync();

        Assert.True(viewModel.HasEntryShortcutSyncErrors);
        Assert.Contains(
            withAdded.Groups,
            group => group.Id == added.Id);

        viewModel.SelectedGroup = viewModel.Groups.Single(
            group => group.Id == added.Id);
        viewModel.DeleteSelectedGroup();

        var saved = await viewModel.SaveAsync();

        Assert.DoesNotContain(
            saved.Groups,
            group => group.Id == added.Id);
        Assert.Equal(2, service.StageCalls.Count);
        Assert.Contains(
            service.StageCalls[1].Previous.Groups,
            group => group.Id == added.Id);
        Assert.Equal(2, service.SyncCalls.Count);
        Assert.Contains(
            service.SyncCalls[1].Previous.Groups,
            group => group.Id == added.Id);
        Assert.False(viewModel.HasEntryShortcutSyncErrors);
    }

    [Fact]
    public async Task SaveAsync_SuccessfulEditPreservesRepairWithoutSessionError()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            SyncResults =
            [
                EntryShortcutSyncResult.RepairRequired(
                    @"C:\Start\Taskbar Groups\Added.lnk",
                    "The shortcut needs repair."),
                EntryShortcutSyncResult.Unchanged(
                    @"C:\Start\Taskbar Groups\Added.lnk")
            ]
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Added";
        viewModel.AddGroup();

        await viewModel.SaveAsync();
        var repairMessage = viewModel.ErrorMessage;

        Assert.StartsWith(
            "Entry repair required.",
            repairMessage,
            StringComparison.Ordinal);

        viewModel.GroupNameInput = "Renamed";
        viewModel.ApplyGroupName();

        Assert.Equal(repairMessage, viewModel.ErrorMessage);
        Assert.True(viewModel.HasErrorMessage);
    }

    [Fact]
    public async Task SaveAsync_SuccessfulSyncRetryClearsRepair()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            SyncResults =
            [
                EntryShortcutSyncResult.RepairRequired(
                    @"C:\Start\Taskbar Groups\Added.lnk",
                    "The shortcut needs repair."),
                EntryShortcutSyncResult.Unchanged(
                    @"C:\Start\Taskbar Groups\Added.lnk")
            ]
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Added";
        viewModel.AddGroup();

        await viewModel.SaveAsync();

        Assert.StartsWith(
            "Entry repair required.",
            viewModel.ErrorMessage,
            StringComparison.Ordinal);

        await viewModel.SaveAsync();

        Assert.Null(viewModel.ErrorMessage);
        Assert.False(viewModel.HasErrorMessage);
        Assert.False(viewModel.HasEntryShortcutSyncErrors);
    }

    [Fact]
    public async Task SaveAsync_AdvancesBaselineWhenSyncThrowsAfterSave()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            SyncFailuresRemaining = 1
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Added";
        viewModel.AddGroup();
        var added = session.Snapshot.Groups.Single();

        var firstSaved = await viewModel.SaveAsync();

        Assert.Contains(
            firstSaved.Groups,
            group => group.Id == added.Id);
        Assert.True(viewModel.HasEntryShortcutSyncErrors);

        viewModel.SelectedGroup = viewModel.Groups.Single();
        viewModel.DeleteSelectedGroup();
        var secondSaved = await viewModel.SaveAsync();

        Assert.Empty(secondSaved.Groups);
        Assert.Contains(
            service.StageCalls[1].Previous.Groups,
            group => group.Id == added.Id);
        Assert.Contains(
            service.SyncCalls[1].Previous.Groups,
            group => group.Id == added.Id);
        Assert.False(viewModel.HasEntryShortcutSyncErrors);
    }

    [Fact]
    public async Task Cancel_AfterCommittedSyncFailureDoesNotDiscardCommittedSave()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            Result = EntryShortcutSyncResult.Failed(
                @"C:\Start\Taskbar Groups\Manager.lnk",
                new IOException("simulated sync failure"))
        };
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.GroupNameInput = "Committed";
        viewModel.AddGroup();
        var saved = await viewModel.SaveAsync();
        var committedName = Assert.Single(saved.Groups).Name;
        Assert.False(viewModel.HasPendingChanges);
        Assert.Equal("Close", viewModel.CancelButtonText);

        viewModel.GroupNameInput = "Uncommitted edit";
        viewModel.ApplyGroupName();
        Assert.True(viewModel.HasPendingChanges);
        Assert.Equal("Cancel", viewModel.CancelButtonText);
        viewModel.Cancel();

        Assert.Equal(
            committedName,
            Assert.Single(session.Snapshot.Groups).Name);
        Assert.Equal(
            committedName,
            Assert.Single(store.PersistedConfiguration.Groups).Name);
        Assert.True(viewModel.HasCommittedSave);
        Assert.True(viewModel.HasEntryShortcutSyncErrors);
        Assert.False(viewModel.HasPendingChanges);
        Assert.Equal("Close", viewModel.CancelButtonText);
    }

    [Fact]
    public void SetEntryShortcutRepairResults_PreservesStartupResults()
    {
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                LauncherConfiguration.Empty,
                new RecordingGroupStore(),
                _ => true));
        var failure = EntryShortcutSyncResult.Failed(
            "entry-shortcut-deletions.json",
            new IOException("startup repair"),
            "A pending shortcut deletion could not be replayed.");

        viewModel.SetEntryShortcutRepairResults([failure]);
        viewModel.GroupNameInput = "Unsaved";
        viewModel.AddGroup();

        Assert.True(viewModel.HasEntryShortcutSyncErrors);
        Assert.Single(viewModel.LastEntryShortcutSyncResults);
        Assert.Contains(
            "pending shortcut deletion",
            viewModel.ErrorMessage,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveSuccess_ClearsStartupRepairResults()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService();
        var viewModel = new ManagerViewModel(session, service, previous);
        viewModel.SetEntryShortcutRepairResults(
        [
            EntryShortcutSyncResult.Failed(
                "entry-shortcut-deletions.json",
                new IOException("startup repair"))
        ]);

        viewModel.GroupNameInput = "Saved";
        viewModel.AddGroup();
        await viewModel.SaveAsync();

        Assert.False(viewModel.HasEntryShortcutSyncErrors);
        Assert.Empty(viewModel.LastEntryShortcutSyncResults);
        Assert.Null(viewModel.ErrorMessage);
    }

    [Fact]
    public void ApplyingSavedConfiguration_LocksAllInteraction()
    {
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                LauncherConfiguration.Empty,
                new RecordingGroupStore(),
                _ => true));

        viewModel.IsApplyingSavedConfiguration = true;

        Assert.True(viewModel.IsInteractionLocked);
        Assert.False(viewModel.CanEditSettings);
        Assert.False(viewModel.CanSelectItems);
        Assert.False(viewModel.CanSave);
        Assert.False(viewModel.CanAddGroup);

        viewModel.IsApplyingSavedConfiguration = false;

        Assert.False(viewModel.IsInteractionLocked);
        Assert.True(viewModel.CanEditSettings);
        Assert.True(viewModel.CanSave);
    }

    [Fact]
    public async Task SaveCommand_ReloadsPresentationWhileApplyLockIsActive()
    {
        var shortcutId = Guid.NewGuid();
        var targetPath = @"C:\Apps\Original.exe";
        var previous = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    "Original",
                    0,
                    [
                        new AppShortcut(
                            shortcutId,
                            "Original app",
                            targetPath,
                            0)
                    ])
            ]);
        var store = new RecordingGroupStore(previous);
        var viewModel = new ManagerViewModel(
            new SettingsSession(previous, store, _ => true),
            entryShortcutSyncService: null,
            previousConfiguration: previous,
            targetExists: _ => true);
        viewModel.GroupNameInput = "Committed";
        Assert.True(viewModel.ApplyGroupName().Success);
        viewModel.ShortcutDisplayNameInput = "Committed app";
        Assert.True(viewModel.ApplyShortcutName().Success);
        viewModel.IsApplyingSavedConfiguration = true;
        Assert.False(viewModel.CanSelectItems);

        var result = await viewModel.SaveCommandAsync();

        Assert.True(result.Success);
        Assert.True(viewModel.IsApplyingSavedConfiguration);
        Assert.False(viewModel.CanSelectItems);
        Assert.False(viewModel.HasPendingChanges);
        Assert.Equal("Committed", viewModel.GroupNameInput);
        Assert.Equal("Committed", viewModel.SelectedGroup?.Name);
        Assert.Equal(
            "Committed app",
            viewModel.ShortcutDisplayNameInput);
        Assert.Equal(targetPath, viewModel.SelectedShortcutTargetPath);
        Assert.Equal(
            viewModel.CommittedSnapshot,
            viewModel.LastSavedConfiguration);
        Assert.DoesNotContain(
            "Settings are saving",
            viewModel.ErrorMessage ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CanPreviewFan_RequiresPersistedConfiguration()
    {
        var previous = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Work", 0, [])]);
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                previous,
                new RecordingGroupStore(previous),
                _ => true));
        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) =>
            changedProperties.Add(args.PropertyName!);

        Assert.True(viewModel.CanPreviewFan);
        Assert.True(
            Assert.Single(viewModel.StateMessage.Actions).IsEnabled);

        viewModel.GroupNameInput = "Pending";
        Assert.True(viewModel.ApplyGroupName().Success);

        Assert.True(viewModel.HasPendingChanges);
        Assert.False(viewModel.CanPreviewFan);
        Assert.False(
            Assert.Single(viewModel.StateMessage.Actions).IsEnabled);
        Assert.Contains(
            nameof(ManagerViewModel.CanPreviewFan),
            changedProperties);

        changedProperties.Clear();
        var saved = await viewModel.SaveAsync();

        Assert.False(viewModel.HasPendingChanges);
        Assert.True(viewModel.CanPreviewFan);
        Assert.Equal(saved, viewModel.CommittedSnapshot);
        Assert.Contains(
            nameof(ManagerViewModel.CanPreviewFan),
            changedProperties);
        Assert.True(
            Assert.Single(viewModel.StateMessage.Actions).IsEnabled);
    }

    [Fact]
    public void EditCommands_ReturnManagerCommandResults()
    {
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                LauncherConfiguration.Empty,
                new RecordingGroupStore(),
                _ => true));

        var rejected = viewModel.AddGroup();
        var addedInput = viewModel.GroupNameInput = "Work";
        var added = viewModel.AddGroup();
        var deleted = viewModel.DeleteSelectedGroup();

        Assert.False(rejected.Success);
        Assert.Equal("Work", addedInput);
        Assert.True(added.Success);
        Assert.True(deleted.Success);
        Assert.Empty(viewModel.Groups);
    }

    [Theory]
    [InlineData(ConfigurationLoadKind.Corrupt, ManagerState.ConfigCorrupt)]
    [InlineData(ConfigurationLoadKind.Unreadable, ManagerState.ConfigUnreadable)]
    [InlineData(ConfigurationLoadKind.UnsupportedSchema, ManagerState.UnsupportedSchema)]
    public void StartupLoadState_ProjectsManagerState(
        ConfigurationLoadKind kind,
        ManagerState expected)
    {
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                LauncherConfiguration.Empty,
                new RecordingGroupStore(),
                _ => true));
        viewModel.SetStartupLoadState(
            new ConfigurationLoadState(
                kind,
                Configuration: null,
                "settings-v1.json",
                ["safe state detail"]));

        Assert.Equal(expected, viewModel.State);
        Assert.True(viewModel.IsStateBannerOpen);
        Assert.NotEmpty(viewModel.StateViewModel.Actions);
        Assert.False(viewModel.CanEditSettings);
        Assert.False(viewModel.CanSave);
        viewModel.GroupNameInput = "Blocked";
        Assert.False(viewModel.AddGroup().Success);
    }

    [Theory]
    [InlineData(ManagerState.RuntimeUnavailable)]
    [InlineData(ManagerState.ConfigCorrupt)]
    [InlineData(ManagerState.ConfigUnreadable)]
    [InlineData(ManagerState.UnsupportedSchema)]
    public async Task SaveAsync_LockedStateRejectsWithoutPersisting(
        ManagerState state)
    {
        var store = new RecordingGroupStore();
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                LauncherConfiguration.Empty,
                store,
                _ => true));

        if (state == ManagerState.RuntimeUnavailable)
        {
            viewModel.SetRuntimeUnavailable(
                "Taskbar Groups runtime could not be inspected.");
        }
        else
        {
            var loadKind = state switch
            {
                ManagerState.ConfigCorrupt => ConfigurationLoadKind.Corrupt,
                ManagerState.ConfigUnreadable =>
                    ConfigurationLoadKind.Unreadable,
                ManagerState.UnsupportedSchema =>
                    ConfigurationLoadKind.UnsupportedSchema,
                _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
            };
            viewModel.SetStartupLoadState(
                new ConfigurationLoadState(
                    loadKind,
                    Configuration: null,
                    "settings-v1.json",
                    ["private state detail"]));
        }

        Assert.Equal(state, viewModel.State);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => viewModel.SaveAsync());

        Assert.Equal(
            "Manager editing is unavailable until the current state is resolved.",
            exception.Message);
        Assert.Equal(0, store.SaveCallCount);
        Assert.False(viewModel.IsSaving);
    }

    [Fact]
    public void MissingTargetState_OffersExactRepairActions()
    {
        var target = new AppShortcut(
            Guid.NewGuid(),
            "Missing",
            @"C:\Apps\Missing.exe",
            0);
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    "Work",
                    0,
                    [target])
            ]);
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                configuration,
                new RecordingGroupStore(configuration),
                _ => true),
            entryShortcutSyncService: null,
            previousConfiguration: configuration,
            targetExists: _ => false);

        Assert.Equal(ManagerState.MissingTarget, viewModel.State);
        Assert.Equal(
            "ManagerMissingTargetState",
            viewModel.StateMessage.AutomationId);
        Assert.Collection(
            viewModel.StateMessage.Actions,
            reselect => Assert.Equal(
                ManagerStateAction.ReselectTarget,
                reselect.Action),
            remove => Assert.Equal(
                ManagerStateAction.RemoveTarget,
                remove.Action));
    }

    [Fact]
    public void RefreshTargetAvailability_UpdatesSelectedStateWithoutRebuildingPresentation()
    {
        var targetPath = @"C:\Apps\Work.exe";
        var target = new AppShortcut(
            Guid.NewGuid(),
            "Work app",
            targetPath,
            0);
        var otherTargetPath = @"C:\Apps\Other.exe";
        var otherTarget = new AppShortcut(
            Guid.NewGuid(),
            "Other app",
            otherTargetPath,
            1);
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    "Work",
                    0,
                    [target, otherTarget])
            ]);
        var availability = new Dictionary<string, bool>(
            StringComparer.OrdinalIgnoreCase)
        {
            [targetPath] = true,
            [otherTargetPath] = true
        };
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                configuration,
                new RecordingGroupStore(configuration),
                _ => true),
            entryShortcutSyncService: null,
            previousConfiguration: configuration,
            targetExists: path =>
                availability.TryGetValue(path, out var exists) && exists);
        var selectedGroup = Assert.IsType<ManagerGroupItemViewModel>(
            viewModel.SelectedGroup);
        var selectedShortcut =
            Assert.IsType<ManagerShortcutItemViewModel>(
                viewModel.SelectedShortcut);
        var managerChanges = new List<string>();
        var shortcutChanges = new List<string>();
        viewModel.PropertyChanged += (_, args) =>
            managerChanges.Add(args.PropertyName!);
        selectedShortcut.PropertyChanged += (_, args) =>
            shortcutChanges.Add(args.PropertyName!);

        Assert.Equal(ManagerState.SelectedGroup, viewModel.State);
        availability[targetPath] = false;
        availability[otherTargetPath] = false;

        viewModel.RefreshTargetAvailability();

        Assert.Same(selectedGroup, viewModel.SelectedGroup);
        Assert.Same(selectedShortcut, viewModel.SelectedShortcut);
        Assert.False(selectedShortcut.IsAvailable);
        Assert.All(viewModel.Shortcuts, shortcut =>
            Assert.False(shortcut.IsAvailable));
        Assert.Equal(ManagerState.MissingTarget, viewModel.State);
        Assert.Equal(
            "ManagerMissingTargetState",
            viewModel.StateViewModel.AutomationId);
        Assert.Contains(
            nameof(ManagerShortcutItemViewModel.IsAvailable),
            shortcutChanges);
        Assert.Contains(
            nameof(ManagerViewModel.StateViewModel),
            managerChanges);
        Assert.Contains(
            nameof(ManagerViewModel.CanReselectShortcut),
            managerChanges);

        availability[targetPath] = true;
        availability[otherTargetPath] = true;
        viewModel.RefreshTargetAvailability();

        Assert.Same(selectedGroup, viewModel.SelectedGroup);
        Assert.Same(selectedShortcut, viewModel.SelectedShortcut);
        Assert.True(selectedShortcut.IsAvailable);
        Assert.All(viewModel.Shortcuts, shortcut =>
            Assert.True(shortcut.IsAvailable));
        Assert.Equal(ManagerState.SelectedGroup, viewModel.State);
        Assert.Equal(
            "ManagerSelectedGroupState",
            viewModel.StateViewModel.AutomationId);
    }

    [Fact]
    public void RefreshOnPendingSameConfiguration_PreservesEditsAndSelection()
    {
        var targetPath = @"C:\Apps\Work.exe";
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    "Original",
                    0,
                    [
                        new AppShortcut(
                            Guid.NewGuid(),
                            "Work app",
                            targetPath,
                            0)
                    ])
            ]);
        var availability = new Dictionary<string, bool>(
            StringComparer.OrdinalIgnoreCase)
        {
            [targetPath] = true
        };
        var viewModel = new ManagerViewModel(
            new SettingsSession(
                configuration,
                new RecordingGroupStore(configuration),
                _ => true),
            entryShortcutSyncService: null,
            previousConfiguration: configuration,
            targetExists: path =>
                availability.TryGetValue(path, out var exists) && exists);
        viewModel.GroupNameInput = "Pending rename";
        Assert.True(viewModel.ApplyGroupName().Success);
        Assert.True(viewModel.HasPendingChanges);
        var selectedGroup = Assert.IsType<ManagerGroupItemViewModel>(
            viewModel.SelectedGroup);
        var selectedShortcut =
            Assert.IsType<ManagerShortcutItemViewModel>(
                viewModel.SelectedShortcut);
        var shouldRefresh =
            ManagerWindowStateTransition.ShouldRefreshTargetAvailability(
                viewModel.State,
                new ConfigurationLoadState(
                    ConfigurationLoadKind.Loaded,
                    configuration,
                    "settings-v1.json",
                    []),
                configuration,
                viewModel,
                runtimeUnavailableMessage: null);
        Assert.True(shouldRefresh);

        availability[targetPath] = false;
        viewModel.RefreshTargetAvailability();

        Assert.True(viewModel.HasPendingChanges);
        Assert.Equal(configuration, viewModel.CommittedSnapshot);
        Assert.Equal("Pending rename", viewModel.GroupNameInput);
        Assert.Equal("Pending rename", viewModel.SelectedGroup?.Name);
        Assert.Same(selectedGroup, viewModel.SelectedGroup);
        Assert.Same(selectedShortcut, viewModel.SelectedShortcut);
        Assert.False(selectedShortcut.IsAvailable);
        Assert.Equal(ManagerState.MissingTarget, viewModel.State);
    }

    [Fact]
    public async Task SaveCommandAsync_ReportsFailureWithoutThrowing()
    {
        var previous = LauncherConfiguration.Empty;
        var session = new SettingsSession(
            previous,
            new RecordingGroupStore(previous)
            {
                SaveFailuresRemaining = 1
            },
            _ => true);
        var viewModel = new ManagerViewModel(session);
        viewModel.GroupNameInput = "Work";
        viewModel.AddGroup();

        var result = await viewModel.SaveCommandAsync();

        Assert.False(result.Success);
        Assert.NotNull(result.Exception);
        Assert.True(viewModel.HasErrorMessage);
        Assert.Equal(previous, session.OriginalSnapshot);
    }

    private sealed class RecordingShortcutService
        : IEntryShortcutSyncService
    {
        private Queue<EntryShortcutSyncResult> _syncResults = new();

        public Func<bool>? PersistWasRequiredBeforeStage { get; init; }

        public Func<bool>? PersistWasRequiredBeforeSync { get; init; }

        public int SyncFailuresRemaining { get; set; }

        public EntryShortcutSyncResult StageResult { get; init; } =
            EntryShortcutSyncResult.Unchanged(
                "entry-shortcut-deletions.json");

        public EntryShortcutSyncResult Result { get; init; } =
            EntryShortcutSyncResult.Unchanged(
                @"C:\Start\Taskbar Groups\Manager.lnk");

        public EntryShortcutSyncResult[] SyncResults
        {
            init => _syncResults = new Queue<EntryShortcutSyncResult>(value);
        }

        public LauncherConfiguration? Previous { get; private set; }

        public LauncherConfiguration? Current { get; private set; }

        public List<ShortcutConfigurationCall> StageCalls { get; } = [];

        public List<ShortcutConfigurationCall> SyncCalls { get; } = [];

        public bool StageObservedUnpersistedConfiguration { get; private set; }

        public bool SyncObservedPersistedConfiguration { get; private set; }

        public EntryShortcutSyncResult StageDeletionIntents(
            LauncherConfiguration previous,
            LauncherConfiguration next)
        {
            StageCalls.Add(new(previous, next));
            StageObservedUnpersistedConfiguration =
                PersistWasRequiredBeforeStage?.Invoke() ?? true;
            return StageResult;
        }

        public EntryShortcutSyncResult[] SyncConfiguration(
            LauncherConfiguration previous,
            LauncherConfiguration current,
            Func<AppGroup, string>? iconProvider = null)
        {
            Previous = previous;
            Current = current;
            SyncCalls.Add(new(previous, current));
            SyncObservedPersistedConfiguration =
                PersistWasRequiredBeforeSync?.Invoke() ?? true;
            if (SyncFailuresRemaining > 0)
            {
                SyncFailuresRemaining--;
                throw new IOException("simulated unexpected sync failure");
            }

            return
            [
                _syncResults.Count > 0
                    ? _syncResults.Dequeue()
                    : Result
            ];
        }
    }

    private sealed class RecordingGroupStore : IGroupStore
    {
        public RecordingGroupStore(
            LauncherConfiguration? persistedConfiguration = null)
        {
            PersistedConfiguration =
                persistedConfiguration ?? LauncherConfiguration.Empty;
        }

        public List<LauncherConfiguration> SavedConfigurations { get; } = [];

        public int SaveCallCount { get; private set; }

        public int LoadStateCallCount { get; private set; }

        public int SaveFailuresRemaining { get; init; }

        public bool NormalizeOnSave { get; init; }

        public Func<Task>? BeforeSaveAsync { get; init; }

        public LauncherConfiguration PersistedConfiguration { get; private set; }

        public void ReplacePersistedConfiguration(
            LauncherConfiguration configuration)
        {
            PersistedConfiguration = configuration;
        }

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(string.Empty);

        public Task<LauncherConfiguration> LoadAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(PersistedConfiguration);

        public Task<ConfigurationLoadState> LoadStateAsync(
            CancellationToken cancellationToken = default)
        {
            LoadStateCallCount++;
            return Task.FromResult(
                new ConfigurationLoadState(
                    ConfigurationLoadKind.Loaded,
                    PersistedConfiguration,
                    "settings-v1.json",
                    []));
        }

        public async Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            if (SaveCallCount <= SaveFailuresRemaining)
            {
                throw new IOException("simulated configuration save failure");
            }

            if (BeforeSaveAsync is not null)
            {
                await BeforeSaveAsync();
            }

            PersistedConfiguration = NormalizeOnSave
                ? ConfigurationValidator.Normalize(configuration)
                : configuration;
            SavedConfigurations.Add(PersistedConfiguration);
        }

        public async Task<LauncherConfiguration> SaveAndGetIfUnchangedAsync(
            LauncherConfiguration expectedConfiguration,
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(expectedConfiguration);
            ArgumentNullException.ThrowIfNull(configuration);
            cancellationToken.ThrowIfCancellationRequested();

            LoadStateCallCount++;
            if (!PersistedConfiguration.Equals(expectedConfiguration))
            {
                throw new IOException(
                    "The saved settings changed before this edit could be saved. Reopen Settings and try again.");
            }

            await SaveAsync(configuration, cancellationToken);
            return PersistedConfiguration;
        }
    }

    private sealed record ShortcutConfigurationCall(
        LauncherConfiguration Previous,
        LauncherConfiguration Current);

    private sealed record InteractionStateChange(
        string? PropertyName,
        bool IsSaving);
}
