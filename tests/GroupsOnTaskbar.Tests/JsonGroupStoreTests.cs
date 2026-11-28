using System.Security.Cryptography;
using System.Text.Json;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Tests;

public sealed class JsonGroupStoreTests
{
    [Fact]
    public async Task LoadAsync_WhenSettingsFileDoesNotExist_ReturnsEmptyConfiguration()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var configuration = await store.LoadAsync();

        Assert.Equivalent(LauncherConfiguration.Empty, configuration);
    }

    [Fact]
    public async Task LoadStateAsync_WhenSettingsFileDoesNotExist_ReturnsMissing()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Missing, state.Kind);
        Assert.Null(state.Configuration);
        Assert.Equal(
            Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName),
            state.SettingsPath);
        Assert.Null(state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadStateAsync_WhenRootDoesNotExist_ReturnsMissingWithoutCreatingIt()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var rootPath = Path.Combine(temporaryDirectory.Path, "missing-root");
        var store = new JsonGroupStore(rootPath);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Missing, state.Kind);
        Assert.Null(state.Configuration);
        Assert.Equal(
            Path.Combine(rootPath, JsonGroupStore.SettingsFileName),
            state.SettingsPath);
        Assert.False(Directory.Exists(rootPath));
    }

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTripsNormalizedConfiguration()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var store = new JsonGroupStore(temporaryDirectory.Path);
        var configuration = CreateConfiguration();

        await store.SaveAsync(configuration);

        var loaded = await store.LoadAsync();

        Assert.Equivalent(ConfigurationValidator.Normalize(configuration), loaded);
    }

    [Fact]
    public async Task SaveAndGetAsync_ReturnsExactNormalizedConfigurationWritten()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var store = new JsonGroupStore(temporaryDirectory.Path);
        var configuration = CreateConfiguration() with
        {
            Groups =
            [
                Assert.Single(CreateConfiguration().Groups) with
                {
                    Name = " Utilities ",
                    Shortcuts =
                    [
                        Assert.Single(
                            Assert.Single(CreateConfiguration().Groups).Shortcuts) with
                        {
                            DisplayName = " Tool "
                        }
                    ]
                }
            ],
            FeatureContractVersions = []
        };

        var persisted = await store.SaveAndGetAsync(configuration);
        var loaded = await store.LoadAsync();
        var expectedVersions = ParityFeatureRegistry.Current.Values
            .OrderBy(version => version.FeatureId, StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(configuration.FeatureContractVersions);
        Assert.Equal(expectedVersions, persisted.FeatureContractVersions);
        Assert.Equal("Utilities", Assert.Single(persisted.Groups).Name);
        Assert.Equal(
            "Tool",
            Assert.Single(Assert.Single(persisted.Groups).Shortcuts).DisplayName);
        Assert.Equivalent(persisted, loaded);
    }

    [Fact]
    public void SaveAsync_ContractRemainsTask()
    {
        var storeMethod = typeof(IGroupStore).GetMethod(
            nameof(IGroupStore.SaveAsync));
        var implementationMethod = typeof(JsonGroupStore).GetMethod(
            nameof(JsonGroupStore.SaveAsync));

        Assert.NotNull(storeMethod);
        Assert.NotNull(implementationMethod);
        Assert.True(storeMethod.IsAbstract);
        Assert.Equal(typeof(Task), storeMethod.ReturnType);
        Assert.Equal(typeof(Task), implementationMethod.ReturnType);
    }

    [Fact]
    public async Task SaveAndGetIfUnchangedAsync_AcceptsMigratedV1Atomically()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var path = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var legacy = new LegacyLauncherConfiguration(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(
                    Guid.NewGuid(),
                    "Migrated",
                    0,
                    [
                        new LegacyAppShortcut(
                            Guid.NewGuid(),
                            "Tool",
                            @"C:\Apps\Tool.exe",
                            0)
                    ])
            ]);
        await File.WriteAllTextAsync(
            path,
            JsonSerializer.Serialize(
                legacy,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var store = new JsonGroupStore(temporaryDirectory.Path);
        var migrated = V1ConfigurationMigrator.Migrate(legacy);
        var migratedState = await store.LoadStateAsync();
        Assert.Equal(ConfigurationLoadKind.MigratedFromV1, migratedState.Kind);
        Assert.Equal(migrated, migratedState.Configuration);
        var next = migrated with
        {
            Groups =
            [
                .. migrated.Groups,
                new AppGroup(Guid.NewGuid(), "Added", migrated.Groups.Length, [])
            ]
        };

        var persisted = await store.SaveAndGetIfUnchangedAsync(
            migrated,
            next);

        Assert.Equal(
            ConfigurationValidator.Normalize(next),
            persisted);
        Assert.Equal(persisted, await store.LoadAsync());
        Assert.Equal(
            ConfigurationLoadKind.Loaded,
            (await store.LoadStateAsync()).Kind);
    }

    [Fact]
    public async Task SaveAndGetIfUnchangedAsync_HoldsWriterLeaseAcrossCheckAndCommit()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var initial = LauncherConfiguration.Empty;
        var next = CreateConfiguration();
        Task? competingSave = null;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            testHooks: new JsonGroupStoreTestHooks
            {
                BeforeMove = (_, destination) =>
                {
                    if (destination.EndsWith(
                        JsonGroupStore.SettingsFileName,
                        StringComparison.Ordinal))
                    {
                        var writer = new JsonGroupStore(temporaryDirectory.Path);
                        competingSave = Task.Run(
                            () => writer.SaveAsync(next));
                        Assert.False(competingSave.Wait(
                            TimeSpan.FromMilliseconds(100)));
                    }
                }
            });

        var persisted = await store.SaveAndGetIfUnchangedAsync(
            initial,
            next);

        Assert.Equal(
            ConfigurationValidator.Normalize(next),
            persisted);
        await competingSave!;
        Assert.Equal(persisted, await store.LoadAsync());
    }

    [Fact]
    public async Task LoadStateAsync_WithValidV2_ReturnsLoaded()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var store = new JsonGroupStore(temporaryDirectory.Path);
        var configuration = CreateConfiguration();
        await store.SaveAsync(configuration);

        var state = await store.LoadStateAsync();
        var sourceBytes = await File.ReadAllBytesAsync(
            Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName));

        Assert.Equal(ConfigurationLoadKind.Loaded, state.Kind);
        Assert.NotNull(state.Configuration);
        Assert.Equivalent(ConfigurationValidator.Normalize(configuration), state.Configuration);
        Assert.Empty(state.Reasons);
        AssertSourceFingerprint(sourceBytes, state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadStateAsync_WithV1_MigratesInMemoryWithoutChangingSourceBytes()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var legacy = LegacyConfigurationFixture.CreateTwoGroups();
        var originalBytes = JsonSerializer.SerializeToUtf8Bytes(
            legacy,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.MigratedFromV1, state.Kind);
        Assert.NotNull(state.Configuration);
        Assert.Equal(
            legacy.Groups.Select(group => group.Id),
            state.Configuration.Groups.Select(group => group.Id));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        AssertSourceFingerprint(originalBytes, state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadStateAsync_WithUnsupportedSchema_PreservesOriginalBytes()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"groups":["malformed"]}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.UnsupportedSchema, state.Kind);
        Assert.Null(state.Configuration);
        Assert.NotEmpty(state.Reasons);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        AssertSourceFingerprint(originalBytes, state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadStateAsync_WithInvalidV1Migration_ReturnsCorruptWithoutChangingBytes()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var legacy = new LegacyLauncherConfiguration(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(
                    Guid.NewGuid(),
                    null!,
                    0,
                    [
                        new LegacyAppShortcut(
                            Guid.NewGuid(),
                            "Broken",
                            @"C:\Apps\Broken.exe",
                            0)
                    ])
            ]);
        var originalBytes = JsonSerializer.SerializeToUtf8Bytes(
            legacy,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
        Assert.NotEmpty(state.Reasons);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        AssertSourceFingerprint(originalBytes, state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadStateAsync_WithMalformedJson_ReturnsCorruptWithoutChangingBytes()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
        Assert.Null(state.Configuration);
        Assert.NotEmpty(state.Reasons);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        AssertSourceFingerprint(originalBytes, state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadAsync_WithMalformedJson_ThrowsCorruptConfigurationException()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        await File.WriteAllTextAsync(settingsPath, "{ not-valid-json");
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var exception = await Assert.ThrowsAsync<CorruptConfigurationException>(
            () => store.LoadAsync());

        Assert.Equal(settingsPath, exception.SettingsPath);
        Assert.NotEmpty(exception.Reasons);
    }

    [Fact]
    public async Task LoadStateAsync_WhenSettingsPathIsDirectory_ReturnsUnreadable()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        Directory.CreateDirectory(settingsPath);
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Unreadable, state.Kind);
        Assert.Null(state.Configuration);
        Assert.NotEmpty(state.Reasons);
        Assert.Null(state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadStateAsync_WhenRootPathIsAFile_ReturnsUnreadable()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var rootFilePath = Path.Combine(temporaryDirectory.Path, "not-a-directory");
        await File.WriteAllTextAsync(rootFilePath, "root");
        var store = new JsonGroupStore(rootFilePath);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Unreadable, state.Kind);
        Assert.Null(state.Configuration);
        Assert.NotEmpty(state.Reasons);
        Assert.Null(state.SourceFingerprint);
    }

    [Fact]
    public async Task LoadStateAsync_WhenInterruptedResetHasMatchingDisplacedSettings_RestoresAndContinues()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var displacedPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.pre-reset-interrupted.json");
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-interrupted.json");
        var originalBytes = "{ not-valid-json"u8.ToArray();
        await File.WriteAllBytesAsync(displacedPath, originalBytes);
        await WriteResetJournalAsync(
            temporaryDirectory.Path,
            displacedPath,
            backupPath,
            ConfigurationSourceFingerprint.Create(originalBytes));
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.False(File.Exists(displacedPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task LoadStateAsync_WhenDisplacedRestoreJournalCleanupFails_LoadsRestoredSettings()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var displacedPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.pre-reset-interrupted.json");
        var publishedConfiguration =
            ConfigurationValidator.Normalize(CreateConfiguration());
        var publishedBytes = JsonSerializer.SerializeToUtf8Bytes(
            publishedConfiguration,
            LauncherConfigurationJsonContext.Default.LauncherConfiguration);
        await File.WriteAllBytesAsync(displacedPath, publishedBytes);
        await WriteResetJournalAsync(
            temporaryDirectory.Path,
            displacedPath,
            Path.Combine(
                temporaryDirectory.Path,
                "settings-v1.corrupt-interrupted.json"),
            ConfigurationSourceFingerprint.Create(publishedBytes));
        var cleanupAttempts = 0;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            new JsonGroupStoreTestHooks
            {
                BeforeDeleteResetJournal = _ =>
                {
                    cleanupAttempts++;
                    throw new IOException(
                        "Injected journal cleanup failure.");
                }
            });

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, state.Kind);
        Assert.NotNull(state.Configuration);
        Assert.Equivalent(publishedConfiguration, state.Configuration);
        Assert.Equal(publishedBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.False(File.Exists(displacedPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Equal(1, cleanupAttempts);
    }

    [Fact]
    public async Task BackUpAndResetAsync_AfterAbsentSettingsRecoveryCleanupFailure_ReconcilesAndResets()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var displacedPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.pre-reset-interrupted.json");
        var publishedConfiguration =
            ConfigurationValidator.Normalize(CreateConfiguration());
        var publishedBytes = JsonSerializer.SerializeToUtf8Bytes(
            publishedConfiguration,
            LauncherConfigurationJsonContext.Default.LauncherConfiguration);
        await File.WriteAllBytesAsync(displacedPath, publishedBytes);
        await WriteResetJournalAsync(
            temporaryDirectory.Path,
            displacedPath,
            Path.Combine(
                temporaryDirectory.Path,
                "settings-v1.corrupt-interrupted.json"),
            ConfigurationSourceFingerprint.Create(publishedBytes));
        var cleanupAttempts = 0;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            new JsonGroupStoreTestHooks
            {
                BeforeDeleteResetJournal = _ =>
                {
                    cleanupAttempts++;
                    throw new IOException(
                        "Injected journal cleanup failure.");
                }
            });

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, state.Kind);
        Assert.NotNull(state.Configuration);
        Assert.Equivalent(publishedConfiguration, state.Configuration);
        Assert.Equal(publishedBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.False(File.Exists(displacedPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Equal(1, cleanupAttempts);

        var retryStore = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 08, 18, 12, 52, 08, TimeSpan.Zero)));

        var backupPath = await retryStore.BackUpAndResetAsync();
        var resetState = await retryStore.LoadStateAsync();

        Assert.Equal(
            Path.Combine(
                temporaryDirectory.Path,
                "settings-v1.corrupt-20260818-125208.json"),
            backupPath);
        Assert.Equal(publishedBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Equal(ConfigurationLoadKind.Loaded, resetState.Kind);
        Assert.NotNull(resetState.Configuration);
        Assert.Equivalent(LauncherConfiguration.Empty, resetState.Configuration);
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task LoadStateAsync_WhenInterruptedResetDisplacedFingerprintMismatches_ReturnsUnreadable()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var displacedPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.pre-reset-interrupted.json");
        var expectedBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var displacedBytes = """{"schemaVersion":99,"revision":"tampered"}"""u8.ToArray();
        await File.WriteAllBytesAsync(displacedPath, displacedBytes);
        await WriteResetJournalAsync(
            temporaryDirectory.Path,
            displacedPath,
            Path.Combine(temporaryDirectory.Path, "settings-v1.corrupt-interrupted.json"),
            ConfigurationSourceFingerprint.Create(expectedBytes));
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Unreadable, state.Kind);
        Assert.Null(state.Configuration);
        Assert.Null(state.SourceFingerprint);
        Assert.Contains(
            "fingerprint",
            string.Join("; ", state.Reasons),
            StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(settingsPath));
        Assert.Equal(displacedBytes, await File.ReadAllBytesAsync(displacedPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task LoadStateAsync_WhenInterruptedResetDisplacedSettingsAreMissing_ReturnsUnreadable()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var displacedPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.pre-reset-interrupted.json");
        var expectedBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        await WriteResetJournalAsync(
            temporaryDirectory.Path,
            displacedPath,
            Path.Combine(temporaryDirectory.Path, "settings-v1.corrupt-interrupted.json"),
            ConfigurationSourceFingerprint.Create(expectedBytes));
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Unreadable, state.Kind);
        Assert.Contains(
            "missing",
            string.Join("; ", state.Reasons),
            StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(settingsPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task LoadStateAsync_WhenSettingsExistWithInterruptedResetJournal_PreservesSettingsAndClearsJournal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var displacedPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.pre-reset-interrupted.json");
        var publishedConfiguration = ConfigurationValidator.Normalize(CreateConfiguration());
        var publishedBytes = JsonSerializer.SerializeToUtf8Bytes(
            publishedConfiguration,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var displacedBytes = "{ not-valid-json"u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, publishedBytes);
        await File.WriteAllBytesAsync(displacedPath, displacedBytes);
        await WriteResetJournalAsync(
            temporaryDirectory.Path,
            displacedPath,
            Path.Combine(temporaryDirectory.Path, "settings-v1.corrupt-interrupted.json"),
            ConfigurationSourceFingerprint.Create(displacedBytes));
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, state.Kind);
        Assert.NotNull(state.Configuration);
        Assert.Equivalent(publishedConfiguration, state.Configuration);
        Assert.Equal(publishedBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(displacedBytes, await File.ReadAllBytesAsync(displacedPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task LoadStateAsync_WhenSettingsExistWithMalformedJournal_LoadsSettingsAndRetainsUnremovableJournal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var publishedConfiguration =
            ConfigurationValidator.Normalize(CreateConfiguration());
        var publishedBytes = JsonSerializer.SerializeToUtf8Bytes(
            publishedConfiguration,
            LauncherConfigurationJsonContext.Default.LauncherConfiguration);
        await File.WriteAllBytesAsync(settingsPath, publishedBytes);
        await File.WriteAllTextAsync(
            ResetJournalPath(temporaryDirectory.Path),
            "{ invalid-reset-journal");
        var cleanupAttempts = 0;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            new JsonGroupStoreTestHooks
            {
                BeforeDeleteResetJournal = _ =>
                {
                    cleanupAttempts++;
                    throw new UnauthorizedAccessException(
                        "Injected journal cleanup failure.");
                }
            });

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, state.Kind);
        Assert.NotNull(state.Configuration);
        Assert.Equivalent(publishedConfiguration, state.Configuration);
        Assert.Equal(publishedBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Equal(1, cleanupAttempts);
    }

    [Fact]
    public async Task LoadStateAsync_WhenInterruptedResetJournalIsMalformed_ReturnsUnreadable()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        await File.WriteAllTextAsync(
            ResetJournalPath(temporaryDirectory.Path),
            "{ invalid-reset-journal");
        var store = new JsonGroupStore(temporaryDirectory.Path);

        var state = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Unreadable, state.Kind);
        Assert.Contains(
            "parsed",
            string.Join("; ", state.Reasons),
            StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(settingsPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task BackUpAndResetAsync_CopiesExactBytesThenWritesEmptyV2()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":2,"groups":["corrupt"]}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)));

        var backupPath = await store.BackUpAndResetAsync();
        var backupBytes = await File.ReadAllBytesAsync(backupPath);
        var resetState = await store.LoadStateAsync();

        Assert.Equal(
            Path.Combine(
                temporaryDirectory.Path,
                "settings-v1.corrupt-20260818-115208.json"),
            backupPath);
        Assert.Equal(originalBytes, backupBytes);
        Assert.Equal(originalBytes.LongLength, backupBytes.LongLength);
        Assert.Equal(Sha256(originalBytes), Sha256(backupBytes));
        Assert.NotEqual(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(ConfigurationLoadKind.Loaded, resetState.Kind);
        Assert.NotNull(resetState.Configuration);
        Assert.Equal(LauncherConfiguration.CurrentSchemaVersion, resetState.Configuration.SchemaVersion);
        Assert.Empty(resetState.Configuration.Groups);
        var displacedPaths = Directory.GetFiles(
            temporaryDirectory.Path,
            "settings-v1.pre-reset-*.json");
        Assert.Single(displacedPaths);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(displacedPaths[0]));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenCommittedJournalCleanupFails_ReturnsSuccessAndRetainsJournal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var cleanupAttempts = 0;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeDeleteResetJournal = journalPath =>
                {
                    cleanupAttempts++;
                    Assert.Equal(
                        ResetJournalPath(temporaryDirectory.Path),
                        journalPath);
                    throw new UnauthorizedAccessException(
                        "Injected journal cleanup failure.");
                }
            });

        var backupPath = await store.BackUpAndResetAsync();
        var publishedConfiguration = JsonSerializer.Deserialize(
            await File.ReadAllBytesAsync(settingsPath),
            LauncherConfigurationJsonContext.Default.LauncherConfiguration);

        Assert.Equal(
            Path.Combine(
                temporaryDirectory.Path,
                "settings-v1.corrupt-20260818-115208.json"),
            backupPath);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.NotNull(publishedConfiguration);
        Assert.Equivalent(LauncherConfiguration.Empty, publishedConfiguration);
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Equal(1, cleanupAttempts);
    }

    [Fact]
    public async Task LoadStateAsync_WhenCommittedJournalCleanupStillFails_LoadsSettingsThenLaterCleansJournal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var originalBytes = "{ not-valid-json"u8.ToArray();
        await File.WriteAllBytesAsync(
            Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName),
            originalBytes);
        var cleanupAttempts = 0;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeDeleteResetJournal = _ =>
            {
                cleanupAttempts++;
                throw new UnauthorizedAccessException(
                    "Injected journal cleanup failure.");
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            testHooks: hooks);
        await store.BackUpAndResetAsync();

        var staleJournalState = await store.LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, staleJournalState.Kind);
        Assert.NotNull(staleJournalState.Configuration);
        Assert.Equivalent(
            LauncherConfiguration.Empty,
            staleJournalState.Configuration);
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Equal(2, cleanupAttempts);

        var cleanedState = await new JsonGroupStore(
            temporaryDirectory.Path).LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Loaded, cleanedState.Kind);
        Assert.NotNull(cleanedState.Configuration);
        Assert.Equivalent(
            LauncherConfiguration.Empty,
            cleanedState.Configuration);
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task BackUpAndResetAsync_AfterCommittedCleanupFailure_ReconcilesJournalAndResetsAgain()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var originalBytes = "{ not-valid-json"u8.ToArray();
        await File.WriteAllBytesAsync(
            Path.Combine(
                temporaryDirectory.Path,
                JsonGroupStore.SettingsFileName),
            originalBytes);
        var cleanupAttempts = 0;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeDeleteResetJournal = _ =>
            {
                cleanupAttempts++;
                throw new UnauthorizedAccessException(
                    "Injected journal cleanup failure.");
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            testHooks: hooks);
        var firstBackupPath = await store.BackUpAndResetAsync();

        var staleJournalState = await store.LoadStateAsync();
        var firstResetBytes = await File.ReadAllBytesAsync(
            Path.Combine(
                temporaryDirectory.Path,
                JsonGroupStore.SettingsFileName));

        Assert.Equal(ConfigurationLoadKind.Loaded, staleJournalState.Kind);
        Assert.NotNull(staleJournalState.Configuration);
        Assert.Equivalent(
            LauncherConfiguration.Empty,
            staleJournalState.Configuration);
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Equal(2, cleanupAttempts);
        Assert.Equal(
            originalBytes,
            await File.ReadAllBytesAsync(firstBackupPath));
        Assert.Single(
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.corrupt-*.json"));

        var retryStore = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 08, 18, 12, 52, 08, TimeSpan.Zero)));
        var secondBackupPath = await retryStore.BackUpAndResetAsync(
            staleJournalState.SourceFingerprint!);
        var resetState = await retryStore.LoadStateAsync();

        Assert.Equal(
            Path.Combine(
                temporaryDirectory.Path,
                "settings-v1.corrupt-20260818-125208.json"),
            secondBackupPath);
        Assert.Equal(firstResetBytes, await File.ReadAllBytesAsync(secondBackupPath));
        Assert.Equal(
            2,
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.corrupt-*.json").Length);
        Assert.Equal(ConfigurationLoadKind.Loaded, resetState.Kind);
        Assert.NotNull(resetState.Configuration);
        Assert.Equivalent(
            LauncherConfiguration.Empty,
            resetState.Configuration);
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenStaleJournalCleanupStillFails_StopsBeforeBackup()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(
            temporaryDirectory.Path,
            JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var initialStore = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeDeleteResetJournal = _ =>
                    throw new IOException("Injected initial journal cleanup failure.")
            });
        await initialStore.BackUpAndResetAsync();
        var loadedState = await initialStore.LoadStateAsync();
        Assert.Equal(ConfigurationLoadKind.Loaded, loadedState.Kind);
        Assert.NotNull(loadedState.Configuration);
        Assert.Equivalent(LauncherConfiguration.Empty, loadedState.Configuration);
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        var settingsBeforeRetry = await File.ReadAllBytesAsync(settingsPath);
        var backupPathsBeforeRetry = Directory.GetFiles(
            temporaryDirectory.Path,
            "settings-v1.corrupt-*.json");
        var sourceReadAttempts = 0;
        var cleanupAttempts = 0;
        var retryStore = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 08, 18, 12, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeDeleteResetJournal = _ =>
                {
                    cleanupAttempts++;
                    throw new UnauthorizedAccessException(
                        "Injected reset-entry journal cleanup failure.");
                },
                BeforeReadSourceForReset = _ => sourceReadAttempts++
            });

        var exception = await Assert.ThrowsAsync<IOException>(
            () => retryStore.BackUpAndResetAsync(
                loadedState.SourceFingerprint!));

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.Equal(1, cleanupAttempts);
        Assert.Equal(0, sourceReadAttempts);
        Assert.Equal(
            backupPathsBeforeRetry,
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.corrupt-*.json"));
        Assert.Equal(settingsBeforeRetry, await File.ReadAllBytesAsync(settingsPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenBackupCannotStart_LeavesSourceUnchanged()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = " { \"schemaVersion\": 99 } \n"u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var hookCallCount = 0;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeReadSourceForReset = _ =>
            {
                hookCallCount++;
                throw new UnauthorizedAccessException("Injected initial read failure.");
            },
            BeforeOpenBackupForVerification = _ =>
            {
                hookCallCount++;
                throw new UnauthorizedAccessException("Injected backup open failure.");
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            testHooks: hooks);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.BackUpAndResetAsync(cancellationSource.Token));

        Assert.Equal(0, hookCallCount);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenInitialSourceReadIsUnauthorized_ThrowsIOException()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        string? readPath = null;
        var accessFailure = new UnauthorizedAccessException("Injected initial read failure.");
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            testHooks: new JsonGroupStoreTestHooks
            {
                BeforeReadSourceForReset = path =>
                {
                    readPath = path;
                    throw accessFailure;
                }
            });

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.Same(accessFailure, exception.InnerException);
        Assert.Equal(settingsPath, readPath);
        Assert.DoesNotContain(settingsPath, exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            "saved settings",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Empty(
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.corrupt-*.json"));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenBackupDestinationExists_LeavesSourceUnchanged()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ \"schemaVersion\": 99 }"u8.ToArray();
        var existingBackupBytes = "keep-existing-backup"u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(backupPath, existingBackupBytes);
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)));

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(existingBackupBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenBackupCannotBeOpenedForVerification_ThrowsIOException()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        string? openedBackupPath = null;
        var accessFailure = new UnauthorizedAccessException("Injected backup open failure.");
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeOpenBackupForVerification = path =>
                {
                    openedBackupPath = path;
                    throw accessFailure;
                }
            });

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.Same(accessFailure, exception.InnerException);
        Assert.Equal(backupPath, openedBackupPath);
        Assert.DoesNotContain(backupPath, exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            "backup",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenVerificationStartsCanceled_PropagatesCancellation()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        using var cancellationSource = new CancellationTokenSource();
        var hookCallCount = 0;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeBackupVerification = _ => cancellationSource.Cancel(),
                BeforeOpenBackupForVerification = _ =>
                {
                    hookCallCount++;
                    throw new UnauthorizedAccessException("Injected backup open failure.");
                }
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.BackUpAndResetAsync(cancellationSource.Token));

        Assert.Equal(0, hookCallCount);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackUpAndResetAsync_WhenSourceChangesAfterBackup_AbortsReset(
        bool changesLength)
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var newerBytes = changesLength
            ? """{"schemaVersion":99,"revision":"newer"}"""u8.ToArray()
            : """{"schemaVersion":99,"revision":"new"}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        string? publishedBackupPath = null;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeBackupVerification = backupPath =>
            {
                publishedBackupPath = backupPath;
                File.WriteAllBytes(settingsPath, newerBytes);
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<ConfigurationSourceChangedException>(
            () => store.BackUpAndResetAsync());

        Assert.Equal(settingsPath, exception.SettingsPath);
        Assert.Contains("changed", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(publishedBackupPath);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(publishedBackupPath));
        Assert.Equal(newerBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenSourceDisappearsDuringVerification_ThrowsIOException()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        string? publishedBackupPath = null;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeBackupVerification = backupPath =>
            {
                publishedBackupPath = backupPath;
                File.Delete(settingsPath);
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());
        var state = await store.LoadStateAsync();

        Assert.False(exception is ConfigurationSourceChangedException);
        Assert.IsType<FileNotFoundException>(exception.InnerException);
        Assert.DoesNotContain(settingsPath, exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            "saved settings",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(publishedBackupPath);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(publishedBackupPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
        Assert.Equal(ConfigurationLoadKind.UnsupportedSchema, state.Kind);
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenSourceCannotBeReadDuringVerification_ThrowsIOException()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        string? publishedBackupPath = null;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeBackupVerification = backupPath =>
            {
                publishedBackupPath = backupPath;
                File.Delete(settingsPath);
                Directory.CreateDirectory(settingsPath);
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());

        Assert.False(exception is ConfigurationSourceChangedException);
        Assert.True(
            exception.InnerException is IOException
                or UnauthorizedAccessException);
        Assert.DoesNotContain(settingsPath, exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            "saved settings",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(publishedBackupPath);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(publishedBackupPath));
        Assert.True(Directory.Exists(settingsPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenVerificationIsCanceled_PropagatesCancellation()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        using var cancellationSource = new CancellationTokenSource();
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeMove = (_, destinationPath) =>
            {
                if (string.Equals(
                        Path.GetFullPath(destinationPath),
                        settingsPath,
                        StringComparison.Ordinal))
                {
                    cancellationSource.Cancel();
                }
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.BackUpAndResetAsync(cancellationSource.Token));

        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenSourceDisappearsBeforeDisplacement_RestoresFromBackup()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var settingsDeleted = false;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeMove = (_, destinationPath) =>
            {
                if (!settingsDeleted
                    && string.Equals(
                        Path.GetFullPath(destinationPath),
                        settingsPath,
                        StringComparison.Ordinal))
                {
                    settingsDeleted = true;
                    File.Delete(settingsPath);
                }
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());
        var state = await store.LoadStateAsync();

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.True(settingsDeleted);
        Assert.Contains(
            "displaced",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.pre-reset-*.json"));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
        Assert.Null(state.Configuration);
        Assert.NotEmpty(state.Reasons);
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenDisplacementMoveThrowsWithSourcePresent_PreservesSourceAndClearsJournal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var moveFailure = new IOException("Injected source displacement failure.");
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeMove = (_, destinationPath) =>
            {
                if (string.Equals(
                        Path.GetFullPath(destinationPath),
                        settingsPath,
                        StringComparison.Ordinal))
                {
                    throw moveFailure;
                }
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.Same(moveFailure, exception);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenCanceledAfterSourceDisappears_RestoresThenPropagatesCancellation()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        using var cancellationSource = new CancellationTokenSource();
        var settingsDeleted = false;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeMove = (_, destinationPath) =>
                {
                    if (!settingsDeleted
                        && string.Equals(
                            Path.GetFullPath(destinationPath),
                            settingsPath,
                            StringComparison.Ordinal))
                    {
                        settingsDeleted = true;
                        File.Delete(settingsPath);
                        cancellationSource.Cancel();
                    }
                }
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.BackUpAndResetAsync(cancellationSource.Token));
        var state = await store.LoadStateAsync();

        Assert.True(settingsDeleted);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenRestoreAfterFailedDisplacementFails_PreservesRestartRecovery()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var settingsMoveCount = 0;
        var restoreFailure = new IOException("Injected restoration move failure.");
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeMove = (_, destinationPath) =>
                {
                    if (!string.Equals(
                            Path.GetFullPath(destinationPath),
                            settingsPath,
                            StringComparison.Ordinal))
                    {
                        return;
                    }

                    settingsMoveCount++;
                    if (settingsMoveCount == 1)
                    {
                        File.Delete(settingsPath);
                        return;
                    }

                    throw restoreFailure;
                }
            });

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.Contains(
            "restart recovery",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.True(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));

        var state = await new JsonGroupStore(temporaryDirectory.Path).LoadStateAsync();

        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenBackupWriteIsAttemptedBeforeRestore_IsDeniedAndRestoresOriginal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var tamperedBackupBytes = "{ tampered-backup"u8.ToArray();
        var settingsDeleted = false;
        IOException? writeFailure = null;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeMove = (_, destinationPath) =>
                {
                    if (settingsDeleted
                        || !string.Equals(
                            Path.GetFullPath(destinationPath),
                            settingsPath,
                            StringComparison.Ordinal))
                    {
                        return;
                    }

                    settingsDeleted = true;
                    File.Delete(settingsPath);
                    try
                    {
                        File.WriteAllBytes(backupPath, tamperedBackupBytes);
                    }
                    catch (IOException exception)
                    {
                        writeFailure = exception;
                        throw;
                    }
                }
            });

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());
        var state = await store.LoadStateAsync();

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.NotNull(writeFailure);
        Assert.Same(writeFailure, exception);
        Assert.True(settingsDeleted);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenExternalSettingsAppearDuringRestore_PreservesExternalSource()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json"u8.ToArray();
        var externalBytes = """{"schemaVersion":99,"revision":"external"}"""u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var settingsMoveCount = 0;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeMove = (_, destinationPath) =>
                {
                    if (!string.Equals(
                            Path.GetFullPath(destinationPath),
                            settingsPath,
                            StringComparison.Ordinal))
                    {
                        return;
                    }

                    settingsMoveCount++;
                    if (settingsMoveCount == 1)
                    {
                        File.Delete(settingsPath);
                        return;
                    }

                    File.WriteAllBytes(settingsPath, externalBytes);
                }
            });

        var exception = await Assert.ThrowsAsync<ConfigurationSourceChangedException>(
            () => store.BackUpAndResetAsync());
        var state = await store.LoadStateAsync();

        Assert.Equal(settingsPath, exception.SettingsPath);
        Assert.Equal(externalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.False(File.Exists(ResetJournalPath(temporaryDirectory.Path)));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
        Assert.Equal(ConfigurationLoadKind.UnsupportedSchema, state.Kind);
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenFinalBackupWriteIsAttempted_IsDeniedAndRestoresOriginal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var finalVerificationCalled = false;
        var originalWasDisplacedAtFinalVerification = false;
        IOException? writeFailure = null;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeFinalBackupVerification = path =>
            {
                finalVerificationCalled = true;
                originalWasDisplacedAtFinalVerification = !File.Exists(settingsPath);
                Assert.Equal(backupPath, path);
                try
                {
                    using var stream = new FileStream(
                        path,
                        FileMode.Append,
                        FileAccess.Write,
                        FileShare.None);
                    stream.WriteByte(0);
                }
                catch (IOException exception)
                {
                    writeFailure = exception;
                    throw;
                }
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.True(finalVerificationCalled);
        Assert.True(originalWasDisplacedAtFinalVerification);
        Assert.NotNull(writeFailure);
        Assert.Same(writeFailure, exception);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Empty(
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.pre-reset-*.json"));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhileBackupLeaseIsActive_DeniesIndependentWriteAccess()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var writeWasAttempted = false;
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeFinalBackupVerification = path =>
                {
                    writeWasAttempted = true;
                    Assert.Throws<IOException>(() =>
                    {
                        using var stream = new FileStream(
                            path,
                            FileMode.Open,
                            FileAccess.Write,
                            FileShare.Delete);
                        stream.WriteByte(0);
                    });
                }
            });

        await store.BackUpAndResetAsync();

        Assert.True(writeWasAttempted);
        var backupPath = Assert.Single(
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.corrupt-*.json"));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Equivalent(LauncherConfiguration.Empty, await store.LoadAsync());
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenExternalWriterPublishesBeforeReset_PreservesExternalAndDisplacedFiles()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var externalBytes = """{"schemaVersion":99,"revision":"external"}"""u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var beforeResetPublishCalled = false;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeResetPublish = path =>
            {
                beforeResetPublishCalled = true;
                Assert.Equal(settingsPath, path);
                File.WriteAllBytes(path, externalBytes);
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<ConfigurationSourceChangedException>(
            () => store.BackUpAndResetAsync());

        Assert.True(beforeResetPublishCalled);
        Assert.Equal(settingsPath, exception.SettingsPath);
        Assert.Equal(externalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        var displacedPath = Assert.Single(
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.pre-reset-*.json"));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(displacedPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_WhenSourceChangesAtResetMoveAfterBackupVerification_AbortsAndCleansTemporaryFile()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        var newerBytes = """{"schemaVersion":99,"revision":"new"}"""u8.ToArray();
        var backupPath = Path.Combine(
            temporaryDirectory.Path,
            "settings-v1.corrupt-20260818-115208.json");
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var settingsMoveEntered = false;
        var temporaryBytesWereWritten = false;
        var backupExistedAtResetMove = false;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeMove = (candidatePath, destinationPath) =>
            {
                if (!string.Equals(
                        Path.GetFullPath(destinationPath),
                        settingsPath,
                        StringComparison.Ordinal))
                {
                    return;
                }

                settingsMoveEntered = true;
                temporaryBytesWereWritten =
                    File.Exists(candidatePath) && File.ReadAllBytes(candidatePath).LongLength > 0;
                backupExistedAtResetMove = File.Exists(backupPath);
                File.WriteAllBytes(settingsPath, newerBytes);
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<ConfigurationSourceChangedException>(
            () => store.BackUpAndResetAsync(
                ConfigurationSourceFingerprint.Create(originalBytes)));

        Assert.True(settingsMoveEntered);
        Assert.True(temporaryBytesWereWritten);
        Assert.True(backupExistedAtResetMove);
        Assert.Equal(settingsPath, exception.SettingsPath);
        Assert.Contains("changed", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Equal(newerBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Theory]
    [InlineData(ConfigurationLoadKind.Corrupt)]
    [InlineData(ConfigurationLoadKind.UnsupportedSchema)]
    public async Task StartupRecovery_WhenSourceIsReplacedBeforeReset_AbortsWithoutChangingIt(
        ConfigurationLoadKind kind)
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = kind == ConfigurationLoadKind.Corrupt
            ? "{ not-valid-json"u8.ToArray()
            : """{"schemaVersion":99,"groups":["old"]}"""u8.ToArray();
        var replacementConfiguration =
            ConfigurationValidator.Normalize(CreateConfiguration());
        var replacementBytes = JsonSerializer.SerializeToUtf8Bytes(
            replacementConfiguration,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)));
        var loader = new StartupConfigurationLoader(store);
        var loadResult = await loader.LoadAsync();

        Assert.Equal(StartupConfigurationLoadStatus.RequiresDecision, loadResult.Status);
        Assert.NotNull(loadResult.Recovery);
        AssertSourceFingerprint(originalBytes, loadResult.Recovery.SourceFingerprint);
        await File.WriteAllBytesAsync(settingsPath, replacementBytes);

        var exception = await Assert.ThrowsAsync<ConfigurationSourceChangedException>(
            () => loadResult.Recovery!.BackUpAndResetAsync());

        Assert.Equal(settingsPath, exception.SettingsPath);
        Assert.Equal(replacementBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Empty(
            Directory.GetFiles(
                temporaryDirectory.Path,
                "settings-v1.corrupt-*.json"));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
        Assert.Equivalent(
            ConfigurationValidator.Normalize(replacementConfiguration),
            await store.LoadAsync());
    }

    [Fact]
    public async Task BackupAndReset_WhenPublishedBackupFailsVerification_DoesNotResetOriginal()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = "{ not-valid-json\n"u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        string? publishedBackupPath = null;
        var publishedBackupMatchedOriginal = false;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeBackupVerification = backupPath =>
            {
                publishedBackupPath = backupPath;
                publishedBackupMatchedOriginal =
                    File.ReadAllBytes(backupPath).SequenceEqual(originalBytes);
                using var stream = new FileStream(
                    backupPath,
                    FileMode.Append,
                    FileAccess.Write,
                    FileShare.None);
                stream.WriteByte(0);
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            hooks);

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.BackUpAndResetAsync());
        var state = await store.LoadStateAsync();

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.True(publishedBackupMatchedOriginal);
        Assert.NotNull(publishedBackupPath);
        Assert.True(File.Exists(publishedBackupPath));
        Assert.Contains("backup length", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(ConfigurationLoadKind.Corrupt, state.Kind);
        Assert.Null(state.Configuration);
    }

    [Fact]
    public async Task SaveAsync_OnAtomicWriteFailure_RetainsPreviousBytesAndRemovesTemporaryFile()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var store = new JsonGroupStore(temporaryDirectory.Path);
        await store.SaveAsync(CreateConfiguration());
        var previousBytes = await File.ReadAllBytesAsync(settingsPath);
        var replacement = CreateConfiguration() with { ShowAttentionBadge = false };
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.SaveAsync(replacement, cancellationSource.Token));

        Assert.Equal(previousBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task SaveAsync_WhenMoveFails_RetainsPreviousSettingsAndCleansTemporaryFile()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var previousConfiguration = CreateConfiguration();
        var initialStore = new JsonGroupStore(temporaryDirectory.Path);
        await initialStore.SaveAsync(previousConfiguration);
        var previousBytes = await File.ReadAllBytesAsync(settingsPath);
        string? temporaryPath = null;
        var temporaryFileExisted = false;
        byte[]? temporaryBytes = null;
        var hooks = new JsonGroupStoreTestHooks
        {
            BeforeMove = (candidatePath, destinationPath) =>
            {
                if (!string.Equals(destinationPath, settingsPath, StringComparison.Ordinal))
                {
                    return;
                }

                temporaryPath = candidatePath;
                temporaryFileExisted = File.Exists(candidatePath);
                try
                {
                    temporaryBytes = File.ReadAllBytes(candidatePath);
                }
                catch (IOException)
                {
                }

                throw new IOException("Injected failure while publishing settings.");
            }
        };
        var store = new JsonGroupStore(
            temporaryDirectory.Path,
            timeProvider: null,
            testHooks: hooks);
        var replacement = previousConfiguration with { ShowAttentionBadge = false };

        var exception = await Assert.ThrowsAsync<IOException>(
            () => store.SaveAsync(replacement));
        var loaded = await store.LoadAsync();

        Assert.IsNotType<ConfigurationSourceChangedException>(exception);
        Assert.NotNull(temporaryPath);
        Assert.True(temporaryFileExisted);
        Assert.NotNull(temporaryBytes);
        Assert.NotEmpty(temporaryBytes);
        Assert.Equal(previousBytes, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equivalent(ConfigurationValidator.Normalize(previousConfiguration), loaded);
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, ".*.tmp"));
    }

    [Fact]
    public async Task BackUpAndResetAsync_SerializesSaveFromDifferentInstance()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var settingsPath = Path.Combine(temporaryDirectory.Path, JsonGroupStore.SettingsFileName);
        var originalBytes = """{"schemaVersion":99,"revision":"old"}"""u8.ToArray();
        await File.WriteAllBytesAsync(settingsPath, originalBytes);
        using var firstMoveEntered = new ManualResetEventSlim();
        using var releaseFirstMove = new ManualResetEventSlim();
        using var secondMoveEntered = new ManualResetEventSlim();
        using var secondSaveStarted = new ManualResetEventSlim();
        var secondConfiguration = CreateConfiguration();
        var firstStore = new JsonGroupStore(
            temporaryDirectory.Path,
            new FixedTimeProvider(new DateTimeOffset(2026, 08, 18, 11, 52, 08, TimeSpan.Zero)),
            new JsonGroupStoreTestHooks
            {
                BeforeMove = (_, destinationPath) =>
                {
                    if (!string.Equals(
                            Path.GetFullPath(destinationPath),
                            settingsPath,
                            StringComparison.Ordinal))
                    {
                        return;
                    }

                    firstMoveEntered.Set();
                    if (!releaseFirstMove.Wait(TimeSpan.FromSeconds(10)))
                    {
                        throw new IOException("Timed out waiting to release the first settings move.");
                    }
                }
            });
        var secondStore = new JsonGroupStore(
            Path.Combine(temporaryDirectory.Path, "."),
            timeProvider: null,
            testHooks: new JsonGroupStoreTestHooks
            {
                BeforeMove = (_, destinationPath) =>
                {
                    if (string.Equals(
                        Path.GetFullPath(destinationPath),
                        settingsPath,
                        StringComparison.Ordinal))
                    {
                        secondMoveEntered.Set();
                    }
                }
            });

        var firstReset = Task.Run(() => firstStore.BackUpAndResetAsync());
        var firstReachedMove = firstMoveEntered.Wait(TimeSpan.FromSeconds(10));
        var secondSave = Task.Run(async () =>
        {
            secondSaveStarted.Set();
            await secondStore.SaveAsync(secondConfiguration);
        });
        var secondReachedStart = secondSaveStarted.Wait(TimeSpan.FromSeconds(10));
        var secondReachedMoveBeforeRelease =
            secondMoveEntered.Wait(TimeSpan.FromSeconds(1));
        var secondCompletedBeforeRelease = secondSave.IsCompleted;
        releaseFirstMove.Set();
        await Task.WhenAll(firstReset, secondSave);
        var backupPath = await firstReset;

        Assert.True(firstReachedMove, "The first writer never reached its blocked move.");
        Assert.True(secondReachedStart, "The second writer never started.");
        Assert.False(
            secondReachedMoveBeforeRelease,
            "The second writer published while the first writer held the settings path.");
        Assert.False(
            secondCompletedBeforeRelease,
            "The second writer completed while the first writer held the settings path.");
        Assert.True(secondMoveEntered.IsSet, "The second writer did not publish after release.");
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(backupPath));
        Assert.Equivalent(
            ConfigurationValidator.Normalize(secondConfiguration),
            await secondStore.LoadAsync());
        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    [Fact]
    public async Task SaveAsync_WhenConfigurationIsInvalid_ThrowsArgumentException()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var store = new JsonGroupStore(temporaryDirectory.Path);
        var invalidConfiguration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.NewGuid(),
                    "Utilities",
                    0,
                    [
                        TestConfiguration.WindowsShortcut(
                            Guid.NewGuid(),
                            "Broken",
                            "relative.exe")
                    ])
            ]);

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => store.SaveAsync(invalidConfiguration));

        Assert.Equal("configuration", exception.ParamName);
    }

    [Fact]
    public async Task SaveAsync_WhenSuccessful_DoesNotLeaveTemporaryFilesBehind()
    {
        using var temporaryDirectory = new TemporaryDirectory();
        var store = new JsonGroupStore(temporaryDirectory.Path);

        await store.SaveAsync(CreateConfiguration());

        Assert.Empty(Directory.GetFiles(temporaryDirectory.Path, "*.tmp"));
    }

    private static LauncherConfiguration CreateConfiguration()
    {
        return new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.Parse("5B984737-D92A-47C6-BBFE-D958E0A8C5D7"),
                    "Utilities",
                    0,
                    [
                        new AppShortcut(
                            Guid.Parse("9E3ADFD1-D692-4D8A-867A-CF55F8AD6BB9"),
                            "Tool",
                            @"C:\Apps\Tool.exe",
                            0)
                    ])
            ]);
    }

    private static string Sha256(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes));

    private static string ResetJournalPath(string rootPath)
        => Path.Combine(rootPath, JsonGroupStore.SettingsFileName)
            + ".reset-pending.json";

    private static async Task WriteResetJournalAsync(
        string rootPath,
        string displacedPath,
        string backupPath,
        ConfigurationSourceFingerprint sourceFingerprint)
    {
        var journalBytes = JsonSerializer.SerializeToUtf8Bytes(
            new ConfigurationResetJournal(
                displacedPath,
                backupPath,
                sourceFingerprint),
            LauncherConfigurationJsonContext.Default.ConfigurationResetJournal);
        await File.WriteAllBytesAsync(
            ResetJournalPath(rootPath),
            journalBytes);
    }

    private static void AssertSourceFingerprint(
        byte[] expectedBytes,
        ConfigurationSourceFingerprint? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expectedBytes.LongLength, actual.Length);
        Assert.Equal(Sha256(expectedBytes), actual.Sha256Hex);
        Assert.True(actual.Matches(expectedBytes));
    }
}

internal sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(
            AppContext.BaseDirectory,
            "TestWorkspace",
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}

internal sealed class FixedTimeProvider(DateTimeOffset value) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => value;
}
