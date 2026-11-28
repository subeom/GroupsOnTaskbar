using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class SettingsViewModelShortcutSyncTests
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
        var viewModel = new SettingsViewModel(session, service, previous);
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
        var viewModel = new SettingsViewModel(session, service, previous);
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
        var viewModel = new SettingsViewModel(session, service, previous);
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
        var viewModel = new SettingsViewModel(session, service, previous);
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
        var viewModel = new SettingsViewModel(session, service, previous);
        viewModel.SelectedGroup = viewModel.Groups.Single();
        viewModel.DeleteSelectedGroup();

        await Assert.ThrowsAsync<IOException>(
            () => viewModel.SaveAsync());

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
        var viewModel = new SettingsViewModel(session, service, previous);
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
        var viewModel = new SettingsViewModel(session, service, previous);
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
    public async Task SaveAsync_AdvancesBaselineWhenSyncThrowsAfterSave()
    {
        var previous = LauncherConfiguration.Empty;
        var store = new RecordingGroupStore(previous);
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
            SyncFailuresRemaining = 1
        };
        var viewModel = new SettingsViewModel(session, service, previous);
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

        public LauncherConfiguration PersistedConfiguration { get; private set; }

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

        public Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            if (SaveCallCount <= SaveFailuresRemaining)
            {
                throw new IOException("simulated configuration save failure");
            }

            PersistedConfiguration = NormalizeOnSave
                ? ConfigurationValidator.Normalize(configuration)
                : configuration;
            SavedConfigurations.Add(PersistedConfiguration);
            return Task.CompletedTask;
        }
    }

    private sealed record ShortcutConfigurationCall(
        LauncherConfiguration Previous,
        LauncherConfiguration Current);
}
