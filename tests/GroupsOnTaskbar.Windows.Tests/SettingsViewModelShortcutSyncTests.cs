using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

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
        var store = new RecordingGroupStore();
        var session = new SettingsSession(previous, store, _ => true);
        var service = new RecordingShortcutService
        {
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

    private sealed class RecordingShortcutService
        : IEntryShortcutSyncService
    {
        public Func<bool>? PersistWasRequiredBeforeSync { get; init; }

        public EntryShortcutSyncResult Result { get; init; } =
            EntryShortcutSyncResult.Unchanged(
                @"C:\Start\Taskbar Groups\Manager.lnk");

        public LauncherConfiguration? Previous { get; private set; }

        public LauncherConfiguration? Current { get; private set; }

        public bool SyncObservedPersistedConfiguration { get; private set; }

        public EntryShortcutSyncResult[] SyncConfiguration(
            LauncherConfiguration previous,
            LauncherConfiguration current,
            Func<AppGroup, string>? iconProvider = null)
        {
            Previous = previous;
            Current = current;
            SyncObservedPersistedConfiguration =
                PersistWasRequiredBeforeSync?.Invoke() ?? true;
            return [Result];
        }
    }

    private sealed class RecordingGroupStore : IGroupStore
    {
        public List<LauncherConfiguration> SavedConfigurations { get; } = [];

        public int SaveCallCount { get; private set; }

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(string.Empty);

        public Task<LauncherConfiguration> LoadAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(LauncherConfiguration.Empty);

        public Task<ConfigurationLoadState> LoadStateAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(
                new ConfigurationLoadState(
                    ConfigurationLoadKind.Loaded,
                    LauncherConfiguration.Empty,
                    "settings-v1.json",
                    []));

        public Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            SavedConfigurations.Add(configuration);
            return Task.CompletedTask;
        }
    }
}
