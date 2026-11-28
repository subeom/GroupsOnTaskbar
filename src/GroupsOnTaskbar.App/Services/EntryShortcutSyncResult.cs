using System.Runtime.InteropServices;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.App.Services;

public enum EntryShortcutSyncStatus
{
    Created,
    Updated,
    Unchanged,
    RepairRequired,
    Failed
}

public sealed record EntryShortcutSyncResult(
    EntryShortcutSyncStatus Status,
    string? ExceptionType,
    string? SafeMessage,
    string Path)
{
    public bool IsSuccess => Status is
        EntryShortcutSyncStatus.Created
        or EntryShortcutSyncStatus.Updated
        or EntryShortcutSyncStatus.Unchanged;

    public static EntryShortcutSyncResult Created(string path)
        => new(
            EntryShortcutSyncStatus.Created,
            ExceptionType: null,
            SafeMessage: null,
            ValidatePath(path));

    public static EntryShortcutSyncResult Updated(string path)
        => new(
            EntryShortcutSyncStatus.Updated,
            ExceptionType: null,
            SafeMessage: null,
            ValidatePath(path));

    public static EntryShortcutSyncResult Unchanged(string path)
        => new(
            EntryShortcutSyncStatus.Unchanged,
            ExceptionType: null,
            SafeMessage: null,
            ValidatePath(path));

    public static EntryShortcutSyncResult RepairRequired(
        string path,
        string safeMessage,
        Exception? exception = null)
        => new(
            EntryShortcutSyncStatus.RepairRequired,
            exception?.GetType().Name,
            ValidateSafeMessage(safeMessage),
            ValidatePath(path));

    public static EntryShortcutSyncResult Failed(
        string path,
        Exception exception,
        string? safeMessage = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return new(
            EntryShortcutSyncStatus.Failed,
            exception.GetType().Name,
            safeMessage is null
                ? CreateFailureMessage(exception)
                : ValidateSafeMessage(safeMessage),
            ValidatePath(path));
    }

    private static string ValidatePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return path;
    }

    private static string ValidateSafeMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return message;
    }

    private static string CreateFailureMessage(Exception exception)
    {
        return exception switch
        {
            UnauthorizedAccessException =>
                "Access to the Start shortcut folder was denied.",
            COMException =>
                "Windows could not create or inspect the Start shortcut.",
            IOException =>
                "The Start shortcut could not be written.",
            _ => "The Start shortcut could not be synchronized."
        };
    }
}

public interface IEntryShortcutSyncService
{
    EntryShortcutSyncResult StageDeletionIntents(
        LauncherConfiguration previous,
        LauncherConfiguration next);

    EntryShortcutSyncResult[] SyncConfiguration(
        LauncherConfiguration previous,
        LauncherConfiguration current,
        Func<AppGroup, string>? iconProvider = null);

    async Task<EntryShortcutTransactionResult> SaveAndSyncAsync(
        LauncherConfiguration previous,
        LauncherConfiguration next,
        Func<CancellationToken, Task<LauncherConfiguration>> saveAsync,
        CancellationToken cancellationToken = default,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(saveAsync);
        cancellationToken.ThrowIfCancellationRequested();

        var stageResult = StageDeletionIntents(previous, next);
        if (!stageResult.IsSuccess)
        {
            return new EntryShortcutTransactionResult(
                stageResult,
                SavedConfiguration: null,
                SyncResults: []);
        }

        var savedConfiguration =
            await saveAsync(cancellationToken).ConfigureAwait(false);
        EntryShortcutSyncResult[] syncResults;
        try
        {
            syncResults = SyncConfiguration(
                previous,
                savedConfiguration,
                iconProvider);
        }
        catch (Exception exception)
        {
            syncResults =
            [
                EntryShortcutSyncResult.Failed(
                    "entry-shortcut-sync",
                    exception,
                    "The Start shortcuts could not be synchronized after the settings were saved.")
            ];
        }

        return new EntryShortcutTransactionResult(
            stageResult,
            savedConfiguration,
            syncResults);
    }

    Task<EntryShortcutSyncResult[]> ReconcileAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            SyncConfiguration(
                configuration,
                configuration,
                iconProvider));
    }

    async Task<EntryShortcutReconcileResult> ReconcileLatestAsync(
        Func<CancellationToken, Task<LauncherConfiguration>> loadAsync,
        CancellationToken cancellationToken = default,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(loadAsync);
        cancellationToken.ThrowIfCancellationRequested();

        var configuration =
            await loadAsync(cancellationToken).ConfigureAwait(false);
        var syncResults =
            await ReconcileAsync(
                configuration,
                cancellationToken,
                iconProvider).ConfigureAwait(false);
        return new EntryShortcutReconcileResult(
            configuration,
            syncResults);
    }
}

public sealed record EntryShortcutTransactionResult(
    EntryShortcutSyncResult StageResult,
    LauncherConfiguration? SavedConfiguration,
    EntryShortcutSyncResult[] SyncResults);

public sealed record EntryShortcutReconcileResult(
    LauncherConfiguration? Configuration,
    EntryShortcutSyncResult[] SyncResults);
