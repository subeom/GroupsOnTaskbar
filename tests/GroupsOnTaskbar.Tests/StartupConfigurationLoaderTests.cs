using System.Reflection;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

public sealed class StartupConfigurationLoaderTests
{
    [Fact]
    public void IGroupStore_DeclaresPreTask9LoadAsyncSlotSeparately()
    {
        var storeMethod = Assert.Single(
            typeof(IGroupStore).GetMethods(
                BindingFlags.Public
                | BindingFlags.Instance
                | BindingFlags.DeclaredOnly),
            method => method.Name == nameof(IGroupStore.LoadAsync));
        var readerMethod = Assert.Single(
            typeof(IGroupReader).GetMethods(
                BindingFlags.Public
                | BindingFlags.Instance
                | BindingFlags.DeclaredOnly),
            method => method.Name == nameof(IGroupReader.LoadAsync));

        Assert.Equal(typeof(IGroupStore), storeMethod.DeclaringType);
        Assert.Equal(typeof(IGroupReader), readerMethod.DeclaringType);
        Assert.True(storeMethod.IsAbstract);
        Assert.True(readerMethod.IsAbstract);
        Assert.NotEqual(readerMethod.MetadataToken, storeMethod.MetadataToken);
    }

    [Fact]
    public async Task IGroupReaderDefaultLoadStateAsync_UsesExplicitIGroupStoreLoadAsync()
    {
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Explicit legacy", 0, [])]);
        var implementation = new ExplicitGroupStore(configuration);
        IGroupStore store = implementation;

        Assert.Same(configuration, await store.LoadAsync());

        var state = await ((IGroupReader)store).LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, state.Kind);
        Assert.Same(configuration, state.Configuration);
        Assert.Equal(string.Empty, state.SettingsPath);
        Assert.Empty(state.Reasons);
        Assert.Null(state.SourceFingerprint);
        Assert.Equal(2, implementation.LoadCallCount);
    }

    [Fact]
    public async Task IGroupStoreDefaultSaveAndGetAsync_UsesLegacySaveThenLoad()
    {
        var storeImplementation = new LegacyGroupStore();
        IGroupStore store = storeImplementation;
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Saved legacy", 0, [])]);

        var saved = await store.SaveAndGetAsync(configuration);

        Assert.Same(configuration, storeImplementation.SavedConfiguration);
        Assert.Same(configuration, saved);
        Assert.Equal(1, storeImplementation.SaveCallCount);
        Assert.Equal(1, storeImplementation.LoadCallCount);
    }

    [Fact]
    public async Task IGroupStoreDefaultSaveAndGetAsync_RejectsNullBeforeSaving()
    {
        var implementation = new LegacyGroupStore();
        IGroupStore store = implementation;

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => store.SaveAndGetAsync(null!));

        Assert.Equal(0, implementation.SaveCallCount);
        Assert.Equal(0, implementation.LoadCallCount);
    }

    [Fact]
    public async Task IGroupStoreDefaultSaveAndGetAsync_RejectsCancellationBeforeSaving()
    {
        var implementation = new LegacyGroupStore();
        IGroupStore store = implementation;
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.SaveAndGetAsync(
                LauncherConfiguration.Empty,
                cancellationSource.Token));

        Assert.Equal(0, implementation.SaveCallCount);
        Assert.Equal(0, implementation.LoadCallCount);
    }

    [Fact]
    public void SaveAndGetIfUnchangedAsync_RemainsDefaultInterfaceMethod()
    {
        var contractMethod = typeof(IGroupStore).GetMethod(
            nameof(IGroupStore.SaveAndGetIfUnchangedAsync));
        var implementationMethod = typeof(JsonGroupStore).GetMethod(
            nameof(JsonGroupStore.SaveAndGetIfUnchangedAsync));

        Assert.NotNull(contractMethod);
        Assert.NotNull(implementationMethod);
        Assert.False(contractMethod.IsAbstract);
        Assert.Equal(
            typeof(Task<LauncherConfiguration>),
            contractMethod.ReturnType);
        Assert.Equal(
            typeof(Task<LauncherConfiguration>),
            implementationMethod.ReturnType);
    }

    [Fact]
    public async Task IGroupStoreDefaultSaveAndGetIfUnchangedAsync_AcceptsMigratedExpected()
    {
        var original = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Migrated", 0, [])]);
        var implementation = new MigratedLegacyGroupStore(original);
        IGroupStore store = implementation;
        var next = original with
        {
            Groups = [.. original.Groups, new AppGroup(
                Guid.NewGuid(),
                "Added",
                1,
                [])]
        };

        var saved = await store.SaveAndGetIfUnchangedAsync(
            original,
            next);

        Assert.Same(next, saved);
        Assert.Equal(1, implementation.SaveCallCount);
        Assert.Equal(1, implementation.LoadCallCount);
    }

    [Fact]
    public async Task IGroupStoreDefaultSaveAndGetIfUnchangedAsync_RejectsStaleExpected()
    {
        var original = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Original", 0, [])]);
        var stale = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Stale", 0, [])]);
        var implementation = new LegacyGroupStore(original);
        IGroupStore store = implementation;

        await Assert.ThrowsAsync<IOException>(
            () => store.SaveAndGetIfUnchangedAsync(
                stale,
                LauncherConfiguration.Empty));

        Assert.Equal(0, implementation.SaveCallCount);
    }

    [Fact]
    public async Task LoadAsync_WhenStoreLoadsV2_ReturnsConfiguration()
    {
        var expectedConfiguration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Utilities", 0, [])]);
        var store = new StubGroupStore
        {
            LoadStateResult = Loaded(expectedConfiguration)
        };
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.Loaded, result.Status);
        Assert.Same(expectedConfiguration, result.Configuration);
        Assert.Null(result.Recovery);
        Assert.Equal(1, store.LoadStateCallCount);
        Assert.Equal(0, store.LoadCallCount);
        Assert.Equal(0, store.BackUpAndResetCallCount);
    }

    [Fact]
    public async Task LoadAsync_WhenStoreIsMissing_ReturnsEmptyV2()
    {
        var store = new StubGroupStore
        {
            LoadStateResult = State(ConfigurationLoadKind.Missing)
        };
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.Loaded, result.Status);
        Assert.Equivalent(LauncherConfiguration.Empty, result.Configuration);
        Assert.Null(result.Recovery);
    }

    [Fact]
    public async Task LoadAsync_WhenStoreMigratedV1_ReturnsMigratedConfigurationInMemory()
    {
        var migrated = V1ConfigurationMigrator.Migrate(
            LegacyConfigurationFixture.CreateTwoGroups());
        var store = new StubGroupStore
        {
            LoadStateResult = State(
                ConfigurationLoadKind.MigratedFromV1,
                migrated)
        };
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.Loaded, result.Status);
        Assert.Same(migrated, result.Configuration);
        Assert.Null(result.Recovery);
        Assert.Equal(0, store.BackUpAndResetCallCount);
        Assert.Equal(0, store.SaveCallCount);
    }

    [Theory]
    [InlineData(ConfigurationLoadKind.Corrupt)]
    [InlineData(ConfigurationLoadKind.UnsupportedSchema)]
    public async Task LoadAsync_WhenStoreRequiresRecovery_RequiresExplicitDecision(
        ConfigurationLoadKind kind)
    {
        var sourceFingerprint =
            ConfigurationSourceFingerprint.Create("invalid"u8.ToArray());
        var store = new StubGroupStore
        {
            LoadStateResult = State(
                kind,
                reasons: ["document: invalid configuration."],
                sourceFingerprint: sourceFingerprint)
        };
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.RequiresDecision, result.Status);
        Assert.Null(result.Configuration);
        Assert.NotNull(result.Recovery);
        Assert.Equal(store.LoadStateResult.SettingsPath, result.Recovery.SettingsPath);
        Assert.Equal(store.LoadStateResult.Reasons, result.Recovery.Reasons);
        Assert.Same(sourceFingerprint, result.Recovery.SourceFingerprint);
        Assert.True(result.Recovery.CanBackUpAndReset);
        Assert.Equal(0, store.BackUpAndResetCallCount);
        Assert.Equal(0, store.SaveCallCount);
    }

    [Fact]
    public async Task LoadAsync_WhenStoreIsUnreadable_ThrowsIOExceptionWithPathAndReasons()
    {
        var store = new StubGroupStore
        {
            LoadStateResult = State(
                ConfigurationLoadKind.Unreadable,
                reasons:
                [
                    "settings: Access to the path is denied.",
                    "lock: The settings lock could not be acquired."
                ])
        };
        var loader = new StartupConfigurationLoader(store);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => loader.LoadAsync());

        Assert.Contains(store.LoadStateResult.SettingsPath, exception.Message);
        Assert.All(
            store.LoadStateResult.Reasons,
            reason => Assert.Contains(reason, exception.Message));
        Assert.Equal(0, store.BackUpAndResetCallCount);
        Assert.Equal(0, store.FingerprintBackUpAndResetCallCount);
        Assert.Equal(0, store.SaveCallCount);
    }

    [Theory]
    [InlineData(ConfigurationLoadKind.Loaded)]
    [InlineData(ConfigurationLoadKind.MigratedFromV1)]
    public async Task LoadAsync_WhenLoadedStateHasNullConfiguration_ThrowsIOException(
        ConfigurationLoadKind kind)
    {
        var store = new StubGroupStore
        {
            LoadStateResult = State(kind)
        };
        var loader = new StartupConfigurationLoader(store);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => loader.LoadAsync());

        Assert.Contains(store.LoadStateResult.SettingsPath, exception.Message);
        Assert.Contains("configuration data", exception.Message);
        Assert.Equal(0, store.BackUpAndResetCallCount);
        Assert.Equal(0, store.SaveCallCount);
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenConfigurationIsCorrupt_ReturnsEmptyConfigurationAndBackupPath()
    {
        var sourceFingerprint =
            ConfigurationSourceFingerprint.Create("{ not-valid-json"u8.ToArray());
        var store = new StubGroupStore
        {
            LoadStateResult = State(
                ConfigurationLoadKind.Corrupt,
                reasons: ["document: Unexpected end of JSON input."],
                sourceFingerprint: sourceFingerprint),
            BackupPath = @"C:\Users\Test\AppData\Local\TaskbarGroups\settings-v1.corrupt-20260818-131500.json"
        };
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.RequiresDecision, result.Status);
        Assert.NotNull(result.Recovery);
        Assert.Same(sourceFingerprint, result.Recovery.SourceFingerprint);
        Assert.True(result.Recovery.CanBackUpAndReset);
        Assert.Equal(0, store.BackUpAndResetCallCount);
        Assert.Equal(0, store.FingerprintBackUpAndResetCallCount);

        var recoveryResult = await result.Recovery!.BackUpAndResetAsync();

        Assert.Equal(StartupConfigurationRecoveryChoice.BackUpAndReset, recoveryResult.Choice);
        Assert.Equivalent(LauncherConfiguration.Empty, recoveryResult.Configuration);
        Assert.Equal(store.BackupPath, recoveryResult.BackupPath);
        Assert.Equal(0, store.BackUpAndResetCallCount);
        Assert.Equal(1, store.FingerprintBackUpAndResetCallCount);
        Assert.Same(sourceFingerprint, store.LastExpectedSource);
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenFingerprintOverloadIsOmitted_ThrowsNotSupportedWithoutResetting()
    {
        var store = new LegacyGroupStore();
        var fingerprint = ConfigurationSourceFingerprint.Create("corrupt"u8.ToArray());

        var exception = await Assert.ThrowsAsync<NotSupportedException>(
            () => ((IGroupStore)store).BackUpAndResetAsync(fingerprint));

        Assert.Contains(
            "fingerprint",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, store.BackUpAndResetCallCount);
    }

    [Fact]
    public async Task LoadStateAsync_WhenLegacyGroupStoreOnlyImplementsPreTask9Members_ReturnsLoaded()
    {
        var expectedConfiguration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [new AppGroup(Guid.NewGuid(), "Legacy", 0, [])]);
        var store = new LegacyGroupStore(expectedConfiguration);

        var state = await ((IGroupReader)store).LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, state.Kind);
        Assert.Same(expectedConfiguration, state.Configuration);
        Assert.Equal(string.Empty, state.SettingsPath);
        Assert.Empty(state.Reasons);
        Assert.Null(state.SourceFingerprint);
        Assert.Equal(1, store.LoadCallCount);
    }

    [Fact]
    public async Task LoadStateAsync_WhenLegacyStoreThrowsCorrupt_ReturnsCorruptStateWithoutFingerprint()
    {
        var store = new LegacyCorruptGroupStore();

        var state = await ((IGroupReader)store).LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
        Assert.Null(state.Configuration);
        Assert.Equal(store.SettingsPath, state.SettingsPath);
        Assert.Equal(store.Reasons, state.Reasons);
        Assert.Null(state.SourceFingerprint);
        Assert.Equal(1, store.LoadCallCount);
    }

    [Fact]
    public async Task LoadAsync_WhenLegacyStoreThrowsCorrupt_RequiresFailClosedRecovery()
    {
        var store = new LegacyCorruptGroupStore();
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.RequiresDecision, result.Status);
        Assert.NotNull(result.Recovery);
        Assert.Equal(store.SettingsPath, result.Recovery.SettingsPath);
        Assert.Equal(store.Reasons, result.Recovery.Reasons);
        Assert.False(result.Recovery.CanBackUpAndReset);
        Assert.Null(result.Recovery.SourceFingerprint);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => result.Recovery!.BackUpAndResetAsync());

        Assert.Equal(0, store.BackUpAndResetCallCount);
    }

    [Fact]
    public async Task Exit_WhenConfigurationIsCorrupt_DoesNotResetStore()
    {
        var store = new StubGroupStore
        {
            LoadStateResult = State(
                ConfigurationLoadKind.Corrupt,
                reasons: ["groups[0].name: The group name is required."])
        };
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.RequiresDecision, result.Status);
        Assert.NotNull(result.Recovery);
        Assert.Equal(0, store.BackUpAndResetCallCount);

        var exitResult = result.Recovery!.Exit();

        Assert.Equal(StartupConfigurationRecoveryChoice.Exit, exitResult.Choice);
        Assert.Null(exitResult.Configuration);
        Assert.Null(exitResult.BackupPath);
        Assert.Equal(0, store.BackUpAndResetCallCount);
    }

    private static ConfigurationLoadState Loaded(LauncherConfiguration configuration)
        => State(ConfigurationLoadKind.Loaded, configuration);

    private static ConfigurationLoadState State(
        ConfigurationLoadKind kind,
        LauncherConfiguration? configuration = null,
        IReadOnlyList<string>? reasons = null,
        ConfigurationSourceFingerprint? sourceFingerprint = null)
        => new(
            kind,
            configuration,
            @"C:\Users\Test\AppData\Local\TaskbarGroups\settings-v1.json",
            reasons ?? [],
            sourceFingerprint);

    [Fact]
    public void ConfigurationLoadState_EqualityUsesReasonContentsAndSnapshotsMutableInput()
    {
        var originalReasons = new List<string> { "first" };
        var first = State(ConfigurationLoadKind.Corrupt, reasons: originalReasons);
        var second = State(
            ConfigurationLoadKind.Corrupt,
            reasons: new[] { "first" });

        originalReasons.Add("second");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.Single(first.Reasons);
        Assert.Equal("first", first.Reasons[0]);
    }

    [Fact]
    public void ConfigurationSourceFingerprint_EqualityIgnoresHexCasing()
    {
        var first = ConfigurationSourceFingerprint.Create("source"u8.ToArray());
        var second = new ConfigurationSourceFingerprint(
            first.Length,
            first.Sha256Hex.ToLowerInvariant());

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void StartupConfigurationRecovery_EqualityUsesCapturedValuesAndSnapshotsReasons()
    {
        var store = new StubGroupStore();
        var reasons = new List<string> { "invalid" };
        var sourceFingerprint = ConfigurationSourceFingerprint.Create("source"u8.ToArray());
        var first = new StartupConfigurationRecovery(
            store,
            "settings.json",
            reasons,
            sourceFingerprint);
        var second = new StartupConfigurationRecovery(
            store,
            "settings.json",
            new[] { "invalid" },
            sourceFingerprint);

        reasons.Add("changed");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.Single(first.Reasons);
        Assert.Equal("invalid", first.Reasons[0]);
    }

    private sealed class StubGroupStore : IGroupStore
    {
        public ConfigurationLoadState LoadStateResult { get; init; } =
            Loaded(LauncherConfiguration.Empty);

        public string BackupPath { get; init; } = string.Empty;

        public int LoadStateCallCount { get; private set; }

        public int LoadCallCount { get; private set; }

        public int SaveCallCount { get; private set; }

        public int BackUpAndResetCallCount { get; private set; }

        public int FingerprintBackUpAndResetCallCount { get; private set; }

        public ConfigurationSourceFingerprint? LastExpectedSource { get; private set; }

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
        {
            BackUpAndResetCallCount++;
            return Task.FromResult(BackupPath);
        }

        public Task<string> BackUpAndResetAsync(
            ConfigurationSourceFingerprint expectedSource,
            CancellationToken cancellationToken = default)
        {
            FingerprintBackUpAndResetCallCount++;
            LastExpectedSource = expectedSource;
            return Task.FromResult(BackupPath);
        }

        public Task<ConfigurationLoadState> LoadStateAsync(
            CancellationToken cancellationToken = default)
        {
            LoadStateCallCount++;
            return Task.FromResult(LoadStateResult);
        }

        public Task<LauncherConfiguration> LoadAsync(
            CancellationToken cancellationToken = default)
        {
            LoadCallCount++;
            return Task.FromResult(LoadStateResult.Configuration ?? LauncherConfiguration.Empty);
        }

        public Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class LegacyGroupStore(
        LauncherConfiguration? configuration = null) : IGroupStore
    {
        private LauncherConfiguration _configuration =
            configuration ?? LauncherConfiguration.Empty;

        public int BackUpAndResetCallCount { get; private set; }

        public int LoadCallCount { get; private set; }

        public int SaveCallCount { get; private set; }

        public LauncherConfiguration? SavedConfiguration { get; private set; }

        public Task<LauncherConfiguration> LoadAsync(CancellationToken cancellationToken = default)
        {
            LoadCallCount++;
            return Task.FromResult(_configuration);
        }

        public Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            SavedConfiguration = configuration;
            _configuration = configuration;
            return Task.CompletedTask;
        }

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
        {
            BackUpAndResetCallCount++;
            return Task.FromResult("backup.json");
        }
    }

    private sealed class MigratedLegacyGroupStore(
        LauncherConfiguration configuration) : IGroupStore
    {
        private LauncherConfiguration _configuration = configuration;

        public int SaveCallCount { get; private set; }

        public int LoadCallCount { get; private set; }

        public Task<LauncherConfiguration> LoadAsync(
            CancellationToken cancellationToken = default)
        {
            LoadCallCount++;
            return Task.FromResult(_configuration);
        }

        public Task<ConfigurationLoadState> LoadStateAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(
                new ConfigurationLoadState(
                    ConfigurationLoadKind.MigratedFromV1,
                    _configuration,
                    "settings-v1.json",
                    []));

        public Task SaveAsync(
            LauncherConfiguration saved,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            _configuration = saved;
            return Task.CompletedTask;
        }

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult("backup.json");
    }

    private sealed class LegacyCorruptGroupStore : IGroupStore
    {
        public string SettingsPath { get; } =
            @"C:\Users\Test\AppData\Local\TaskbarGroups\legacy-settings-v1.json";

        public IReadOnlyList<string> Reasons { get; } =
            ["document: The legacy settings file is damaged."];

        public int BackUpAndResetCallCount { get; private set; }

        public int LoadCallCount { get; private set; }

        public Task<LauncherConfiguration> LoadAsync(
            CancellationToken cancellationToken = default)
        {
            LoadCallCount++;
            return Task.FromException<LauncherConfiguration>(
                new CorruptConfigurationException(SettingsPath, Reasons));
        }

        public Task SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
        {
            BackUpAndResetCallCount++;
            return Task.FromResult("backup.json");
        }
    }

    private sealed class ExplicitGroupStore(
        LauncherConfiguration configuration) : IGroupStore
    {
        public int LoadCallCount { get; private set; }

        Task<LauncherConfiguration> IGroupStore.LoadAsync(
            CancellationToken cancellationToken)
        {
            LoadCallCount++;
            return Task.FromResult(configuration);
        }

        Task IGroupStore.SaveAsync(
            LauncherConfiguration configuration,
            CancellationToken cancellationToken)
            => Task.CompletedTask;

        Task<string> IGroupStore.BackUpAndResetAsync(
            CancellationToken cancellationToken)
            => Task.FromResult("backup.json");
    }
}
