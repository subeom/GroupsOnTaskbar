using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Core.Configuration;

public sealed class JsonGroupStore : IGroupStore
{
    private const int LinuxTryAgain = 11;
    private const int WindowsSharingViolation = 32;
    private const int WindowsLockViolation = 33;
    private const int MacOsWouldBlock = 35;

    private static readonly JsonTypeInfo<LauncherConfiguration> LauncherConfigurationTypeInfo =
        LauncherConfigurationJsonContext.Default.LauncherConfiguration;
    private static readonly JsonTypeInfo<LegacyLauncherConfiguration> LegacyConfigurationTypeInfo =
        LauncherConfigurationJsonContext.Default.LegacyLauncherConfiguration;
    private static readonly TimeSpan WriterLeaseRetryDelay = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan WriterLeaseTimeout = TimeSpan.FromSeconds(10);

    private readonly string _rootPath;
    private readonly string _settingsPath;
    private readonly string _writerLeasePath;
    private readonly TimeProvider _timeProvider;
    private readonly JsonGroupStoreTestHooks? _testHooks;

    public const string SettingsFileName = "settings-v1.json";

    public JsonGroupStore(string rootPath, TimeProvider? timeProvider = null)
        : this(rootPath, timeProvider, testHooks: null)
    {
    }

    internal JsonGroupStore(
        string rootPath,
        TimeProvider? timeProvider,
        JsonGroupStoreTestHooks? testHooks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);

        _settingsPath = Path.GetFullPath(Path.Combine(rootPath, SettingsFileName));
        _rootPath = Path.GetDirectoryName(_settingsPath)!;
        // This sibling file is the supported cross-process writer protocol for every JsonGroupStore.
        _writerLeasePath = _settingsPath + ".lock";
        _timeProvider = timeProvider ?? TimeProvider.System;
        _testHooks = testHooks;
    }

    public async Task<LauncherConfiguration> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        var state = await LoadStateAsync(cancellationToken).ConfigureAwait(false);

        return state.Kind switch
        {
            ConfigurationLoadKind.Loaded or ConfigurationLoadKind.MigratedFromV1
                when state.Configuration is not null => state.Configuration,
            ConfigurationLoadKind.Missing => LauncherConfiguration.Empty,
            ConfigurationLoadKind.Unreadable => throw new IOException(
                $"The launcher configuration could not be read: {string.Join("; ", state.Reasons)}"),
            _ => throw new CorruptConfigurationException(
                state.SettingsPath,
                state.Reasons)
        };
    }

    public async Task<ConfigurationLoadState> LoadStateAsync(
        CancellationToken cancellationToken = default)
    {
        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(
                _settingsPath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException exception)
        {
            return MissingOrUnreadableRoot(exception);
        }
        catch (DirectoryNotFoundException exception)
        {
            return MissingOrUnreadableRoot(exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            return State(
                ConfigurationLoadKind.Unreadable,
                reasons: [exception.Message]);
        }
        catch (IOException exception)
        {
            return State(
                ConfigurationLoadKind.Unreadable,
                reasons: [exception.Message]);
        }

        var sourceFingerprint = ConfigurationSourceFingerprint.Create(bytes);

        try
        {
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return State(
                    ConfigurationLoadKind.Corrupt,
                    reasons: ["document: The configuration root must be a JSON object."],
                    sourceFingerprint: sourceFingerprint);
            }

            if (!document.RootElement.TryGetProperty("schemaVersion", out var schemaElement)
                || schemaElement.ValueKind != JsonValueKind.Number
                || !schemaElement.TryGetInt32(out var schemaVersion))
            {
                return State(
                    ConfigurationLoadKind.Corrupt,
                    reasons: ["schemaVersion: A valid integer schema version is required."],
                    sourceFingerprint: sourceFingerprint);
            }

            if (schemaVersion == LegacyLauncherConfiguration.SchemaVersionOne)
            {
                var legacy = JsonSerializer.Deserialize(bytes, LegacyConfigurationTypeInfo);
                if (legacy is null)
                {
                    return State(
                        ConfigurationLoadKind.Corrupt,
                        reasons: ["document: The v1 configuration document is null."],
                        sourceFingerprint: sourceFingerprint);
                }

                try
                {
                    var migrated = V1ConfigurationMigrator.Migrate(legacy);
                    return State(
                        ConfigurationLoadKind.MigratedFromV1,
                        migrated,
                        sourceFingerprint: sourceFingerprint);
                }
                catch (ArgumentException exception)
                {
                    return State(
                        ConfigurationLoadKind.Corrupt,
                        reasons: [exception.Message],
                        sourceFingerprint: sourceFingerprint);
                }
            }

            if (schemaVersion != LauncherConfiguration.CurrentSchemaVersion)
            {
                return State(
                    ConfigurationLoadKind.UnsupportedSchema,
                    reasons:
                    [
                        $"schemaVersion: Schema version '{schemaVersion}' is not supported."
                    ],
                    sourceFingerprint: sourceFingerprint);
            }

            var configuration = JsonSerializer.Deserialize(
                bytes,
                LauncherConfigurationTypeInfo);
            if (configuration is null)
            {
                return State(
                    ConfigurationLoadKind.Corrupt,
                    reasons: ["document: The configuration document is null."],
                    sourceFingerprint: sourceFingerprint);
            }

            var issues = ConfigurationValidator.Validate(configuration);
            if (issues.Count > 0)
            {
                return State(
                    ConfigurationLoadKind.Corrupt,
                    reasons: FormatIssues(issues),
                    sourceFingerprint: sourceFingerprint);
            }

            return State(
                ConfigurationLoadKind.Loaded,
                configuration,
                sourceFingerprint: sourceFingerprint);
        }
        catch (JsonException exception)
        {
            return State(
                ConfigurationLoadKind.Corrupt,
                reasons: [exception.Message],
                sourceFingerprint: sourceFingerprint);
        }
    }

    public async Task SaveAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        Directory.CreateDirectory(_rootPath);
        await using var writerLease = await AcquireWriterLeaseAsync(cancellationToken)
            .ConfigureAwait(false);
        await SaveCoreAsync(configuration, cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveCoreAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken,
        byte[]? expectedSourceBytes = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var issues = ConfigurationValidator.Validate(configuration);
        if (issues.Count > 0)
        {
            throw new ArgumentException(
                $"The configuration is invalid: {string.Join("; ", FormatIssues(issues))}",
                nameof(configuration));
        }

        var normalized = ConfigurationValidator.Normalize(configuration);
        issues = ConfigurationValidator.Validate(normalized);
        if (issues.Count > 0)
        {
            throw new ArgumentException(
                $"The configuration is invalid after normalization: {string.Join("; ", FormatIssues(issues))}",
                nameof(configuration));
        }

        Directory.CreateDirectory(_rootPath);
        await WriteJsonAtomicallyAsync(
            _settingsPath,
            normalized,
            overwrite: true,
            cancellationToken,
            expectedSourceBytes).ConfigureAwait(false);
    }

    public Task<string> BackUpAndResetAsync(
        CancellationToken cancellationToken = default)
        => BackUpAndResetCoreAsync(expectedSource: null, cancellationToken);

    public Task<string> BackUpAndResetAsync(
        ConfigurationSourceFingerprint expectedSource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedSource);
        return BackUpAndResetCoreAsync(expectedSource, cancellationToken);
    }

    private async Task<string> BackUpAndResetCoreAsync(
        ConfigurationSourceFingerprint? expectedSource,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_rootPath);
        await using var writerLease = await AcquireWriterLeaseAsync(cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        byte[] originalBytes;
        try
        {
            _testHooks?.BeforeReadSourceForReset?.Invoke(_settingsPath);
            originalBytes = await File.ReadAllBytesAsync(
                _settingsPath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException exception)
        {
            throw new IOException(
                $"The configuration file '{_settingsPath}' does not exist, so it cannot be backed up.",
                exception);
        }
        catch (DirectoryNotFoundException exception)
        {
            throw new IOException(
                $"The configuration file '{_settingsPath}' does not exist, so it cannot be backed up.",
                exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new IOException(
                "The settings file could not be read before recovery. Your saved settings were not replaced.",
                exception);
        }
        catch (IOException exception)
        {
            throw new IOException(
                "The settings file could not be read before recovery. Your saved settings were not replaced.",
                exception);
        }

        var expectedFingerprint =
            expectedSource ?? ConfigurationSourceFingerprint.Create(originalBytes);
        if (!expectedFingerprint.Matches(originalBytes))
        {
            throw new ConfigurationSourceChangedException(_settingsPath);
        }

        var timestamp = _timeProvider
            .GetUtcNow()
            .UtcDateTime
            .ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var backupPath = Path.Combine(
            _rootPath,
            $"settings-v1.corrupt-{timestamp}.json");

        await WriteBytesAtomicallyAsync(
            backupPath,
            originalBytes,
            overwrite: false,
            cancellationToken).ConfigureAwait(false);
        _testHooks?.BeforeBackupVerification?.Invoke(backupPath);
        await VerifyBackupAsync(
            backupPath,
            originalBytes,
            cancellationToken).ConfigureAwait(false);
        await VerifySourceUnchangedAsync(
            originalBytes,
            cancellationToken).ConfigureAwait(false);

        await SaveCoreAsync(
            LauncherConfiguration.Empty,
            cancellationToken,
            originalBytes).ConfigureAwait(false);
        return backupPath;
    }

    private async Task WriteJsonAtomicallyAsync(
        string destinationPath,
        LauncherConfiguration configuration,
        bool overwrite,
        CancellationToken cancellationToken,
        byte[]? expectedSourceBytes = null)
    {
        var temporaryPath = CreateTemporaryPath(destinationPath);

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    configuration,
                    LauncherConfigurationTypeInfo,
                    cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            _testHooks?.BeforeMove?.Invoke(temporaryPath, destinationPath);
            if (expectedSourceBytes is not null)
            {
                await VerifySourceUnchangedAsync(
                    expectedSourceBytes,
                    cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporaryPath, destinationPath, overwrite);
        }
        finally
        {
            DeleteTemporaryFile(temporaryPath);
        }
    }

    private async Task WriteBytesAtomicallyAsync(
        string destinationPath,
        byte[] bytes,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        var temporaryPath = CreateTemporaryPath(destinationPath);

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            _testHooks?.BeforeMove?.Invoke(temporaryPath, destinationPath);
            File.Move(temporaryPath, destinationPath, overwrite);
        }
        finally
        {
            DeleteTemporaryFile(temporaryPath);
        }
    }

    private async Task<FileStream> AcquireWriterLeaseAsync(
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    _writerLeasePath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.Asynchronous);
            }
            catch (IOException exception) when (IsWriterLeaseContention(exception))
            {
                if (stopwatch.Elapsed >= WriterLeaseTimeout)
                {
                    throw new IOException(
                        $"Could not acquire the configuration writer lease '{_writerLeasePath}' within {WriterLeaseTimeout.TotalSeconds:0} seconds.",
                        exception);
                }

                await Task.Delay(WriterLeaseRetryDelay, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static bool IsWriterLeaseContention(IOException exception)
    {
        var errorCode = exception.HResult & 0xFFFF;
        return OperatingSystem.IsWindows()
            ? errorCode is WindowsSharingViolation or WindowsLockViolation
            : errorCode is LinuxTryAgain or MacOsWouldBlock;
    }

    private async Task VerifyBackupAsync(
        string backupPath,
        byte[] expectedBytes,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        FileStream stream;
        try
        {
            _testHooks?.BeforeOpenBackupForVerification?.Invoke(backupPath);
            stream = new FileStream(
                backupPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new IOException(
                "The configuration backup could not be opened for verification. Your saved settings were not replaced.",
                exception);
        }

        await using (stream)
        {
            if (stream.Length != expectedBytes.LongLength)
            {
                throw new IOException(
                    $"The configuration backup length does not match the source ({stream.Length} != {expectedBytes.LongLength}).");
            }

            var backupHash = await SHA256.HashDataAsync(
                stream,
                cancellationToken).ConfigureAwait(false);
            var expectedHash = SHA256.HashData(expectedBytes);
            if (!CryptographicOperations.FixedTimeEquals(backupHash, expectedHash))
            {
                throw new IOException(
                    "The configuration backup SHA-256 does not match the source.");
            }
        }
    }

    private async Task VerifySourceUnchangedAsync(
        byte[] originalBytes,
        CancellationToken cancellationToken)
    {
        byte[] currentBytes;
        try
        {
            currentBytes = await File.ReadAllBytesAsync(
                _settingsPath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                "The settings file could not be verified before recovery. Your saved settings were not replaced.",
                exception);
        }

        if (currentBytes.LongLength != originalBytes.LongLength
            || !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(currentBytes),
                SHA256.HashData(originalBytes)))
        {
            throw new ConfigurationSourceChangedException(_settingsPath);
        }
    }

    private static string CreateTemporaryPath(string destinationPath)
        => Path.Combine(
            Path.GetDirectoryName(destinationPath)!,
            $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");

    private static void DeleteTemporaryFile(string temporaryPath)
    {
        if (File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
        }
    }

    private ConfigurationLoadState State(
        ConfigurationLoadKind kind,
        LauncherConfiguration? configuration = null,
        IReadOnlyList<string>? reasons = null,
        ConfigurationSourceFingerprint? sourceFingerprint = null)
        => new(
            kind,
            configuration,
            _settingsPath,
            reasons ?? Array.Empty<string>(),
            sourceFingerprint);

    private ConfigurationLoadState MissingOrUnreadableRoot(IOException exception)
        => File.Exists(_rootPath)
            ? State(
                ConfigurationLoadKind.Unreadable,
                reasons: [exception.Message])
            : State(ConfigurationLoadKind.Missing);

    private static IReadOnlyList<string> FormatIssues(
        IReadOnlyList<ValidationIssue> issues)
        => issues.Select(issue => $"{issue.Field}: {issue.Message}").ToArray();
}
