using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.Core.Activation;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.App.Services;

public sealed class EntryShortcutService : IEntryShortcutSyncService
{
    internal const string TemporaryLinkExtension = "tmp";
    internal const string RollbackLinkExtension = "rollback.recovery";

    private const int StringBufferCapacity = 32768;
    private const uint SlgpRawPath = 0x4;
    private const uint StorageModeRead = 0;
    private const int PropertyNotFound = unchecked((int)0x80070490);
    private static readonly TimeSpan DefaultSyncLeaseTimeout =
        TimeSpan.FromSeconds(5);

    private readonly string? _executablePath;
    private readonly string? _iconPath;
    private readonly string? _startFolderPath;
    private readonly EntryShortcutDeletionLedger _deletionLedger;
    private readonly string? _syncLeasePath;
    private readonly IGroupIconProvider? _groupIconProvider;
    private readonly EntryShortcutServiceTestHooks? _testHooks;

    public EntryShortcutService(
        string? executablePath = null,
        string? iconPath = null,
        string? startFolderPath = null,
        IGroupIconProvider? groupIconProvider = null)
        : this(
            executablePath,
            iconPath,
            startFolderPath,
            deletionLedgerPath: null,
            testHooks: null,
            groupIconProvider: groupIconProvider)
    {
    }

    internal EntryShortcutService(
        string? executablePath,
        string? iconPath,
        string? startFolderPath,
        EntryShortcutServiceTestHooks? testHooks)
        : this(
            executablePath,
            iconPath,
            startFolderPath,
            deletionLedgerPath: null,
            testHooks: testHooks,
            groupIconProvider: null)
    {
    }

    internal EntryShortcutService(
        string? executablePath,
        string? iconPath,
        string? startFolderPath,
        string? deletionLedgerPath,
        EntryShortcutServiceTestHooks? testHooks,
        IGroupIconProvider? groupIconProvider = null)
        : this(
            executablePath,
            iconPath,
            startFolderPath,
            deletionLedgerPath,
            CreateSyncLeasePath(deletionLedgerPath),
            testHooks,
            groupIconProvider)
    {
    }

    internal EntryShortcutService(
        string? executablePath,
        string? iconPath,
        string? startFolderPath,
        string? deletionLedgerPath,
        string? syncLeasePath,
        EntryShortcutServiceTestHooks? testHooks,
        IGroupIconProvider? groupIconProvider = null)
        : this(
            executablePath,
            iconPath,
            startFolderPath,
            CreateDeletionLedger(deletionLedgerPath),
            syncLeasePath,
            testHooks,
            groupIconProvider)
    {
    }

    private EntryShortcutService(
        string? executablePath,
        string? iconPath,
        string? startFolderPath,
        EntryShortcutDeletionLedger deletionLedger,
        string? syncLeasePath,
        EntryShortcutServiceTestHooks? testHooks,
        IGroupIconProvider? groupIconProvider)
    {
        _executablePath = NormalizeOptionalPath(
            executablePath
            ?? TryGetDefaultRuntimeExecutablePath());
        _iconPath = NormalizeOptionalPath(
            iconPath
            ?? Path.Combine(
                AppContext.BaseDirectory,
                "Assets",
                "AppIcon.ico"));
        _startFolderPath = NormalizeOptionalPath(
            startFolderPath
            ?? TryGetDefaultStartFolderPath());
        _deletionLedger = deletionLedger;
        _syncLeasePath = NormalizeOptionalPath(syncLeasePath);
        _groupIconProvider = groupIconProvider;
        _testHooks = testHooks;
    }

    public string ExecutablePath => _executablePath ?? string.Empty;

    public string IconPath => _iconPath ?? string.Empty;

    public string StartFolderPath => _startFolderPath ?? string.Empty;

    internal string DeletionLedgerPath => _deletionLedger.ResultPath;

    internal string SyncLeasePath => _syncLeasePath ?? "entry-shortcut-sync.lock";

    public EntryShortcutSyncResult CreateOrUpdate(AppGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var outputPath = _startFolderPath is null
            ? group.EntryFileName
            : Path.Combine(_startFolderPath, group.EntryFileName);
        var managerCollision = RejectManagerShortcutCollision(
            outputPath,
            group.EntryFileName);
        if (managerCollision is not null)
        {
            return managerCollision;
        }

        if (_startFolderPath is null)
        {
            return EntryShortcutSyncResult.Failed(
                group.EntryFileName,
                new InvalidOperationException(
                    "The roaming application data folder is unavailable."));
        }

        return CreateOrUpdate(
            EntryShortcutPaths.GetShortcutPath(
                _startFolderPath,
                group.EntryFileName),
            _executablePath ?? string.Empty,
            group,
            _iconPath ?? string.Empty);
    }

    public EntryShortcutSyncResult CreateOrUpdate(
        string outputPath,
        string executablePath,
        AppGroup group,
        string? iconPath = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var managerCollision = RejectManagerShortcutCollision(
            outputPath,
            group.EntryFileName);
        if (managerCollision is not null)
        {
            return managerCollision;
        }

        var expected = new EntryShortcutDefinition(
            group.Name,
            $"--group {group.Id:D}",
            GroupAumid.For(group.Id));
        return CreateOrUpdateCore(
            outputPath,
            executablePath,
            expected,
            iconPath ?? _iconPath ?? string.Empty);
    }

    private static EntryShortcutSyncResult? RejectManagerShortcutCollision(
        string outputPath,
        string entryFileName)
    {
        if (!EntryFileNamePolicy.IsManagerFileName(entryFileName)
            && !EntryFileNamePolicy.IsManagerFileName(
                Path.GetFileName(outputPath)))
        {
            return null;
        }

        return EntryShortcutSyncResult.RepairRequired(
            outputPath,
            "The group entry shortcut path is reserved for the Taskbar Groups Manager.");
    }

    public EntryShortcutSyncResult CreateOrUpdateManager()
    {
        if (_startFolderPath is null)
        {
            return EntryShortcutSyncResult.Failed(
                EntryShortcutPaths.ManagerFileName,
                new InvalidOperationException(
                    "The roaming application data folder is unavailable."));
        }

        return CreateOrUpdateManager(
            EntryShortcutPaths.GetShortcutPath(
                _startFolderPath,
                EntryShortcutPaths.ManagerFileName),
            _executablePath ?? string.Empty,
            _iconPath ?? string.Empty);
    }

    public EntryShortcutSyncResult CreateOrUpdateManager(
        string outputPath,
        string executablePath,
        string? iconPath = null)
    {
        return CreateOrUpdateCore(
            outputPath,
            executablePath,
            new EntryShortcutDefinition(
                "Taskbar Groups Manager",
                "--manager",
                GroupAumid.Manager),
            iconPath ?? _iconPath ?? string.Empty);
    }

    public EntryShortcutSyncResult Delete(string entryFileName)
    {
        if (!EntryFileNamePolicy.IsValidGroupFileName(entryFileName))
        {
            throw new ArgumentException(
                "The entry filename must be a valid group .lnk filename component.",
                nameof(entryFileName));
        }

        if (_startFolderPath is null)
        {
            return EntryShortcutSyncResult.Failed(
                entryFileName,
                new InvalidOperationException(
                    "The roaming application data folder is unavailable."));
        }

        var outputPath = EntryShortcutPaths.GetShortcutPath(
            _startFolderPath,
            entryFileName);

        try
        {
            if (Directory.Exists(outputPath))
            {
                throw new IOException(
                    "The Start shortcut path is occupied by a directory.");
            }

            var existed = File.Exists(outputPath);
            File.Delete(outputPath);
            return existed
                ? EntryShortcutSyncResult.Updated(outputPath)
                : EntryShortcutSyncResult.Unchanged(outputPath);
        }
        catch (UnauthorizedAccessException exception)
        {
            return EntryShortcutSyncResult.Failed(outputPath, exception);
        }
        catch (IOException exception)
        {
            return EntryShortcutSyncResult.Failed(outputPath, exception);
        }
    }

    public EntryShortcutSyncResult StageDeletionIntents(
        LauncherConfiguration previous,
        LauncherConfiguration next)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);

        EntryShortcutSyncLease syncLease;
        try
        {
            syncLease = AcquireSyncLease();
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            return EntryShortcutSyncResult.Failed(
                SyncLeasePath,
                exception,
                "The entry shortcut synchronization lease could not be acquired.");
        }

        using (syncLease)
        {
            return StageDeletionIntentsUnderLease(previous, next);
        }
    }

    public EntryShortcutSyncResult[] SyncConfiguration(
        LauncherConfiguration previous,
        LauncherConfiguration current,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);

        EntryShortcutSyncLease syncLease;
        try
        {
            syncLease = AcquireSyncLease();
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            return
            [
                EntryShortcutSyncResult.Failed(
                    SyncLeasePath,
                    exception,
                    "The entry shortcut synchronization lease could not be acquired.")
            ];
        }

        using (syncLease)
        {
            try
            {
                _testHooks?.BeforeSyncStep?.Invoke();
            }
            catch (Exception exception) when (
                EntryShortcutDeletionLedger.IsPersistenceException(exception))
            {
                return
                [
                    EntryShortcutSyncResult.Failed(
                        SyncLeasePath,
                        exception,
                        "The entry shortcut synchronization step could not be started.")
                ];
            }

            return SyncConfigurationUnderLease(
                previous,
                current,
                iconProvider);
        }
    }

    public async Task<EntryShortcutTransactionResult> SaveAndSyncAsync(
        LauncherConfiguration previous,
        LauncherConfiguration next,
        Func<CancellationToken, Task<LauncherConfiguration>> saveAsync,
        CancellationToken cancellationToken = default,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(saveAsync);

        EntryShortcutSyncLease syncLease;
        try
        {
            syncLease = await AcquireSyncLeaseAsync(cancellationToken);
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            return new EntryShortcutTransactionResult(
                EntryShortcutSyncResult.Failed(
                    SyncLeasePath,
                    exception,
                    "The entry shortcut synchronization lease could not be acquired."),
                SavedConfiguration: null,
                SyncResults: []);
        }

        using (syncLease)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stageResult = StageDeletionIntentsUnderLease(
                previous,
                next);
            _testHooks?.AfterDeletionIntentsStaged?.Invoke();
            if (!stageResult.IsSuccess)
            {
                return new EntryShortcutTransactionResult(
                    stageResult,
                    SavedConfiguration: null,
                    SyncResults: []);
            }

            var savedConfiguration =
                await saveAsync(cancellationToken);
            EntryShortcutSyncResult[] syncResults;
            try
            {
                var groupIconResults =
                    await ResolveGroupIconsAsync(
                        savedConfiguration,
                        iconProvider,
                        cancellationToken);
                syncResults = SyncConfigurationUnderLease(
                    previous,
                    savedConfiguration,
                    iconProvider,
                    groupIconResults);
                syncResults =
                    await PruneGeneratedGroupIconsAfterSyncAsync(
                        savedConfiguration,
                        groupIconResults,
                        syncResults,
                        cancellationToken);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                syncResults =
                [
                    EntryShortcutSyncResult.Failed(
                        _startFolderPath ?? "entry-shortcut-sync",
                        exception,
                        "The Start shortcuts could not be synchronized after the settings were saved.")
                ];
            }

            return new EntryShortcutTransactionResult(
                stageResult,
                savedConfiguration,
                syncResults);
        }
    }

    public async Task<EntryShortcutSyncResult[]> ReconcileAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken = default,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        EntryShortcutSyncLease syncLease;
        try
        {
            syncLease = await AcquireSyncLeaseAsync(cancellationToken);
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            return
            [
                EntryShortcutSyncResult.Failed(
                    SyncLeasePath,
                    exception,
                    "The entry shortcut synchronization lease could not be acquired.")
            ];
        }

        using (syncLease)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var groupIconResults =
                await ResolveGroupIconsAsync(
                    configuration,
                    iconProvider,
                    cancellationToken);
            var syncResults = SyncConfigurationUnderLease(
                configuration,
                configuration,
                iconProvider,
                groupIconResults);
            return await PruneGeneratedGroupIconsAfterSyncAsync(
                configuration,
                groupIconResults,
                syncResults,
                cancellationToken);
        }
    }

    public async Task<EntryShortcutReconcileResult> ReconcileLatestAsync(
        Func<CancellationToken, Task<LauncherConfiguration>> loadAsync,
        CancellationToken cancellationToken = default,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(loadAsync);

        EntryShortcutSyncLease syncLease;
        try
        {
            syncLease = await AcquireSyncLeaseAsync(cancellationToken);
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            return new EntryShortcutReconcileResult(
                Configuration: null,
                SyncResults:
                [
                    EntryShortcutSyncResult.Failed(
                        SyncLeasePath,
                        exception,
                        "The entry shortcut synchronization lease could not be acquired.")
                ]);
        }

        using (syncLease)
        {
            LauncherConfiguration configuration;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                configuration =
                    await loadAsync(cancellationToken);
                if (configuration is null)
                {
                    throw new InvalidOperationException(
                        "The latest launcher configuration load returned null.");
                }
            }
            catch (Exception exception)
                when (exception is not OperationCanceledException)
            {
                return new EntryShortcutReconcileResult(
                    Configuration: null,
                    SyncResults:
                    [
                        EntryShortcutSyncResult.Failed(
                            "entry-shortcut-reconcile",
                            exception,
                            "The latest launcher configuration could not be loaded for shortcut reconciliation.")
                    ]);
            }

            EntryShortcutSyncResult[] syncResults;
            try
            {
                var groupIconResults =
                    await ResolveGroupIconsAsync(
                        configuration,
                        iconProvider,
                        cancellationToken);
                syncResults = SyncConfigurationUnderLease(
                    configuration,
                    configuration,
                    iconProvider,
                    groupIconResults);
                syncResults =
                    await PruneGeneratedGroupIconsAfterSyncAsync(
                        configuration,
                        groupIconResults,
                        syncResults,
                        cancellationToken);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                syncResults =
                [
                    EntryShortcutSyncResult.Failed(
                        _startFolderPath ?? "entry-shortcut-sync",
                        exception,
                        "The Start shortcuts could not be reconciled with the latest settings.")
                ];
            }

            return new EntryShortcutReconcileResult(
                configuration,
                syncResults);
        }
    }

    private EntryShortcutSyncResult StageDeletionIntentsUnderLease(
        LauncherConfiguration previous,
        LauncherConfiguration next)
    {
        try
        {
            _testHooks?.BeforeSyncStep?.Invoke();
            var pendingFileNames = _deletionLedger.Load();
            var changed = StageRemovedEntryFileNames(
                pendingFileNames,
                previous,
                next,
                discardCurrentDesiredEntries: false);
            _deletionLedger.Save(pendingFileNames);
            return changed
                ? EntryShortcutSyncResult.Updated(
                    _deletionLedger.ResultPath)
                : EntryShortcutSyncResult.Unchanged(
                    _deletionLedger.ResultPath);
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            return EntryShortcutSyncResult.Failed(
                _deletionLedger.ResultPath,
                exception,
                "Pending entry shortcut deletions could not be safely staged.");
        }
    }

    private async Task<IReadOnlyDictionary<Guid, GroupIconResult>?>
        ResolveGroupIconsAsync(
            LauncherConfiguration configuration,
            Func<AppGroup, string>? synchronousIconProvider,
            CancellationToken cancellationToken)
    {
        if (_groupIconProvider is null
            || synchronousIconProvider is not null)
        {
            return null;
        }

        var results = new Dictionary<Guid, GroupIconResult>();
        foreach (var group in configuration.Groups.OrderBy(
            group => group.SortOrder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            GroupIconResult result;
            try
            {
                var providerResult =
                    await _groupIconProvider
                        .GetOrCreateAsync(
                            group,
                            cancellationToken);
                result = providerResult
                    ?? GroupIconResult.Failed(
                        new InvalidOperationException(
                            "The group icon provider returned no result."));
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                result = GroupIconResult.Failed(exception);
            }

            results[group.Id] = result;
        }

        return results;
    }

    private async Task<EntryShortcutSyncResult[]>
        PruneGeneratedGroupIconsAfterSyncAsync(
            LauncherConfiguration configuration,
            IReadOnlyDictionary<Guid, GroupIconResult>? groupIconResults,
            EntryShortcutSyncResult[] syncResults,
            CancellationToken cancellationToken)
    {
        if (_groupIconProvider is null
            || groupIconResults is null
            || syncResults.Any(result => !result.IsSuccess))
        {
            return syncResults;
        }

        var retainedPaths = new Dictionary<Guid, string?>();
        foreach (var group in configuration.Groups)
        {
            if (!groupIconResults.TryGetValue(
                    group.Id,
                    out var iconResult)
                || !iconResult.IsSuccess
                || string.IsNullOrWhiteSpace(iconResult.Path))
            {
                return syncResults;
            }

            retainedPaths[group.Id] = iconResult.Path;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_deletionLedger.Load().Count != 0)
            {
                return syncResults;
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return
            [
                .. syncResults,
                EntryShortcutSyncResult.Failed(
                    _deletionLedger.ResultPath,
                    exception,
                    "Pending Start shortcut deletions could not be confirmed. Generated group icons were not pruned.")
            ];
        }

        try
        {
            var pruneResult =
                await _groupIconProvider.PruneAsync(
                    retainedPaths,
                    cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (pruneResult?.IsSuccess == true)
            {
                return syncResults;
            }

            var failure = pruneResult?.Error
                ?? new InvalidOperationException(
                    "The group icon provider returned no successful prune result.");
            var safeMessage = pruneResult?.SafeMessage;
            if (string.IsNullOrWhiteSpace(safeMessage))
            {
                safeMessage =
                    "Generated group icon artifacts could not be fully removed. Current Start shortcuts remain valid.";
            }

            return
            [
                .. syncResults,
                EntryShortcutSyncResult.Failed(
                    "generated-group-icons",
                    failure,
                    safeMessage)
            ];
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return
            [
                .. syncResults,
                EntryShortcutSyncResult.Failed(
                    "generated-group-icons",
                    exception,
                    "Generated group icon artifacts could not be fully removed. Current Start shortcuts remain valid.")
            ];
        }
    }

    private EntryShortcutSyncResult[] SyncConfigurationUnderLease(
        LauncherConfiguration previous,
        LauncherConfiguration current,
        Func<AppGroup, string>? iconProvider,
        IReadOnlyDictionary<Guid, GroupIconResult>? groupIconResults = null)
    {
        var results = CleanupAbandonedTransactionFiles();
        results.Add(CreateOrUpdateManager());
        var resultsByGroupId =
            new Dictionary<Guid, EntryShortcutSyncResult>();

        foreach (var group in current.Groups.OrderBy(group => group.SortOrder))
        {
            if (_startFolderPath is null)
            {
                var result = EntryShortcutSyncResult.Failed(
                    group.EntryFileName,
                    new InvalidOperationException(
                        "The roaming application data folder is unavailable."));
                results.Add(result);
                resultsByGroupId[group.Id] = result;
                continue;
            }

            if (EntryFileNamePolicy.IsManagerFileName(group.EntryFileName))
            {
                var result = EntryShortcutSyncResult.RepairRequired(
                    EntryShortcutPaths.GetShortcutPath(
                        _startFolderPath,
                        group.EntryFileName),
                    "The group entry filename is reserved for the Taskbar Groups Manager.");
                results.Add(result);
                resultsByGroupId[group.Id] = result;
                continue;
            }

            string iconPath;
            if (groupIconResults is not null)
            {
                if (!groupIconResults.TryGetValue(
                        group.Id,
                        out var groupIconResult)
                    || !groupIconResult.IsSuccess
                    || string.IsNullOrWhiteSpace(groupIconResult.Path))
                {
                    var safeMessage = groupIconResult?.SafeMessage;
                    if (string.IsNullOrWhiteSpace(safeMessage))
                    {
                        safeMessage =
                            "The group icon could not be generated. The group shortcut was not updated.";
                    }

                    var result = EntryShortcutSyncResult.RepairRequired(
                        EntryShortcutPaths.GetShortcutPath(
                            _startFolderPath,
                            group.EntryFileName),
                        safeMessage,
                        groupIconResult?.Error);
                    results.Add(result);
                    resultsByGroupId[group.Id] = result;
                    continue;
                }

                iconPath = groupIconResult.Path;
            }
            else
            {
                iconPath = iconProvider?.Invoke(group)
                    ?? _iconPath
                    ?? string.Empty;
            }

            _testHooks?.BeforeGroupShortcutSync?.Invoke(
                group,
                iconPath);
            var groupResult = CreateOrUpdate(
                EntryShortcutPaths.GetShortcutPath(
                    _startFolderPath,
                    group.EntryFileName),
                _executablePath ?? string.Empty,
                group,
                iconPath);
            results.Add(groupResult);
            resultsByGroupId[group.Id] = groupResult;
        }

        HashSet<string> pendingFileNames;
        try
        {
            pendingFileNames = _deletionLedger.Load();
            StageRemovedEntryFileNames(
                pendingFileNames,
                previous,
                current,
                discardCurrentDesiredEntries: true,
                resultsByGroupId);
            DiscoverOrphanedManagedShortcuts(
                pendingFileNames,
                current,
                results,
                resultsByGroupId);
            _deletionLedger.Save(pendingFileNames);
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            results.Add(
                EntryShortcutSyncResult.Failed(
                    _deletionLedger.ResultPath,
                    exception,
                    "Pending entry shortcut deletions could not be safely loaded or recorded."));
            return [.. results];
        }

        foreach (var entryFileName in pendingFileNames.OrderBy(
            fileName => fileName,
            StringComparer.Ordinal))
        {
            var result = Delete(entryFileName);
            results.Add(result);
            if (result.Status is EntryShortcutSyncStatus.Unchanged
                or EntryShortcutSyncStatus.Updated)
            {
                pendingFileNames.Remove(entryFileName);
            }
        }

        try
        {
            _deletionLedger.Save(pendingFileNames);
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            results.Add(
                EntryShortcutSyncResult.Failed(
                    _deletionLedger.ResultPath,
                    exception,
                    "Completed entry shortcut deletion retries could not be recorded."));
        }

        return [.. results];
    }

    private void DiscoverOrphanedManagedShortcuts(
        HashSet<string> pendingFileNames,
        LauncherConfiguration current,
        List<EntryShortcutSyncResult> results,
        IReadOnlyDictionary<Guid, EntryShortcutSyncResult> resultsByGroupId)
    {
        if (_startFolderPath is null
            || !Directory.Exists(_startFolderPath))
        {
            return;
        }

        var desiredFileNames = current.Groups
            .Select(group => group.EntryFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentGroupsById = current.Groups
            .GroupBy(group => group.Id)
            .ToDictionary(
                group => group.Key,
                group => group.Last());
        string[] shortcutPaths;
        try
        {
            shortcutPaths = Directory
                .EnumerateFiles(
                    _startFolderPath,
                    "*.lnk",
                    SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            results.Add(
                EntryShortcutSyncResult.Failed(
                    _startFolderPath,
                    exception,
                    "The Start folder could not be checked for orphaned managed shortcuts."));
            return;
        }

        foreach (var shortcutPath in shortcutPaths)
        {
            var fileName = Path.GetFileName(shortcutPath);
            if (EntryFileNamePolicy.IsManagerFileName(fileName)
                || desiredFileNames.Contains(fileName))
            {
                continue;
            }

            EntryShortcutInspection inspection;
            try
            {
                inspection = _testHooks?.InspectShortcutForReconciliation
                    ?.Invoke(shortcutPath)
                    ?? Inspect(shortcutPath);
            }
            catch (Exception exception)
            {
                results.Add(
                    EntryShortcutSyncResult.Failed(
                        shortcutPath,
                        exception,
                        "A possible orphaned Start shortcut could not be inspected."));
                continue;
            }

            var appUserModelId = inspection.AppUserModelId;
            if (appUserModelId?.StartsWith(
                    GroupAumid.Prefix,
                    StringComparison.OrdinalIgnoreCase) != true)
            {
                continue;
            }

            var expectedWorkingDirectory = _executablePath is null
                ? null
                : Path.GetDirectoryName(_executablePath);
            if (!inspection.Exists
                || _executablePath is null
                || expectedWorkingDirectory is null
                || !TryParseGroupAumid(appUserModelId, out var groupId)
                || !EntryFileNamePolicy.IsValidGroupFileName(fileName)
                || !string.Equals(
                    inspection.Arguments,
                    $"--group {groupId:D}",
                    StringComparison.Ordinal)
                || !string.Equals(
                    inspection.TargetPath,
                    _executablePath,
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    inspection.WorkingDirectory,
                    expectedWorkingDirectory,
                    StringComparison.OrdinalIgnoreCase))
            {
                results.Add(
                    EntryShortcutSyncResult.RepairRequired(
                        shortcutPath,
                        "An app-owned group shortcut is ambiguous or does not belong to this installation and was not deleted."));
                continue;
            }

            if (currentGroupsById.ContainsKey(groupId)
                && (!resultsByGroupId.TryGetValue(
                        groupId,
                        out var currentGroupResult)
                    || !currentGroupResult.IsSuccess))
            {
                pendingFileNames.Remove(fileName);
                continue;
            }

            pendingFileNames.Add(fileName);
        }
    }

    private static bool TryParseGroupAumid(
        string appUserModelId,
        out Guid groupId)
    {
        var suffix = appUserModelId[GroupAumid.Prefix.Length..];
        if (!Guid.TryParseExact(suffix, "N", out groupId)
            || groupId == Guid.Empty)
        {
            return false;
        }

        return string.Equals(
            appUserModelId,
            GroupAumid.For(groupId),
            StringComparison.Ordinal);
    }

    public EntryShortcutInspection Inspect(string shortcutPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortcutPath);
        var normalizedPath = Path.GetFullPath(shortcutPath);
        if (!File.Exists(normalizedPath))
        {
            return EntryShortcutInspection.Missing(normalizedPath);
        }

        object? shellLinkObject = null;
        try
        {
            shellLinkObject = NativeMethods.CreateShellLink();
            var shellLink = (NativeMethods.IShellLinkW)shellLinkObject;
            var persistFile = (NativeMethods.IPersistFile)shellLinkObject;
            var propertyStore = (NativeMethods.IPropertyStore)shellLinkObject;
            NativeMethods.ThrowIfFailed(
                persistFile.Load(normalizedPath, StorageModeRead),
                "Loading the Shell Link");

            return new EntryShortcutInspection(
                Exists: true,
                Path: normalizedPath,
                TargetPath: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetPath(
                        buffer,
                        buffer.Capacity,
                        IntPtr.Zero,
                        SlgpRawPath)),
                Arguments: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetArguments(
                        buffer,
                        buffer.Capacity)),
                WorkingDirectory: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetWorkingDirectory(
                        buffer,
                        buffer.Capacity)),
                IconPath: GetIconPath(
                    shellLink,
                    out var iconIndex),
                IconIndex: iconIndex,
                Description: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetDescription(
                        buffer,
                        buffer.Capacity)),
                AppUserModelId: GetAppUserModelId(propertyStore));
        }
        finally
        {
            NativeMethods.ReleaseComObject(shellLinkObject);
        }
    }

    private EntryShortcutSyncResult CreateOrUpdateCore(
        string outputPath,
        string executablePath,
        EntryShortcutDefinition definition,
        string iconPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var normalizedOutputPath = Path.GetFullPath(outputPath);
        var normalizedExecutablePath = NormalizeOptionalPath(executablePath);
        var normalizedIconPath = NormalizeOptionalPath(iconPath);
        string? temporaryPath = null;
        string? rollbackPath = null;

        if (normalizedExecutablePath is null
            || !IsExecutable(normalizedExecutablePath))
        {
            return EntryShortcutSyncResult.RepairRequired(
                normalizedOutputPath,
                "The configured application executable is unavailable.",
                new FileNotFoundException(
                    "The application executable was not found.",
                    normalizedExecutablePath ?? executablePath));
        }

        if (normalizedIconPath is null
            || !IsIcon(normalizedIconPath))
        {
            return EntryShortcutSyncResult.RepairRequired(
                normalizedOutputPath,
                "The configured Start shortcut icon is unavailable.",
                new FileNotFoundException(
                    "The Start shortcut icon was not found.",
                    normalizedIconPath ?? iconPath));
        }

        var expected = new EntryShortcutInspection(
            Exists: true,
            Path: normalizedOutputPath,
            TargetPath: normalizedExecutablePath,
            Arguments: definition.Arguments,
            WorkingDirectory: GetWorkingDirectory(normalizedExecutablePath),
            IconPath: normalizedIconPath,
            IconIndex: 0,
            Description: definition.Description,
            AppUserModelId: definition.AppUserModelId);
        var outputDirectory = Path.GetDirectoryName(normalizedOutputPath)
            ?? throw new ArgumentException(
                "The shortcut output must have a parent directory.",
                nameof(outputPath));

        try
        {
            Directory.CreateDirectory(outputDirectory);
            var recoveryPaths = FindMatchingRecoveryCopies(
                outputDirectory,
                definition);
            var existed = File.Exists(normalizedOutputPath);
            EntryShortcutInspection? currentInspection = null;
            Exception? currentInspectionFailure = null;
            if (existed)
            {
                try
                {
                    currentInspection =
                        Inspect(normalizedOutputPath);
                }
                catch (Exception exception) when (
                    IsKnownShortcutException(exception))
                {
                    currentInspectionFailure = exception;
                }
            }

            if (currentInspection?.Matches(expected) == true)
            {
                var recoveryCleanupFailure =
                    DeleteRollbackCopies(recoveryPaths);
                return recoveryCleanupFailure is null
                    ? EntryShortcutSyncResult.Unchanged(
                        normalizedOutputPath)
                    : EntryShortcutSyncResult.Failed(
                        normalizedOutputPath,
                        recoveryCleanupFailure,
                        "The Start shortcut is valid, but a prior rollback recovery copy could not be removed.");
            }

            if (recoveryPaths.Count > 0)
            {
                var recoveryPath = recoveryPaths[0];
                var recoveryFailure = RestoreRollbackCopy(
                    recoveryPath,
                    normalizedOutputPath);
                if (recoveryFailure is not null)
                {
                    return EntryShortcutSyncResult.Failed(
                        normalizedOutputPath,
                        recoveryFailure,
                        "A preserved Start shortcut rollback copy could not be restored.");
                }

                recoveryPaths.RemoveAt(0);
                existed = true;
                currentInspection = Inspect(normalizedOutputPath);
                currentInspectionFailure = null;
                if (currentInspection.Value.Matches(expected))
                {
                    var recoveryCleanupFailure =
                        DeleteRollbackCopies(recoveryPaths);
                    return recoveryCleanupFailure is null
                        ? EntryShortcutSyncResult.Updated(
                            normalizedOutputPath)
                        : EntryShortcutSyncResult.Failed(
                            normalizedOutputPath,
                            recoveryCleanupFailure,
                            "The Start shortcut was restored, but a prior rollback recovery copy could not be removed.");
                }
            }
            else if (currentInspectionFailure is not null)
            {
                ExceptionDispatchInfo.Capture(
                    currentInspectionFailure).Throw();
                throw currentInspectionFailure;
            }

            temporaryPath = Path.Combine(
                outputDirectory,
                $".entry-shortcut-{Guid.NewGuid():N}.{TemporaryLinkExtension}");
            WriteShortcut(
                temporaryPath,
                normalizedExecutablePath,
                definition,
                normalizedIconPath);
            var temporaryInspection = Inspect(temporaryPath);
            if (!temporaryInspection.Matches(expected with
                {
                    Path = temporaryPath
                }))
            {
                return EntryShortcutSyncResult.RepairRequired(
                    normalizedOutputPath,
                    "Windows created a Start shortcut that did not match the entry contract.");
            }

            if (existed)
            {
                var rollbackCandidatePath = Path.Combine(
                    outputDirectory,
                    $".entry-shortcut-{Guid.NewGuid():N}.{RollbackLinkExtension}");
                try
                {
                    File.Copy(
                        normalizedOutputPath,
                        rollbackCandidatePath);
                    rollbackPath = rollbackCandidatePath;
                }
                catch (Exception exception)
                {
                    var cleanupFailure = DeleteRollbackCopy(
                        rollbackCandidatePath);
                    if (cleanupFailure is not null)
                    {
                        return CreateRollbackCleanupFailureResult(
                            normalizedOutputPath,
                            exception,
                            cleanupFailure);
                    }

                    ExceptionDispatchInfo.Capture(exception).Throw();
                    throw;
                }
            }

            try
            {
                File.Move(
                    temporaryPath,
                    normalizedOutputPath,
                    overwrite: true);
                temporaryPath = null;
            }
            catch (Exception exception)
            {
                var cleanupFailure = DeleteRollbackCopy(rollbackPath);
                if (cleanupFailure is not null)
                {
                    return CreateRollbackCleanupFailureResult(
                        normalizedOutputPath,
                        exception,
                        cleanupFailure);
                }

                rollbackPath = null;
                if (!IsKnownShortcutException(exception))
                {
                    ExceptionDispatchInfo.Capture(exception).Throw();
                    throw;
                }

                return EntryShortcutSyncResult.Failed(
                    normalizedOutputPath,
                    exception);
            }

            try
            {
                _testHooks?.BeforeFinalVerification?.Invoke(
                    normalizedOutputPath);
                if (!Inspect(normalizedOutputPath).Matches(expected))
                {
                    var verificationFailure = new InvalidOperationException(
                        "The installed Start shortcut did not match the entry contract.");
                    var rollbackFailure = RollbackPublishedFile(
                        normalizedOutputPath,
                        existed,
                        rollbackPath);
                    if (rollbackFailure is not null)
                    {
                        return CreateRollbackFailureResult(
                            normalizedOutputPath,
                            verificationFailure,
                            rollbackFailure);
                    }

                    rollbackPath = null;
                    return EntryShortcutSyncResult.RepairRequired(
                        normalizedOutputPath,
                        "The installed Start shortcut did not match the entry contract.",
                        verificationFailure);
                }
            }
            catch (Exception exception)
            {
                var rollbackFailure = RollbackPublishedFile(
                    normalizedOutputPath,
                    existed,
                    rollbackPath);
                if (rollbackFailure is not null)
                {
                    return CreateRollbackFailureResult(
                        normalizedOutputPath,
                        exception,
                        rollbackFailure);
                }

                rollbackPath = null;
                if (!IsKnownShortcutException(exception))
                {
                    ExceptionDispatchInfo.Capture(exception).Throw();
                    throw;
                }

                return EntryShortcutSyncResult.Failed(
                    normalizedOutputPath,
                    exception);
            }

            var rollbackCleanupFailure = DeleteRollbackCopy(rollbackPath);
            if (rollbackCleanupFailure is not null)
            {
                return EntryShortcutSyncResult.Failed(
                    normalizedOutputPath,
                    rollbackCleanupFailure,
                    "The Start shortcut was published, but its rollback copy could not be removed.");
            }

            rollbackPath = null;
            var priorRecoveryCleanupFailure =
                DeleteRollbackCopies(recoveryPaths);
            if (priorRecoveryCleanupFailure is not null)
            {
                return EntryShortcutSyncResult.Failed(
                    normalizedOutputPath,
                    priorRecoveryCleanupFailure,
                    "The Start shortcut was published, but a prior rollback recovery copy could not be removed.");
            }

            return existed
                ? EntryShortcutSyncResult.Updated(normalizedOutputPath)
                : EntryShortcutSyncResult.Created(normalizedOutputPath);
        }
        catch (UnauthorizedAccessException exception)
        {
            return EntryShortcutSyncResult.Failed(
                normalizedOutputPath,
                exception);
        }
        catch (FileNotFoundException exception)
        {
            return EntryShortcutSyncResult.RepairRequired(
                normalizedOutputPath,
                "A required Start shortcut input became unavailable.",
                exception);
        }
        catch (IOException exception)
        {
            return EntryShortcutSyncResult.Failed(
                normalizedOutputPath,
                exception);
        }
        catch (COMException exception)
        {
            return EntryShortcutSyncResult.Failed(
                normalizedOutputPath,
                exception);
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath);
        }
    }

    private Exception? RollbackPublishedFile(
        string outputPath,
        bool hadPreviousOutput,
        string? rollbackPath)
    {
        try
        {
            if (!hadPreviousOutput)
            {
                File.Delete(outputPath);
                return null;
            }

            if (rollbackPath is null)
            {
                throw new IOException(
                    "The previous shortcut rollback copy is unavailable.");
            }

            _testHooks?.BeforeRollbackMove?.Invoke(
                rollbackPath,
                outputPath);
            File.Move(rollbackPath, outputPath, overwrite: true);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private Exception? RestoreRollbackCopy(
        string rollbackPath,
        string outputPath)
    {
        try
        {
            _testHooks?.BeforeRollbackMove?.Invoke(
                rollbackPath,
                outputPath);
            File.Move(rollbackPath, outputPath, overwrite: true);
            if (!File.Exists(outputPath) || File.Exists(rollbackPath))
            {
                throw new IOException(
                    "The Start shortcut rollback recovery copy was not fully restored.");
            }

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private Exception? DeleteRollbackCopy(string? rollbackPath)
    {
        if (rollbackPath is null)
        {
            return null;
        }

        try
        {
            _testHooks?.BeforeRollbackDelete?.Invoke(rollbackPath);
            File.Delete(rollbackPath);
            if (File.Exists(rollbackPath) || Directory.Exists(rollbackPath))
            {
                throw new IOException(
                    "The Start shortcut rollback copy still exists after deletion.");
            }

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private Exception? DeleteRollbackCopies(
        IEnumerable<string> rollbackPaths)
    {
        foreach (var rollbackPath in rollbackPaths)
        {
            var failure = DeleteRollbackCopy(rollbackPath);
            if (failure is not null)
            {
                return failure;
            }
        }

        return null;
    }

    private static EntryShortcutSyncResult CreateRollbackFailureResult(
        string outputPath,
        Exception verificationFailure,
        Exception rollbackFailure)
    {
        return EntryShortcutSyncResult.Failed(
            outputPath,
            new AggregateException(
                "Start shortcut verification and rollback failed.",
                verificationFailure,
                rollbackFailure),
            "Start shortcut verification failed and rollback recovery failed; "
            + "the rollback copy was preserved when available.");
    }

    private static EntryShortcutSyncResult CreateRollbackCleanupFailureResult(
        string outputPath,
        Exception operationFailure,
        Exception cleanupFailure)
    {
        return EntryShortcutSyncResult.Failed(
            outputPath,
            new AggregateException(
                "Start shortcut publication and rollback cleanup failed.",
                operationFailure,
                cleanupFailure),
            "The Start shortcut publication failed and its rollback copy could not be removed.");
    }

    private static bool IsKnownShortcutException(Exception exception)
        => exception is UnauthorizedAccessException
            or FileNotFoundException
            or IOException
            or COMException;

    private static void WriteShortcut(
        string outputPath,
        string executablePath,
        EntryShortcutDefinition definition,
        string iconPath)
    {
        object? shellLinkObject = null;
        try
        {
            shellLinkObject = NativeMethods.CreateShellLink();
            var shellLink = (NativeMethods.IShellLinkW)shellLinkObject;
            var persistFile = (NativeMethods.IPersistFile)shellLinkObject;
            var propertyStore = (NativeMethods.IPropertyStore)shellLinkObject;

            NativeMethods.ThrowIfFailed(
                shellLink.SetPath(executablePath),
                "Setting the Shell Link path");
            NativeMethods.ThrowIfFailed(
                shellLink.SetArguments(definition.Arguments),
                "Setting the Shell Link arguments");
            NativeMethods.ThrowIfFailed(
                shellLink.SetWorkingDirectory(
                    GetWorkingDirectory(executablePath)),
                "Setting the Shell Link working directory");
            NativeMethods.ThrowIfFailed(
                shellLink.SetIconLocation(iconPath, 0),
                "Setting the Shell Link icon");
            NativeMethods.ThrowIfFailed(
                shellLink.SetDescription(definition.Description),
                "Setting the Shell Link description");
            SetAppUserModelId(
                propertyStore,
                definition.AppUserModelId);
            NativeMethods.ThrowIfFailed(
                propertyStore.Commit(),
                "Committing the Shell Link properties");

            if (!File.Exists(executablePath)
                || !File.Exists(iconPath))
            {
                throw new FileNotFoundException(
                    "A Shell Link input became unavailable before save.");
            }

            NativeMethods.ThrowIfFailed(
                persistFile.Save(outputPath, remember: false),
                "Saving the Shell Link");
        }
        finally
        {
            NativeMethods.ReleaseComObject(shellLinkObject);
        }
    }

    private static void SetAppUserModelId(
        NativeMethods.IPropertyStore propertyStore,
        string appUserModelId)
    {
        var propertyKey = NativeMethods.PKEY_AppUserModel_ID;
        var propertyValue =
            NativeMethods.CreateStringPropVariant(appUserModelId);
        try
        {
            NativeMethods.ThrowIfFailed(
                propertyStore.SetValue(
                    ref propertyKey,
                    ref propertyValue),
                "Setting the Shell Link AppUserModelID");
        }
        finally
        {
            NativeMethods.ClearPropVariant(ref propertyValue);
        }
    }

    private static string? GetAppUserModelId(
        NativeMethods.IPropertyStore propertyStore)
    {
        var propertyKey = NativeMethods.PKEY_AppUserModel_ID;
        var propertyValue = new NativeMethods.PROPVARIANT();
        var result = propertyStore.GetValue(
            ref propertyKey,
            out propertyValue);
        try
        {
            if (result == PropertyNotFound)
            {
                return null;
            }

            NativeMethods.ThrowIfFailed(
                result,
                "Reading the Shell Link AppUserModelID");
            return NativeMethods.GetString(propertyValue);
        }
        finally
        {
            NativeMethods.ClearPropVariant(ref propertyValue);
        }
    }

    private static string GetShellLinkText(
        NativeMethods.IShellLinkW shellLink,
        Func<NativeMethods.IShellLinkW, StringBuilder, int> getter)
    {
        var buffer = new StringBuilder(StringBufferCapacity);
        NativeMethods.ThrowIfFailed(
            getter(shellLink, buffer),
            "Reading a Shell Link field");
        return buffer.ToString();
    }

    private static string GetIconPath(
        NativeMethods.IShellLinkW shellLink,
        out int iconIndex)
    {
        var buffer = new StringBuilder(StringBufferCapacity);
        NativeMethods.ThrowIfFailed(
            shellLink.GetIconLocation(
                buffer,
                buffer.Capacity,
                out iconIndex),
            "Reading the Shell Link icon");
        return buffer.ToString();
    }

    private static bool IsExecutable(string path)
    {
        return File.Exists(path)
            && Path.IsPathFullyQualified(path)
            && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIcon(string path)
    {
        return File.Exists(path)
            && Path.IsPathFullyQualified(path)
            && path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetWorkingDirectory(string executablePath)
        => Path.GetDirectoryName(executablePath)
            ?? throw new ArgumentException(
                "The executable must have a parent directory.",
                nameof(executablePath));

    private List<string> FindMatchingRecoveryCopies(
        string outputDirectory,
        EntryShortcutDefinition definition)
    {
        var matchingPaths = new List<string>();
        foreach (var recoveryPath in Directory.EnumerateFiles(
            outputDirectory,
            $".entry-shortcut-*.{RollbackLinkExtension}",
            SearchOption.TopDirectoryOnly))
        {
            try
            {
                var inspection = Inspect(recoveryPath);
                if (inspection.Exists
                    && !string.IsNullOrWhiteSpace(inspection.TargetPath)
                    && !string.IsNullOrWhiteSpace(
                        inspection.WorkingDirectory)
                    && !string.IsNullOrWhiteSpace(inspection.IconPath)
                    && string.Equals(
                        inspection.Arguments,
                        definition.Arguments,
                        StringComparison.Ordinal)
                    && string.Equals(
                        inspection.AppUserModelId,
                        definition.AppUserModelId,
                        StringComparison.Ordinal))
                {
                    matchingPaths.Add(recoveryPath);
                }
            }
            catch (Exception exception) when (
                IsKnownShortcutException(exception))
            {
            }
        }

        return matchingPaths
            .OrderByDescending(
                path => File.GetLastWriteTimeUtc(path))
            .ThenBy(path => path, StringComparer.Ordinal)
            .ToList();
    }

    private EntryShortcutSyncLease AcquireSyncLease()
    {
        _testHooks?.BeforeSyncLeaseAcquire?.Invoke();
        return new EntryShortcutSyncLease(
            _syncLeasePath,
            _testHooks?.SyncLeaseTimeout ?? DefaultSyncLeaseTimeout);
    }

    private Task<EntryShortcutSyncLease> AcquireSyncLeaseAsync(
        CancellationToken cancellationToken)
    {
        _testHooks?.BeforeSyncLeaseAcquire?.Invoke();
        return EntryShortcutSyncLease.AcquireAsync(
            _syncLeasePath,
            _testHooks?.SyncLeaseTimeout ?? DefaultSyncLeaseTimeout,
            cancellationToken);
    }

    private List<EntryShortcutSyncResult> CleanupAbandonedTransactionFiles()
    {
        var results = new List<EntryShortcutSyncResult>();
        if (_startFolderPath is null
            || !Directory.Exists(_startFolderPath))
        {
            return results;
        }

        string[] artifactPaths;
        try
        {
            artifactPaths = Directory
                .EnumerateFileSystemEntries(
                    _startFolderPath,
                    ".entry-shortcut-*.tmp",
                    SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception exception) when (
            EntryShortcutDeletionLedger.IsPersistenceException(exception))
        {
            results.Add(
                EntryShortcutSyncResult.Failed(
                    _startFolderPath,
                    exception,
                    "The Start folder could not be checked for abandoned shortcut transaction files."));
            return results;
        }

        foreach (var artifactPath in artifactPaths)
        {
            try
            {
                _testHooks?.BeforeTransactionArtifactDelete?.Invoke(
                    artifactPath);
                File.Delete(artifactPath);
                if (File.Exists(artifactPath)
                    || Directory.Exists(artifactPath))
                {
                    throw new IOException(
                        "The abandoned Start shortcut transaction file still exists after deletion.");
                }
            }
            catch (Exception exception) when (
                EntryShortcutDeletionLedger.IsPersistenceException(exception))
            {
                results.Add(
                    EntryShortcutSyncResult.Failed(
                        artifactPath,
                        exception,
                        "An abandoned Start shortcut transaction file could not be removed."));
            }
        }

        return results;
    }

    private static bool StageRemovedEntryFileNames(
        HashSet<string> pendingFileNames,
        LauncherConfiguration previous,
        LauncherConfiguration current,
        bool discardCurrentDesiredEntries,
        IReadOnlyDictionary<Guid, EntryShortcutSyncResult>?
            resultsByGroupId = null)
    {
        var before = pendingFileNames.ToHashSet(
            StringComparer.OrdinalIgnoreCase);
        var currentFileNames = current.Groups
            .Select(group => group.EntryFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentGroupsById = current.Groups
            .GroupBy(group => group.Id)
            .ToDictionary(
                group => group.Key,
                group => group.Last());
        if (discardCurrentDesiredEntries)
        {
            pendingFileNames.ExceptWith(currentFileNames);
        }

        foreach (var group in previous.Groups.OrderBy(
            group => group.SortOrder))
        {
            if (currentFileNames.Contains(group.EntryFileName))
            {
                continue;
            }

            if (!EntryFileNamePolicy.IsValidGroupFileName(
                group.EntryFileName))
            {
                throw new InvalidDataException(
                    "A previous group entry filename is not a valid group .lnk name.");
            }

            if (!currentGroupsById.ContainsKey(group.Id)
                || (resultsByGroupId is not null
                    && resultsByGroupId.TryGetValue(
                        group.Id,
                        out var currentGroupResult)
                    && currentGroupResult.IsSuccess))
            {
                pendingFileNames.Add(group.EntryFileName);
            }
            else
            {
                pendingFileNames.Remove(group.EntryFileName);
            }
        }

        return !pendingFileNames.SetEquals(before);
    }

    private static void TryDeleteTemporaryFile(string? temporaryPath)
    {
        if (temporaryPath is null)
        {
            return;
        }

        try
        {
            File.Delete(temporaryPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string? NormalizeOptionalPath(string? path)
        => string.IsNullOrWhiteSpace(path)
            ? null
            : Path.GetFullPath(path);

    private static EntryShortcutDeletionLedger CreateDeletionLedger(
        string? deletionLedgerPath)
        => new(
            NormalizeOptionalPath(
                deletionLedgerPath
                ?? TryGetDefaultDeletionLedgerPath()));

    private static string? CreateSyncLeasePath(string? deletionLedgerPath)
    {
        var normalizedLedgerPath = NormalizeOptionalPath(deletionLedgerPath);
        if (normalizedLedgerPath is not null)
        {
            return Path.Combine(
                Path.GetDirectoryName(normalizedLedgerPath)
                    ?? throw new ArgumentException(
                        "The entry shortcut deletion ledger must have a parent directory.",
                        nameof(deletionLedgerPath)),
                "entry-shortcut-sync.lock");
        }

        return TryGetDefaultSyncLeasePath();
    }

    private static string? TryGetDefaultRuntimeExecutablePath()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(root)
            ? null
            : EntryShortcutPaths.GetDefaultRuntimeExecutablePath(root);
    }

    private static string? TryGetDefaultDeletionLedgerPath()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(root)
            ? null
            : Path.Combine(
                root,
                "GroupsOnTaskbar",
                "entry-shortcut-deletions.json");
    }

    private static string? TryGetDefaultSyncLeasePath()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(root)
            ? null
            : Path.Combine(
                root,
                "GroupsOnTaskbar",
                "entry-shortcut-sync.lock");
    }

    private static string? TryGetDefaultStartFolderPath()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(root)
            ? null
            : EntryShortcutPaths.GetDefaultStartFolderPath(root);
    }

    private readonly record struct EntryShortcutDefinition(
        string Description,
        string Arguments,
        string AppUserModelId);
}

internal sealed class EntryShortcutDeletionLedger
{
    internal const int SchemaVersion = 1;

    private const string SchemaVersionProperty = "schemaVersion";
    private const string EntryFileNamesProperty = "entryFileNames";

    private readonly string? _path;

    public EntryShortcutDeletionLedger(string? path)
    {
        _path = path;
    }

    public string ResultPath
        => _path ?? "entry-shortcut-deletions.json";

    public HashSet<string> Load()
    {
        if (_path is null)
        {
            throw new InvalidOperationException(
                "The local application data folder is unavailable.");
        }

        if (Directory.Exists(_path))
        {
            throw new IOException(
                "The entry shortcut deletion ledger path is a directory.");
        }

        if (!File.Exists(_path))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        return ReadEntryFileNames(_path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public void Save(IEnumerable<string> entryFileNames)
    {
        ArgumentNullException.ThrowIfNull(entryFileNames);
        if (_path is null)
        {
            throw new InvalidOperationException(
                "The local application data folder is unavailable.");
        }

        var validated = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var entryFileName in entryFileNames)
        {
            if (!EntryFileNamePolicy.IsValidGroupFileName(entryFileName))
            {
                throw new InvalidDataException(
                    "The deletion ledger contains an invalid group entry filename.");
            }

            validated.Add(entryFileName);
        }

        var orderedEntryFileNames = validated
            .OrderBy(fileName => fileName, StringComparer.Ordinal)
            .ToArray();
        var directory = Path.GetDirectoryName(_path)
            ?? throw new IOException(
                "The entry shortcut deletion ledger has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            WriteDocument(temporaryPath, orderedEntryFileNames);
            VerifyDocument(temporaryPath, orderedEntryFileNames);
            File.Move(temporaryPath, _path, overwrite: true);
            VerifyDocument(_path, orderedEntryFileNames);
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath);
        }
    }

    public static bool IsPersistenceException(Exception exception)
        => exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or InvalidDataException
            or InvalidOperationException
            or ArgumentException
            or NotSupportedException;

    private static void WriteDocument(
        string path,
        IReadOnlyList<string> entryFileNames)
    {
        using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.WriteThrough);
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteNumber(SchemaVersionProperty, SchemaVersion);
        writer.WriteStartArray(EntryFileNamesProperty);
        foreach (var entryFileName in entryFileNames)
        {
            writer.WriteStringValue(entryFileName);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    private static void VerifyDocument(
        string path,
        IReadOnlyList<string> expectedEntryFileNames)
    {
        var actualEntryFileNames = ReadEntryFileNames(path);
        if (!actualEntryFileNames.SequenceEqual(
            expectedEntryFileNames,
            StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                "The entry shortcut deletion ledger verification failed.");
        }
    }

    private static string[] ReadEntryFileNames(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException(
                "The entry shortcut deletion ledger root must be an object.");
        }

        var schemaVersionFound = false;
        var entryFileNamesFound = false;
        string[]? entryFileNames = null;
        foreach (var property in root.EnumerateObject())
        {
            if (property.NameEquals(SchemaVersionProperty))
            {
                if (schemaVersionFound
                    || !property.Value.TryGetInt32(out var schemaVersion)
                    || schemaVersion != SchemaVersion)
                {
                    throw new InvalidDataException(
                        "The entry shortcut deletion ledger schema version is invalid.");
                }

                schemaVersionFound = true;
                continue;
            }

            if (property.NameEquals(EntryFileNamesProperty))
            {
                if (entryFileNamesFound
                    || property.Value.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException(
                        "The entry shortcut deletion ledger filenames are invalid.");
                }

                entryFileNamesFound = true;
                entryFileNames = ReadEntryFileNameArray(property.Value);
                continue;
            }

            throw new InvalidDataException(
                "The entry shortcut deletion ledger contains an unsupported property.");
        }

        if (!schemaVersionFound || entryFileNames is null)
        {
            throw new InvalidDataException(
                "The entry shortcut deletion ledger is missing a required property.");
        }

        return entryFileNames;
    }

    private static string[] ReadEntryFileNameArray(JsonElement array)
    {
        var entryFileNames = new List<string>();
        var uniqueEntryFileNames = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String
                || element.GetString() is not { } entryFileName
                || !EntryFileNamePolicy.IsValidGroupFileName(entryFileName)
                || !uniqueEntryFileNames.Add(entryFileName))
            {
                throw new InvalidDataException(
                    "The entry shortcut deletion ledger contains an invalid filename.");
            }

            entryFileNames.Add(entryFileName);
        }

        return [.. entryFileNames];
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class EntryShortcutSyncLease : IDisposable
{
    private readonly FileStream _stream;

    public EntryShortcutSyncLease(
        string? path,
        TimeSpan timeout)
        : this(Open(path, timeout))
    {
    }

    private EntryShortcutSyncLease(FileStream stream)
    {
        _stream = stream;
    }

    public static async Task<EntryShortcutSyncLease> AcquireAsync(
        string? path,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Validate(path, timeout);
        var directory = Path.GetDirectoryName(path!)
            ?? throw new IOException(
                "The entry shortcut synchronization lease has no parent directory.");
        Directory.CreateDirectory(directory);
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new EntryShortcutSyncLease(
                    OpenStream(path!));
            }
            catch (IOException exception)
            {
                var remaining = timeout - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw CreateTimeoutException(exception);
                }

                await Task.Delay(
                    TimeSpan.FromMilliseconds(
                        Math.Min(25, Math.Max(1, remaining.TotalMilliseconds))),
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static FileStream Open(
        string? path,
        TimeSpan timeout)
    {
        Validate(path, timeout);
        var directory = Path.GetDirectoryName(path!)
            ?? throw new IOException(
                "The entry shortcut synchronization lease has no parent directory.");
        Directory.CreateDirectory(directory);
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return OpenStream(path!);
            }
            catch (IOException exception)
            {
                var remaining = timeout - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw CreateTimeoutException(exception);
                }

                Thread.Sleep(
                    TimeSpan.FromMilliseconds(
                        Math.Min(25, Math.Max(1, remaining.TotalMilliseconds))));
            }
        }
    }

    private static void Validate(string? path, TimeSpan timeout)
    {
        if (path is null)
        {
            throw new InvalidOperationException(
                "The local application data folder is unavailable.");
        }

        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                "The entry shortcut synchronization timeout must be positive.");
        }
    }

    private static FileStream OpenStream(string path)
        => new(
            path,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            FileOptions.None);

    private static IOException CreateTimeoutException(
        IOException innerException)
        => new(
            "The entry shortcut synchronization lease timed out.",
            innerException);

    public void Dispose()
    {
        _stream.Dispose();
    }
}

internal sealed class EntryShortcutServiceTestHooks
{
    public Action<string>? BeforeFinalVerification { get; init; }

    public Action<string, string>? BeforeRollbackMove { get; init; }

    public Action<string>? BeforeRollbackDelete { get; init; }

    public Action? BeforeSyncStep { get; init; }

    public Action? AfterDeletionIntentsStaged { get; init; }

    public Action? BeforeSyncLeaseAcquire { get; init; }

    public Action<string>? BeforeTransactionArtifactDelete { get; init; }

    public Action<AppGroup, string>? BeforeGroupShortcutSync { get; init; }

    public Func<string, EntryShortcutInspection>?
        InspectShortcutForReconciliation { get; init; }

    public TimeSpan? SyncLeaseTimeout { get; init; }
}

public readonly record struct EntryShortcutInspection(
    bool Exists,
    string Path,
    string? TargetPath,
    string? Arguments,
    string? WorkingDirectory,
    string? IconPath,
    int IconIndex,
    string? Description,
    string? AppUserModelId)
{
    public static EntryShortcutInspection Missing(string path)
        => new(
            Exists: false,
            Path: path,
            TargetPath: null,
            Arguments: null,
            WorkingDirectory: null,
            IconPath: null,
            IconIndex: 0,
            Description: null,
            AppUserModelId: null);

    internal bool Matches(EntryShortcutInspection expected)
    {
        return Exists
            && expected.Exists
            && string.Equals(
                Path,
                expected.Path,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                TargetPath,
                expected.TargetPath,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                Arguments,
                expected.Arguments,
                StringComparison.Ordinal)
            && string.Equals(
                WorkingDirectory,
                expected.WorkingDirectory,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                IconPath,
                expected.IconPath,
                StringComparison.OrdinalIgnoreCase)
            && IconIndex == expected.IconIndex
            && string.Equals(
                Description,
                expected.Description,
                StringComparison.Ordinal)
            && string.Equals(
                AppUserModelId,
                expected.AppUserModelId,
                StringComparison.Ordinal);
    }
}
