using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

public sealed class StartupConfigurationLoaderTests
{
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
    [InlineData(ConfigurationLoadKind.Unreadable)]
    [InlineData(ConfigurationLoadKind.UnsupportedSchema)]
    public async Task LoadAsync_WhenStoreRequiresRecovery_RequiresExplicitDecision(
        ConfigurationLoadKind kind)
    {
        var store = new StubGroupStore
        {
            LoadStateResult = State(kind, reasons: ["document: invalid configuration."])
        };
        var loader = new StartupConfigurationLoader(store);

        var result = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.RequiresDecision, result.Status);
        Assert.Null(result.Configuration);
        Assert.NotNull(result.Recovery);
        Assert.Equal(store.LoadStateResult.SettingsPath, result.Recovery.SettingsPath);
        Assert.Equal(store.LoadStateResult.Reasons, result.Recovery.Reasons);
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
        Assert.Equal(0, store.BackUpAndResetCallCount);

        var recoveryResult = await result.Recovery!.BackUpAndResetAsync();

        Assert.Equal(StartupConfigurationRecoveryChoice.BackUpAndReset, recoveryResult.Choice);
        Assert.Equivalent(LauncherConfiguration.Empty, recoveryResult.Configuration);
        Assert.Equal(store.BackupPath, recoveryResult.BackupPath);
        Assert.Equal(1, store.BackUpAndResetCallCount);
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

    private sealed class StubGroupStore : IGroupStore
    {
        public ConfigurationLoadState LoadStateResult { get; init; } =
            Loaded(LauncherConfiguration.Empty);

        public string BackupPath { get; init; } = string.Empty;

        public int LoadStateCallCount { get; private set; }

        public int LoadCallCount { get; private set; }

        public int SaveCallCount { get; private set; }

        public int BackUpAndResetCallCount { get; private set; }

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
        {
            BackUpAndResetCallCount++;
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
}
