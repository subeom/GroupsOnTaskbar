using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Win32.SafeHandles;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Core.Configuration;

public sealed class JsonGroupStore : IGroupStore
{
    private const int LinuxTryAgain = 11;
    private const int WindowsSharingViolation = 32;
    private const int WindowsLockViolation = 33;
    private const int MacOsWouldBlock = 35;
    private const int UnixFileLockExclusive = 2;
    private const int UnixFileLockNonBlocking = 4;

    private static readonly JsonTypeInfo<LauncherConfiguration> LauncherConfigurationTypeInfo =
        LauncherConfigurationJsonContext.Default.LauncherConfiguration;
    private static readonly JsonTypeInfo<LegacyLauncherConfiguration> LegacyConfigurationTypeInfo =
        LauncherConfigurationJsonContext.Default.LegacyLauncherConfiguration;
    private static readonly JsonTypeInfo<ConfigurationResetJournal> ResetJournalTypeInfo =
        LauncherConfigurationJsonContext.Default.ConfigurationResetJournal;
    private static readonly TimeSpan WriterLeaseRetryDelay = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan WriterLeaseTimeout = TimeSpan.FromSeconds(10);

    private readonly string _rootPath;
    private readonly string _settingsPath;
    private readonly string _resetJournalPath;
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
        _resetJournalPath = _settingsPath + ".reset-pending.json";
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
        FileStream writerLease;
        try
        {
            writerLease = await AcquireWriterLeaseAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DirectoryNotFoundException exception)
        {
            return MissingOrUnreadableRoot(exception);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            return State(
                ConfigurationLoadKind.Unreadable,
                reasons: [exception.Message]);
        }

        try
        {
            try
            {
                await RecoverInterruptedResetAsync(
                    cancellationToken,
                    tolerateJournalCleanupFailure: true)
                    .ConfigureAwait(false);
            }
            catch (IOException exception)
            {
                return State(
                    ConfigurationLoadKind.Unreadable,
                    reasons: [exception.Message]);
            }

            return await LoadStateUnderWriterLeaseAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await writerLease.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<ConfigurationLoadState> LoadStateUnderWriterLeaseAsync(
        CancellationToken cancellationToken)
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
        await SaveAndGetAsync(configuration, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<LauncherConfiguration> SaveAndGetAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(_rootPath);
        await using var writerLease = await AcquireWriterLeaseAsync(cancellationToken)
            .ConfigureAwait(false);
        return await SaveCoreAsync(
            configuration,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<LauncherConfiguration> SaveAndGetIfUnchangedAsync(
        LauncherConfiguration expectedConfiguration,
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedConfiguration);
        ArgumentNullException.ThrowIfNull(configuration);
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(_rootPath);
        await using var writerLease = await AcquireWriterLeaseAsync(
            cancellationToken).ConfigureAwait(false);
        try
        {
            await RecoverInterruptedResetAsync(
                cancellationToken,
                tolerateJournalCleanupFailure: true).ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            throw new IOException(
                "The saved settings could not be verified. Reopen Settings and try again.",
                exception);
        }

        var loadState = await LoadStateUnderWriterLeaseAsync(
            cancellationToken).ConfigureAwait(false);
        var currentConfiguration = loadState.Kind switch
        {
            ConfigurationLoadKind.Missing => LauncherConfiguration.Empty,
            ConfigurationLoadKind.Loaded
                or ConfigurationLoadKind.MigratedFromV1
                => loadState.Configuration,
            _ => null
        };
        if (currentConfiguration is null
            || !currentConfiguration.Equals(expectedConfiguration))
        {
            throw new IOException(
                "The saved settings changed before this edit could be saved. Reopen Settings and try again.");
        }

        return await SaveCoreAsync(
            configuration,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<LauncherConfiguration> SaveCoreAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken,
        ResetCommitContext? resetCommit = null)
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
            overwrite: resetCommit is null,
            cancellationToken,
            resetCommit).ConfigureAwait(false);

        return normalized;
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
        await RecoverInterruptedResetAsync(
            cancellationToken,
            tolerateJournalCleanupFailure: false)
            .ConfigureAwait(false);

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
        await using var backupLease = await OpenVerifiedBackupLeaseAsync(
            backupPath,
            originalBytes,
            cancellationToken).ConfigureAwait(false);

        await SaveCoreAsync(
            LauncherConfiguration.Empty,
            cancellationToken,
            new ResetCommitContext(
                originalBytes,
                backupPath,
                expectedFingerprint,
                backupLease)).ConfigureAwait(false);
        return backupPath;
    }

    private async Task WriteJsonAtomicallyAsync(
        string destinationPath,
        LauncherConfiguration configuration,
        bool overwrite,
        CancellationToken cancellationToken,
        ResetCommitContext? resetCommit = null)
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

            if (resetCommit is null)
            {
                _testHooks?.BeforeMove?.Invoke(temporaryPath, destinationPath);
                File.Move(temporaryPath, destinationPath, overwrite);
            }
            else
            {
                await PublishResetAsync(
                    temporaryPath,
                    destinationPath,
                    resetCommit,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            DeleteTemporaryFile(temporaryPath);
        }
    }

    private async Task PublishResetAsync(
        string temporaryPath,
        string destinationPath,
        ResetCommitContext resetCommit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var displacedPath = CreateDisplacedResetPath();
        var journalBytes = JsonSerializer.SerializeToUtf8Bytes(
            new ConfigurationResetJournal(
                displacedPath,
                resetCommit.BackupPath,
                resetCommit.SourceFingerprint),
            ResetJournalTypeInfo);
        await WriteBytesAtomicallyAsync(
            _resetJournalPath,
            journalBytes,
            overwrite: false,
            cancellationToken).ConfigureAwait(false);

        var sourceDisplaced = false;
        var resetCommitted = false;
        try
        {
            _testHooks?.BeforeMove?.Invoke(temporaryPath, destinationPath);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(destinationPath, displacedPath, overwrite: false);
                sourceDisplaced = true;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                throw new IOException(
                    "The settings file could not be displaced for recovery. Your saved settings were not replaced.",
                    exception);
            }

            await VerifyDisplacedSourceAsync(
                displacedPath,
                destinationPath,
                resetCommit.ExpectedSourceBytes,
                cancellationToken).ConfigureAwait(false);

            _testHooks?.BeforeFinalBackupVerification?.Invoke(resetCommit.BackupPath);
            await resetCommit.BackupLease.VerifyAsync(
                resetCommit.ExpectedSourceBytes,
                cancellationToken).ConfigureAwait(false);

            _testHooks?.BeforeResetPublish?.Invoke(destinationPath);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporaryPath, destinationPath, overwrite: false);
                resetCommitted = true;
            }
            catch (Exception exception) when (
                (exception is IOException or UnauthorizedAccessException)
                && FileOrDirectoryExists(destinationPath))
            {
                throw new ConfigurationSourceChangedException(
                    destinationPath,
                    exception);
            }

            // Retain the displaced file as a verified pre-reset rollback copy.
            TryDeleteResetJournal();
        }
        catch (Exception failure)
        {
            if (resetCommitted)
            {
                throw;
            }

            if (!sourceDisplaced)
            {
                try
                {
                    // Finish rollback before propagating cancellation from the reset.
                    await RestoreAfterFailedDisplacementAsync(
                        resetCommit.ExpectedSourceBytes,
                        resetCommit.BackupPath,
                        _resetJournalPath,
                        CancellationToken.None,
                        backupLease: resetCommit.BackupLease).ConfigureAwait(false);
                }
                catch (ConfigurationSourceChangedException)
                {
                    throw;
                }
                catch (Exception restorationFailure)
                {
                    var recoveryException = new AggregateException(
                        failure,
                        restorationFailure);
                    if (failure is OperationCanceledException cancellationFailure)
                    {
                        throw new OperationCanceledException(
                            "The reset was canceled, and the original settings could not be safely restored. The reset journal and recovery data were retained for manual or restart recovery.",
                            recoveryException,
                            cancellationFailure.CancellationToken);
                    }

                    throw new IOException(
                        "The reset failed before the original settings were displaced, and the original settings could not be safely restored. The reset journal and recovery data were retained for manual or restart recovery.",
                        recoveryException);
                }

                throw;
            }

            var abortCleanupFailure = RestoreDisplacedOriginalAndDeleteJournal(
                displacedPath,
                destinationPath);
            if (abortCleanupFailure is not null)
            {
                var recoveryException = new AggregateException(
                    failure,
                    abortCleanupFailure);
                if (failure is OperationCanceledException cancellationFailure)
                {
                    throw new OperationCanceledException(
                        $"The reset was canceled, and the displaced original or reset journal could not be safely restored or cleaned up without overwriting '{destinationPath}'.",
                        recoveryException,
                        cancellationFailure.CancellationToken);
                }

                throw new AggregateException(
                    $"The reset failed, and the displaced original or reset journal could not be safely restored or cleaned up without overwriting '{destinationPath}'.",
                    failure,
                    abortCleanupFailure);
            }

            throw;
        }
    }

    private async Task RecoverInterruptedResetAsync(
        CancellationToken cancellationToken,
        bool tolerateJournalCleanupFailure)
    {
        if (!FileOrDirectoryExists(_resetJournalPath))
        {
            return;
        }

        if (FileOrDirectoryExists(_settingsPath))
        {
            if (tolerateJournalCleanupFailure)
            {
                TryDeleteResetJournal();
            }
            else
            {
                DeleteResetJournal();
            }

            return;
        }

        if (!File.Exists(_resetJournalPath))
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' is not a readable file.");
        }

        ConfigurationResetJournal? journal;
        try
        {
            var journalBytes = await File.ReadAllBytesAsync(
                _resetJournalPath,
                cancellationToken).ConfigureAwait(false);
            journal = JsonSerializer.Deserialize(journalBytes, ResetJournalTypeInfo);
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or JsonException
                or NotSupportedException)
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' could not be read or parsed.",
                exception);
        }

        if (journal is null)
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' is empty or invalid.");
        }

        var (displacedPath, backupPath) = ValidateResetJournal(journal);

        if (!File.Exists(displacedPath))
        {
            byte[] backupBytes;
            try
            {
                backupBytes = await File.ReadAllBytesAsync(
                    backupPath,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                throw new IOException(
                    $"Interrupted reset displaced settings '{displacedPath}' are missing or not a file, the recovery backup '{backupPath}' could not be read, and '{_settingsPath}' is absent.",
                    exception);
            }

            if (!journal.SourceFingerprint.Matches(backupBytes))
            {
                throw new IOException(
                    $"Interrupted reset recovery backup '{backupPath}' does not match the source fingerprint recorded in '{_resetJournalPath}'.");
            }

            await VerifyBackupAsync(
                backupPath,
                backupBytes,
                cancellationToken).ConfigureAwait(false);
            await RestoreAfterFailedDisplacementAsync(
                backupBytes,
                backupPath,
                _resetJournalPath,
                cancellationToken,
                tolerateJournalCleanupFailure).ConfigureAwait(false);
            return;
        }

        byte[] displacedBytes;
        try
        {
            displacedBytes = await File.ReadAllBytesAsync(
                displacedPath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                $"Interrupted reset displaced settings '{displacedPath}' could not be read.",
                exception);
        }

        if (!journal.SourceFingerprint.Matches(displacedBytes))
        {
            throw new IOException(
                $"Interrupted reset displaced settings '{displacedPath}' do not match the source fingerprint recorded in '{_resetJournalPath}'.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            File.Move(displacedPath, _settingsPath, overwrite: false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                $"Interrupted reset displaced settings '{displacedPath}' could not be restored to '{_settingsPath}' without overwriting it.",
                exception);
        }

        if (tolerateJournalCleanupFailure)
        {
            TryDeleteResetJournal();
        }
        else
        {
            DeleteResetJournal();
        }
    }

    private async Task RestoreAfterFailedDisplacementAsync(
        byte[] expectedBytes,
        string backupPath,
        string journalPath,
        CancellationToken cancellationToken,
        bool tolerateJournalCleanupFailure = false,
        VerifiedBackupLease? backupLease = null)
    {
        if (Directory.Exists(_settingsPath))
        {
            DeleteResetJournalAfterRestore(
                journalPath,
                tolerateJournalCleanupFailure);
            return;
        }

        byte[]? existingBytes;
        try
        {
            existingBytes = await File.ReadAllBytesAsync(
                _settingsPath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            existingBytes = null;
        }
        catch (DirectoryNotFoundException)
        {
            existingBytes = null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            if (!FileOrDirectoryExists(_settingsPath))
            {
                existingBytes = null;
            }
            else
            {
                DeleteResetJournalAfterRestore(
                    journalPath,
                    tolerateJournalCleanupFailure);
                throw new ConfigurationSourceChangedException(
                    _settingsPath,
                    exception);
            }
        }

        if (existingBytes is not null)
        {
            DeleteResetJournalAfterRestore(
                journalPath,
                tolerateJournalCleanupFailure);
            if (!existingBytes.AsSpan().SequenceEqual(expectedBytes))
            {
                throw new ConfigurationSourceChangedException(_settingsPath);
            }

            return;
        }

        byte[] backupBytes;
        if (backupLease is not null)
        {
            await backupLease.VerifyAsync(
                expectedBytes,
                cancellationToken).ConfigureAwait(false);
            backupBytes = expectedBytes;
        }
        else
        {
            try
            {
                backupBytes = await File.ReadAllBytesAsync(
                    backupPath,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                throw new IOException(
                    $"The recovery backup '{backupPath}' could not be read after reset displacement failed.",
                    exception);
            }
        }

        if (backupBytes.LongLength != expectedBytes.LongLength
            || !ConfigurationSourceFingerprint.Create(backupBytes)
                .Matches(expectedBytes)
            || !backupBytes.AsSpan().SequenceEqual(expectedBytes))
        {
            throw new IOException(
                $"The recovery backup '{backupPath}' no longer matches the exact original settings bytes.");
        }

        try
        {
            await WriteBytesAtomicallyAsync(
                _settingsPath,
                backupBytes,
                overwrite: false,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (FileOrDirectoryExists(_settingsPath))
            {
                DeleteResetJournalAfterRestore(
                    journalPath,
                    tolerateJournalCleanupFailure);
                throw new ConfigurationSourceChangedException(
                    _settingsPath,
                    exception);
            }

            throw;
        }

        DeleteResetJournalAfterRestore(
            journalPath,
            tolerateJournalCleanupFailure);
    }

    private (string DisplacedPath, string BackupPath) ValidateResetJournal(
        ConfigurationResetJournal journal)
    {
        if (journal.SourceFingerprint is null
            || journal.SourceFingerprint.Length < 0
            || journal.SourceFingerprint.Sha256Hex is null
            || journal.SourceFingerprint.Sha256Hex.Length != 64
            || !journal.SourceFingerprint.Sha256Hex.All(IsHexDigit))
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' has an invalid source fingerprint.");
        }

        var displacedPath = ResolveJournalArtifactPath(
            journal.DisplacedPath,
            "displacedPath");
        var backupPath = ResolveJournalArtifactPath(
            journal.BackupPath,
            "backupPath");
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(displacedPath, backupPath, pathComparison)
            || string.Equals(displacedPath, _settingsPath, pathComparison)
            || string.Equals(displacedPath, _resetJournalPath, pathComparison)
            || string.Equals(backupPath, _settingsPath, pathComparison)
            || string.Equals(backupPath, _resetJournalPath, pathComparison))
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' contains conflicting artifact paths.");
        }

        return (displacedPath, backupPath);
    }

    private string ResolveJournalArtifactPath(string? path, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' has an invalid {propertyName}.");
        }

        string resolvedPath;
        try
        {
            resolvedPath = Path.GetFullPath(
                Path.IsPathFullyQualified(path)
                    ? path
                    : Path.Combine(_rootPath, path));
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or NotSupportedException
                or PathTooLongException)
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' has an invalid {propertyName}.",
                exception);
        }

        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!string.Equals(
                Path.GetDirectoryName(resolvedPath),
                _rootPath,
                pathComparison))
        {
            throw new IOException(
                $"Interrupted reset journal '{_resetJournalPath}' references {propertyName} outside the configuration directory.");
        }

        return resolvedPath;
    }

    private static bool IsHexDigit(char character)
        => character is >= '0' and <= '9'
            or >= 'A' and <= 'F'
            or >= 'a' and <= 'f';

    private void DeleteResetJournal()
        => DeleteResetJournal(_resetJournalPath);

    private bool TryDeleteResetJournal()
        => TryDeleteResetJournal(_resetJournalPath);

    private bool TryDeleteResetJournal(string journalPath)
    {
        try
        {
            _testHooks?.BeforeDeleteResetJournal?.Invoke(journalPath);
            File.Delete(journalPath);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void DeleteResetJournal(string journalPath)
    {
        try
        {
            _testHooks?.BeforeDeleteResetJournal?.Invoke(journalPath);
            File.Delete(journalPath);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                $"Interrupted reset journal '{journalPath}' could not be removed after recovery.",
                exception);
        }
    }

    private void DeleteResetJournalAfterRestore(
        string journalPath,
        bool tolerateJournalCleanupFailure)
    {
        if (tolerateJournalCleanupFailure)
        {
            TryDeleteResetJournal(journalPath);
            return;
        }

        DeleteResetJournal(journalPath);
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
        await using var lease = await OpenVerifiedBackupLeaseAsync(
            backupPath,
            expectedBytes,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<VerifiedBackupLease> OpenVerifiedBackupLeaseAsync(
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

        var lease = new VerifiedBackupLease(stream);
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                // Unix emulates non-None FileShare values as shared locks.
                // Upgrade the held handle so delete-sharing writers still conflict.
                if (Flock(stream.SafeFileHandle, UnixFileLockExclusive | UnixFileLockNonBlocking) != 0)
                {
                    throw new IOException(
                        "The configuration backup could not be exclusively locked for verification.",
                        Marshal.GetLastPInvokeError());
                }
            }

            await lease.VerifyAsync(
                expectedBytes,
                cancellationToken).ConfigureAwait(false);
            return lease;
        }
        catch
        {
            await lease.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class VerifiedBackupLease(FileStream stream) : IAsyncDisposable
    {
        private readonly FileStream _stream = stream;

        public async Task VerifyAsync(
            byte[] expectedBytes,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _stream.Position = 0;

            if (_stream.Length != expectedBytes.LongLength)
            {
                throw new IOException(
                    $"The configuration backup length does not match the source ({_stream.Length} != {expectedBytes.LongLength}).");
            }

            var backupHash = await SHA256.HashDataAsync(
                _stream,
                cancellationToken).ConfigureAwait(false);
            var expectedHash = SHA256.HashData(expectedBytes);
            if (!CryptographicOperations.FixedTimeEquals(backupHash, expectedHash))
            {
                throw new IOException(
                    "The configuration backup SHA-256 does not match the source.");
            }
        }

        public ValueTask DisposeAsync() => _stream.DisposeAsync();
    }

    [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    private static extern int Flock(SafeFileHandle fileHandle, int operation);

    private static async Task VerifyDisplacedSourceAsync(
        string displacedPath,
        string destinationPath,
        byte[] expectedBytes,
        CancellationToken cancellationToken)
    {
        byte[] displacedBytes;
        try
        {
            displacedBytes = await File.ReadAllBytesAsync(
                displacedPath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                "The displaced settings file could not be verified before recovery. Your saved settings were not replaced.",
                exception);
        }

        if (displacedBytes.LongLength != expectedBytes.LongLength
            || !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(displacedBytes),
                SHA256.HashData(expectedBytes)))
        {
            throw new ConfigurationSourceChangedException(destinationPath);
        }
    }

    private static Exception? RestoreDisplacedOriginal(
        string displacedPath,
        string destinationPath)
    {
        if (FileOrDirectoryExists(destinationPath))
        {
            return null;
        }

        try
        {
            File.Move(displacedPath, destinationPath, overwrite: false);
            return null;
        }
        catch (Exception exception) when (
            (exception is IOException or UnauthorizedAccessException)
            && FileOrDirectoryExists(destinationPath))
        {
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private Exception? RestoreDisplacedOriginalAndDeleteJournal(
        string displacedPath,
        string destinationPath)
    {
        var restorationFailure = RestoreDisplacedOriginal(
            displacedPath,
            destinationPath);
        if (restorationFailure is not null)
        {
            return restorationFailure;
        }

        try
        {
            DeleteResetJournal();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private string CreateDisplacedResetPath()
    {
        var timestamp = _timeProvider
            .GetUtcNow()
            .UtcDateTime
            .ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return Path.Combine(
            _rootPath,
            $"settings-v1.pre-reset-{timestamp}-{Guid.NewGuid():N}.json");
    }

    private static bool FileOrDirectoryExists(string path)
        => File.Exists(path) || Directory.Exists(path);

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

    private sealed record ResetCommitContext(
        byte[] ExpectedSourceBytes,
        string BackupPath,
        ConfigurationSourceFingerprint SourceFingerprint,
        VerifiedBackupLease BackupLease);
}
