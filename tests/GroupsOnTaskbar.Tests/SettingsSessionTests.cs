using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class SettingsSessionTests
{
    [Fact]
    public async Task SaveAsync_PersistsEditsAndReturnsSavedSnapshot()
    {
        var store = new FakeGroupStore();
        var session = CreateSession(LauncherConfiguration.Empty, store);

        var groupId = session.AddGroup("Utilities");
        Assert.NotNull(groupId);

        var shortcutId = session.AddShortcut(groupId.Value, "Paint", @"C:\Apps\Paint.exe");
        Assert.NotNull(shortcutId);

        var saved = await session.SaveAsync();

        Assert.Null(session.ErrorMessage);
        Assert.Equal(1, store.SaveCallCount);
        var persisted = Assert.Single(store.SavedConfigurations);
        Assert.Equal(saved.Groups.Select(group => group.Id), persisted.Groups.Select(group => group.Id));
        Assert.Equal(saved.Groups.Select(group => group.Name), persisted.Groups.Select(group => group.Name));
        Assert.Equal(saved.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.Id), persisted.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.Id));
        Assert.Equal(saved.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.DisplayName), persisted.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.DisplayName));
        Assert.Contains(saved.Groups.Single().Shortcuts, shortcut => shortcut.Id == shortcutId.Value);
    }

    [Fact]
    public async Task SaveAsync_ReturnsPersistedNormalizationForSubsequentOptimisticSave()
    {
        var original = LauncherConfiguration.Empty;
        var store = new FakeGroupStore
        {
            LoadedConfiguration = original,
            NormalizeOnSave = true
        };
        var session = CreateSession(original, store);
        Assert.NotNull(session.AddGroup("Utilities"));
        var firstSnapshot = session.Snapshot;

        var firstSaved = await session.SaveAsync(original);

        var firstPersisted = Assert.Single(store.SavedConfigurations);
        Assert.Empty(firstSnapshot.FeatureContractVersions);
        Assert.Equal(firstPersisted, firstSaved);
        Assert.Equal(
            ConfigurationValidator.Normalize(firstSnapshot),
            firstSaved);
        Assert.Equal(
            ParityFeatureRegistry.Current.Count,
            firstSaved.FeatureContractVersions.Length);
        Assert.Null(session.ErrorMessage);

        Assert.NotNull(session.AddGroup("Work"));
        var secondSaved = await session.SaveAsync(firstSaved);

        Assert.Equal(store.PersistedConfiguration, secondSaved);
        Assert.Equal(2, store.SaveCallCount);
        Assert.Null(session.ErrorMessage);
    }

    [Fact]
    public async Task SaveAsync_AfterEdit_PreservesV2ConfigurationMetadata()
    {
        var featureVersion = FeatureContractVersion.Create("entry.independent", 1, 3);
        var original = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [],
            LabelDisplayMode.Hidden,
            ShowAttentionBadge: false,
            [featureVersion]);
        var store = new FakeGroupStore
        {
            LoadedConfiguration = original
        };
        var session = CreateSession(original, store);

        Assert.NotNull(session.AddGroup("Utilities"));

        var pending = session.Snapshot;
        var saved = await session.SaveAsync();
        var persisted = Assert.Single(store.SavedConfigurations);

        AssertV2Metadata(original, pending);
        AssertV2Metadata(original, saved);
        AssertV2Metadata(original, persisted);
        Assert.Single(pending.Groups);
        Assert.NotSame(original.FeatureContractVersions, pending.FeatureContractVersions);
        Assert.NotSame(original.FeatureContractVersions, saved.FeatureContractVersions);
    }

    [Fact]
    public async Task SaveAsync_WhenStoreThrows_SetsErrorAndKeepsEdits()
    {
        var store = new FakeGroupStore
        {
            SaveException = new InvalidOperationException("Disk is unavailable.")
        };

        var session = CreateSession(LauncherConfiguration.Empty, store);
        var groupId = session.AddGroup("Utilities");
        Assert.NotNull(groupId);
        session.AddShortcut(groupId.Value, "Paint", @"C:\Apps\Paint.exe");
        var pendingSnapshot = session.Snapshot;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SaveAsync());

        Assert.Equal("Disk is unavailable.", exception.Message);
        Assert.Contains("Disk is unavailable.", session.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(1, store.SaveCallCount);
        Assert.Equal(pendingSnapshot.Groups.Select(group => group.Name), session.Snapshot.Groups.Select(group => group.Name));
        Assert.Equal(
            pendingSnapshot.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.DisplayName),
            session.Snapshot.Groups.SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.DisplayName));
    }

    [Fact]
    public async Task SaveAsync_ExplicitSnapshotPersistsCapturedConfigurationDuringLaterEdit()
    {
        var saveEntered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new FakeGroupStore
        {
            LoadedConfiguration = LauncherConfiguration.Empty,
            BeforeSaveAsync = async () =>
            {
                saveEntered.TrySetResult();
                await releaseSave.Task;
            }
        };
        var session = CreateSession(LauncherConfiguration.Empty, store);
        Assert.NotNull(session.AddGroup("Captured"));
        var captured = session.Snapshot;

        var save = session.SaveAsync(
            LauncherConfiguration.Empty,
            captured);
        await saveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            Assert.NotNull(session.AddGroup("Later"));
            Assert.Equal(2, session.Snapshot.Groups.Length);
        }
        finally
        {
            releaseSave.TrySetResult();
        }

        var saved = await save;

        Assert.Equal(captured, saved);
        Assert.Equal(captured, Assert.Single(store.SavedConfigurations));
        Assert.Equal(2, session.Snapshot.Groups.Length);
        Assert.DoesNotContain(
            saved.Groups,
            group => group.Name == "Later");
    }

    [Fact]
    public async Task SaveAsync_ExpectedConfigurationRejectsExternalChange()
    {
        var original = CreateConfiguration("Original");
        var stale = CreateConfiguration("External");
        var store = new FakeGroupStore
        {
            LoadKind = ConfigurationLoadKind.Loaded,
            LoadedConfiguration = stale
        };
        var session = CreateSession(original, store);
        Assert.NotNull(session.AddGroup("Local"));

        var exception = await Assert.ThrowsAsync<IOException>(
            () => session.SaveAsync(original));

        Assert.Contains(
            "changed",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(exception.Message, session.ErrorMessage);
        Assert.Equal(0, store.SaveCallCount);
    }

    [Fact]
    public async Task SaveAsync_StoreWithoutAtomicCompareAndSaveFailsSafely()
    {
        var store = new LegacyGroupStore(LauncherConfiguration.Empty);
        var session = CreateSessionWithLegacyStore(
            LauncherConfiguration.Empty,
            store);
        Assert.NotNull(session.AddGroup("Local"));

        var exception = await Assert.ThrowsAsync<NotSupportedException>(
            () => session.SaveAsync());

        Assert.Contains(
            "atomic compare-and-save",
            exception.Message,
            StringComparison.Ordinal);
        Assert.Equal(exception.Message, session.ErrorMessage);
        Assert.Equal(0, store.LoadCallCount);
        Assert.Equal(0, store.SaveCallCount);
    }

    [Fact]
    public async Task SaveAsync_ExpectedConfigurationAcceptsMigratedSource()
    {
        var original = CreateConfiguration("Original");
        var store = new FakeGroupStore
        {
            LoadKind = ConfigurationLoadKind.MigratedFromV1,
            LoadedConfiguration = original,
            NormalizeOnSave = true
        };
        var session = CreateSession(original, store);
        Assert.NotNull(session.AddGroup("Local"));

        var saved = await session.SaveAsync(original);

        Assert.Equal(1, store.SaveCallCount);
        Assert.Equal(store.PersistedConfiguration, saved);
        Assert.Contains(
            saved.Groups,
            group => group.Name == "Local");
        Assert.Equal(
            ParityFeatureRegistry.Current.Count,
            saved.FeatureContractVersions.Length);
    }

    [Fact]
    public async Task SaveAsync_ExpectedConfigurationRejectsUnreadableSource()
    {
        var original = CreateConfiguration("Original");
        var store = new FakeGroupStore
        {
            LoadKind = ConfigurationLoadKind.Unreadable,
            LoadedConfiguration = null
        };
        var session = CreateSession(original, store);
        Assert.NotNull(session.AddGroup("Local"));

        var exception = await Assert.ThrowsAsync<IOException>(
            () => session.SaveAsync(original));

        Assert.Contains(
            "changed",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, store.SaveCallCount);
    }

    [Fact]
    public async Task SaveAsync_ExpectedMissingEmptyConfigurationPersists()
    {
        var store = new FakeGroupStore
        {
            LoadKind = ConfigurationLoadKind.Missing,
            LoadedConfiguration = null
        };
        var session = CreateSession(LauncherConfiguration.Empty, store);
        Assert.NotNull(session.AddGroup("Local"));

        var saved = await session.SaveAsync(LauncherConfiguration.Empty);

        Assert.Single(saved.Groups);
        Assert.Equal(1, store.SaveCallCount);
    }

    [Fact]
    public void AddGroup_WhenNameIsInvalid_CapturesErrorMessage()
    {
        var session = CreateSession(LauncherConfiguration.Empty);

        var addedGroupId = session.AddGroup("   ");

        Assert.Null(addedGroupId);
        Assert.Equal("The group name is required.", session.ErrorMessage);
        Assert.Empty(session.Snapshot.Groups);
    }

    [Fact]
    public void AddShortcut_WhenTargetAlreadyExists_CapturesErrorMessage()
    {
        var groupId = Guid.NewGuid();
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    groupId,
                    "Utilities",
                    0,
                    [new AppShortcut(Guid.NewGuid(), "Paint", @"C:\Apps\Paint.exe", 0)])
            ]);

        var session = CreateSession(configuration);

        var addedShortcutId = session.AddShortcut(groupId, "Paint copy", @"c:\apps\PAINT.exe");

        Assert.Null(addedShortcutId);
        Assert.Equal("The selected target is already in this group.", session.ErrorMessage);
        Assert.Single(session.Snapshot.Groups[0].Shortcuts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void AddShortcut_WhenTargetPathIsNullOrWhitespace_CapturesArgumentError(
        string? targetPath)
    {
        var groupId = Guid.NewGuid();
        var session = CreateSession(
            new LauncherConfiguration(
                LauncherConfiguration.CurrentSchemaVersion,
                [new AppGroup(groupId, "Utilities", 0, [])]));

        var addedShortcutId = session.AddShortcut(groupId, "Tool", targetPath!);

        Assert.Null(addedShortcutId);
        Assert.Contains("target path", session.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Assert.Single(session.Snapshot.Groups).Shortcuts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void UpdateShortcut_WhenTargetPathIsNullOrWhitespace_CapturesArgumentError(
        string? targetPath)
    {
        var groupId = Guid.NewGuid();
        var shortcutId = Guid.NewGuid();
        var session = CreateSession(
            new LauncherConfiguration(
                LauncherConfiguration.CurrentSchemaVersion,
                [
                    new AppGroup(
                        groupId,
                        "Utilities",
                        0,
                        [new AppShortcut(shortcutId, "Tool", @"C:\Apps\Tool.exe", 0)])
                ]));

        var updated = session.UpdateShortcut(groupId, shortcutId, "Tool", targetPath!);

        Assert.False(updated);
        Assert.Contains("target path", session.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            @"C:\Apps\Tool.exe",
            Assert.Single(Assert.Single(session.Snapshot.Groups).Shortcuts).TargetPath);
    }

    [Fact]
    public void Cancel_DiscardsPendingEditsWithoutSaving()
    {
        var originalGroupId = Guid.NewGuid();
        var originalConfiguration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(originalGroupId, "Original", 0, [])]);

        var store = new FakeGroupStore();
        var session = CreateSession(originalConfiguration, store);

        session.AddGroup("Utilities");
        session.Cancel();

        Assert.Null(session.ErrorMessage);
        Assert.Equal(0, store.SaveCallCount);
        Assert.Single(session.Snapshot.Groups);
        Assert.Equal(originalGroupId, session.Snapshot.Groups[0].Id);
        Assert.Equal("Original", session.Snapshot.Groups[0].Name);
    }

    [Fact]
    public void Rebase_UpdatesCommittedBaselineForLaterCancel()
    {
        var original = CreateConfiguration("Original");
        var store = new FakeGroupStore();
        var session = CreateSession(original, store);
        Assert.NotNull(session.AddGroup("Committed"));
        var committed = session.Snapshot;

        Assert.True(session.HasPendingChanges);
        session.Rebase(committed);

        Assert.False(session.HasPendingChanges);
        Assert.Equal(committed, session.CommittedConfiguration);
        Assert.NotNull(session.AddGroup("Later"));
        Assert.True(session.HasPendingChanges);
        session.Cancel();
        Assert.False(session.HasPendingChanges);
        Assert.Equal(committed, session.Snapshot);
    }

    private static SettingsSession CreateSession(LauncherConfiguration configuration, FakeGroupStore? store = null)
    {
        return new SettingsSession(configuration, store ?? new FakeGroupStore(), _ => true);
    }

    private static SettingsSession CreateSessionWithLegacyStore(
        LauncherConfiguration configuration,
        LegacyGroupStore store)
        => new(configuration, store, _ => true);

    private static LauncherConfiguration CreateConfiguration(string name)
        => new(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), name, 0, [])]);

    private static void AssertV2Metadata(
        LauncherConfiguration expected,
        LauncherConfiguration actual)
    {
        Assert.Equal(expected.SchemaVersion, actual.SchemaVersion);
        Assert.Equal(expected.LabelDisplayMode, actual.LabelDisplayMode);
        Assert.Equal(expected.ShowAttentionBadge, actual.ShowAttentionBadge);
        Assert.Equal(expected.FeatureContractVersions, actual.FeatureContractVersions);
    }

    private sealed class FakeGroupStore : IGroupStore
    {
        private LauncherConfiguration? _persistedConfiguration;

        public List<LauncherConfiguration> SavedConfigurations { get; } = [];

        public int SaveCallCount { get; private set; }

        public Exception? SaveException { get; init; }

        public bool NormalizeOnSave { get; init; }

        public Func<Task>? BeforeSaveAsync { get; init; }

        public ConfigurationLoadKind LoadKind { get; init; } =
            ConfigurationLoadKind.Loaded;

        public LauncherConfiguration? LoadedConfiguration { get; init; } =
            LauncherConfiguration.Empty;

        public LauncherConfiguration? PersistedConfiguration
            => _persistedConfiguration;

        public Task<string> BackUpAndResetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(string.Empty);

        public Task<LauncherConfiguration> LoadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(
                _persistedConfiguration
                ?? LoadedConfiguration
                ?? LauncherConfiguration.Empty);

        public Task<ConfigurationLoadState> LoadStateAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(
                new ConfigurationLoadState(
                    LoadKind,
                    _persistedConfiguration ?? LoadedConfiguration,
                    "settings-v1.json",
                    []));

        public async Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            if (SaveException is not null)
            {
                throw SaveException;
            }

            if (BeforeSaveAsync is not null)
            {
                await BeforeSaveAsync();
            }

            var persisted = NormalizeOnSave
                ? ConfigurationValidator.Normalize(configuration)
                : configuration;
            _persistedConfiguration = persisted;
            SavedConfigurations.Add(persisted);
        }

        public async Task<LauncherConfiguration> SaveAndGetIfUnchangedAsync(
            LauncherConfiguration expectedConfiguration,
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(expectedConfiguration);
            ArgumentNullException.ThrowIfNull(configuration);
            cancellationToken.ThrowIfCancellationRequested();

            var current = (LoadKind switch
            {
                ConfigurationLoadKind.Missing => LauncherConfiguration.Empty,
                ConfigurationLoadKind.Loaded
                    or ConfigurationLoadKind.MigratedFromV1
                    => _persistedConfiguration ?? LoadedConfiguration,
                _ => null
            });
            if (current is null || !current.Equals(expectedConfiguration))
            {
                throw new IOException(
                    "The saved settings changed before this edit could be saved. Reopen Settings and try again.");
            }

            await SaveAsync(configuration, cancellationToken);
            return _persistedConfiguration!;
        }
    }

    private sealed class LegacyGroupStore(
        LauncherConfiguration configuration) : IGroupStore
    {
        public int LoadCallCount { get; private set; }

        public int SaveCallCount { get; private set; }

        public Task<LauncherConfiguration> LoadAsync(
            CancellationToken cancellationToken = default)
        {
            LoadCallCount++;
            return Task.FromResult(configuration);
        }

        public Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            return Task.CompletedTask;
        }

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(string.Empty);
    }
}
