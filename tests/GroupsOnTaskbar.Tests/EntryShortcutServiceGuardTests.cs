using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Activation;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

public sealed class EntryShortcutServiceGuardTests
{
    [Fact]
    public void CreateOrUpdate_ReservedGroupNamePreservesManagerSentinel()
    {
        using var files = new TestFiles();
        var managerPath = Path.Combine(
            files.Root,
            EntryShortcutPaths.ManagerFileName);
        var sentinel = WriteSentinel(managerPath);
        var collidingGroup = new AppGroup(
            Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            "Collision",
            0,
            EntryShortcutPaths.ManagerFileName,
            [],
            GroupIconAppearance.Default);
        var service = files.CreateService();
        NativeMethods.ResetShellLinkCreationCount();

        var result = service.CreateOrUpdate(collidingGroup);

        Assert.Equal(EntryShortcutSyncStatus.RepairRequired, result.Status);
        Assert.Contains(
            "reserved",
            result.SafeMessage!,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(sentinel, File.ReadAllBytes(managerPath));
        Assert.Equal(0, NativeMethods.ShellLinkCreationCount);
    }

    [Theory]
    [InlineData("Taskbar Groups Manager.lnk")]
    [InlineData("TASKBAR GROUPS MANAGER.LNK")]
    public void CreateOrUpdate_ReservedOutputLeafPreservesManagerSentinel(
        string outputFileName)
    {
        using var files = new TestFiles();
        var managerPath = Path.Combine(files.Root, outputFileName);
        var sentinel = WriteSentinel(managerPath);
        var group = new AppGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Work",
            0,
            []);
        var service = files.CreateService();
        NativeMethods.ResetShellLinkCreationCount();

        var result = service.CreateOrUpdate(
            managerPath,
            files.ExecutablePath,
            group,
            files.IconPath);

        Assert.Equal(EntryShortcutSyncStatus.RepairRequired, result.Status);
        Assert.Contains(
            "reserved",
            result.SafeMessage!,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(sentinel, File.ReadAllBytes(managerPath));
        Assert.Equal(0, NativeMethods.ShellLinkCreationCount);
    }

    [Fact]
    public void CreateOrUpdateManager_ReservedLeafRemainsEligibleForCom()
    {
        using var files = new TestFiles();
        var managerPath = Path.Combine(
            files.Root,
            EntryShortcutPaths.ManagerFileName);
        var sentinel = WriteSentinel(managerPath);
        var service = files.CreateService();
        NativeMethods.ResetShellLinkCreationCount();

        var result = service.CreateOrUpdateManager(
            managerPath,
            files.ExecutablePath,
            files.IconPath);

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal("COMException", result.ExceptionType);
        Assert.Equal(sentinel, File.ReadAllBytes(managerPath));
        Assert.Equal(1, NativeMethods.ShellLinkCreationCount);
    }

    [Fact]
    public async Task SaveAndSyncAsync_SerializesDifferentServiceInstances()
    {
        using var files = new TestFiles();
        using var staged = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var secondLeaseAttempted = new ManualResetEventSlim();
        var saveEntries = 0;
        var firstService = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                AfterDeletionIntentsStaged = () =>
                {
                    staged.Set();
                    release.Wait();
                }
            });
        var secondService = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                BeforeSyncLeaseAcquire = secondLeaseAttempted.Set
            });
        var first = Task.Run(
            () => firstService.SaveAndSyncAsync(
                LauncherConfiguration.Empty,
                LauncherConfiguration.Empty,
                _ =>
                {
                    Interlocked.Increment(ref saveEntries);
                    return Task.FromResult(
                        LauncherConfiguration.Empty);
                }));

        Assert.True(staged.Wait(TimeSpan.FromSeconds(5)));
        var second = Task.Run(
            () => secondService.SaveAndSyncAsync(
                LauncherConfiguration.Empty,
                LauncherConfiguration.Empty,
                _ =>
                {
                    Interlocked.Increment(ref saveEntries);
                    return Task.FromResult(
                        LauncherConfiguration.Empty);
                }));
        Assert.True(
            secondLeaseAttempted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, Volatile.Read(ref saveEntries));

        release.Set();
        var firstResult = await first;
        var secondResult = await second;

        Assert.True(firstResult.StageResult.IsSuccess);
        Assert.True(secondResult.StageResult.IsSuccess);
        Assert.Equal(2, Volatile.Read(ref saveEntries));
    }

    [Fact]
    public async Task ReconcileAsync_ClearsStagedMissingDeletionOnRestart()
    {
        using var files = new TestFiles();
        var removed = new AppGroup(
            Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            "Removed",
            0,
            []);
        var previous = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [removed]);
        var stagingService = files.CreateService();
        Assert.True(
            stagingService.StageDeletionIntents(
                previous,
                LauncherConfiguration.Empty).IsSuccess);
        var restartedService = files.CreateService();

        var results = await restartedService.ReconcileAsync(
            LauncherConfiguration.Empty);

        Assert.Contains(
            results,
            result => result.Path.EndsWith(
                removed.EntryFileName,
                StringComparison.OrdinalIgnoreCase)
                && result.IsSuccess);
        Assert.Empty(
            new EntryShortcutDeletionLedger(
                files.DeletionLedgerPath).Load());
    }

    [Fact]
    public async Task ReconcileLatestAsync_HoldsLeaseFromLoadThroughSync()
    {
        using var files = new TestFiles();
        using var loadEntered = new ManualResetEventSlim();
        using var releaseLoad = new ManualResetEventSlim();
        using var saveLeaseAttempted = new ManualResetEventSlim();
        var fresh = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    "Fresh",
                    0,
                    [])
            ]);
        var service = files.CreateService();
        var saveService = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                BeforeSyncLeaseAcquire = saveLeaseAttempted.Set
            });
        var saves = 0;
        var reconcile = Task.Run(
            () => service.ReconcileLatestAsync(
                _ =>
                {
                    loadEntered.Set();
                    releaseLoad.Wait();
                    return Task.FromResult(fresh);
                }));

        Assert.True(loadEntered.Wait(TimeSpan.FromSeconds(5)));
        var save = saveService.SaveAndSyncAsync(
            LauncherConfiguration.Empty,
            LauncherConfiguration.Empty,
            _ =>
            {
                Interlocked.Increment(ref saves);
                return Task.FromResult(
                    LauncherConfiguration.Empty);
            });
        Assert.True(
            saveLeaseAttempted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, Volatile.Read(ref saves));

        releaseLoad.Set();
        var reconcileResult = await reconcile;
        var saveResult = await save;

        Assert.Equal(fresh, reconcileResult.Configuration);
        Assert.Contains(
            reconcileResult.SyncResults,
            result => result.Path.EndsWith(
                fresh.Groups[0].EntryFileName,
                StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, Volatile.Read(ref saves));
        Assert.True(saveResult.StageResult.IsSuccess);
    }

    [Fact]
    public async Task SaveAndSyncAsync_UsesGeneratedGroupIconsAfterSave()
    {
        using var files = new TestFiles();
        var first = new AppGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "First",
            0,
            []);
        var second = new AppGroup(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "Second",
            1,
            []);
        var current = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [first, second]);
        var iconPaths = new Dictionary<Guid, string>
        {
            [first.Id] = Path.Combine(files.Root, "first.ico"),
            [second.Id] = Path.Combine(files.Root, "second.ico")
        };
        var saved = false;
        var provider = new FakeGroupIconProvider(
            group =>
            {
                Assert.True(saved);
                return new GroupIconResult(
                    iconPaths[group.Id],
                    "hash",
                    Unchanged: false);
            });
        var capturedIcons = new Dictionary<Guid, string>();
        var service = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                BeforeGroupShortcutSync =
                    (group, iconPath) => capturedIcons[group.Id] = iconPath
            },
            provider);

        var result = await service.SaveAndSyncAsync(
            LauncherConfiguration.Empty,
            current,
            _ =>
            {
                saved = true;
                return Task.FromResult(current);
            });

        Assert.True(result.StageResult.IsSuccess);
        Assert.Equal(current, result.SavedConfiguration);
        Assert.Equal(
            new[] { first.Id, second.Id },
            provider.Calls);
        Assert.Equal(iconPaths.Count, capturedIcons.Count);
        Assert.All(
            iconPaths,
            pair => Assert.Equal(pair.Value, capturedIcons[pair.Key]));
    }

    [Fact]
    public async Task SaveAndSyncAsync_SkipsShortcutForFailedGroupIcon()
    {
        using var files = new TestFiles();
        var failed = new AppGroup(
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            "Failed icon",
            0,
            []);
        var successful = new AppGroup(
            Guid.Parse("44444444-4444-4444-4444-444444444444"),
            "Successful icon",
            1,
            []);
        var current = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [failed, successful]);
        var successfulIconPath = Path.Combine(
            files.Root,
            "successful.ico");
        var provider = new FakeGroupIconProvider(
            group => group.Id == failed.Id
                ? GroupIconResult.Failed(
                    new IOException("simulated icon generation failure"),
                    "The Work icon could not be generated. Repair is required.")
                : new GroupIconResult(
                    successfulIconPath,
                    "hash",
                    Unchanged: false));
        var capturedIcons = new Dictionary<Guid, string>();
        var service = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                BeforeGroupShortcutSync =
                    (group, iconPath) => capturedIcons[group.Id] = iconPath
            },
            provider);
        var result = await service.SaveAndSyncAsync(
            LauncherConfiguration.Empty,
            current,
            _ => Task.FromResult(current));

        var failedShortcutPath = Path.Combine(
            files.Root,
            failed.EntryFileName);
        var repair = Assert.Single(
            result.SyncResults,
            syncResult => syncResult.Path == failedShortcutPath);
        Assert.Equal(
            EntryShortcutSyncStatus.RepairRequired,
            repair.Status);
        Assert.Equal("IOException", repair.ExceptionType);
        Assert.Single(capturedIcons);
        Assert.DoesNotContain(failed.Id, capturedIcons.Keys);
        Assert.Equal(successfulIconPath, capturedIcons[successful.Id]);
        Assert.Empty(provider.PruneCalls);
    }

    [Fact]
    public async Task SaveAndSyncAsync_RenamedGroupIconFailurePreservesOldShortcut()
    {
        using var files = new TestFiles();
        var groupId = Guid.Parse(
            "66666666-6666-6666-6666-666666666666");
        var previousGroup = new AppGroup(
            groupId,
            "Previous name",
            0,
            []);
        var renamedGroup = new AppGroup(
            groupId,
            "Renamed",
            0,
            []);
        Assert.NotEqual(
            previousGroup.EntryFileName,
            renamedGroup.EntryFileName);
        var oldShortcutPath = Path.Combine(
            files.Root,
            previousGroup.EntryFileName);
        var oldBytes = WriteSentinel(oldShortcutPath);
        var previous = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [previousGroup]);
        var current = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [renamedGroup]);
        var provider = new FakeGroupIconProvider(
            _ => GroupIconResult.Failed(
                new IOException("simulated renamed icon failure"),
                "The renamed group icon could not be generated."));
        var service = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                InspectShortcutForReconciliation = path =>
                    new EntryShortcutInspection(
                        Exists: true,
                        Path: path,
                        TargetPath: files.ExecutablePath,
                        Arguments: $"--group {groupId:D}",
                        WorkingDirectory: files.Root,
                        IconPath: files.IconPath,
                        IconIndex: 0,
                        Description: previousGroup.Name,
                        AppUserModelId: GroupAumid.For(groupId))
            },
            provider);

        var staged = service.StageDeletionIntents(
            previous,
            current);
        var result = await service.SaveAndSyncAsync(
            previous,
            current,
            _ => Task.FromResult(current));

        Assert.Equal(
            EntryShortcutSyncStatus.Unchanged,
            staged.Status);
        Assert.True(result.StageResult.IsSuccess);
        var repair = Assert.Single(
            result.SyncResults,
            syncResult => syncResult.Path.EndsWith(
                renamedGroup.EntryFileName,
                StringComparison.OrdinalIgnoreCase));
        Assert.Equal(EntryShortcutSyncStatus.RepairRequired, repair.Status);
        Assert.Equal(oldBytes, File.ReadAllBytes(oldShortcutPath));
        Assert.Empty(
            new EntryShortcutDeletionLedger(
                files.DeletionLedgerPath).Load());
    }

    [Fact]
    public async Task ReconcileLatestAsync_UsesGeneratedGroupIcon()
    {
        using var files = new TestFiles();
        var group = new AppGroup(
            Guid.Parse("55555555-5555-5555-5555-555555555555"),
            "Reconciled",
            0,
            []);
        var configuration = new LauncherConfiguration(
            LauncherConfiguration.CurrentSchemaVersion,
            [group]);
        var iconPath = Path.Combine(files.Root, "reconciled.ico");
        var provider = new FakeGroupIconProvider(
            _ => new GroupIconResult(
                iconPath,
                "hash",
                Unchanged: true));
        var capturedIconPath = string.Empty;
        var service = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                BeforeGroupShortcutSync =
                    (_, resolvedIconPath) =>
                        capturedIconPath = resolvedIconPath
            },
            provider);

        var result = await service.ReconcileLatestAsync(
            _ => Task.FromResult(configuration));

        Assert.Equal(configuration, result.Configuration);
        Assert.Equal(new[] { group.Id }, provider.Calls);
        Assert.Equal(iconPath, capturedIconPath);
    }

    [Fact]
    public async Task ReconcileLatestAsync_LoadFailureReturnsNoConfiguration()
    {
        using var files = new TestFiles();
        var service = files.CreateService();

        var result = await service.ReconcileLatestAsync(
            _ => throw new IOException(
                "simulated latest configuration load failure"));

        Assert.Null(result.Configuration);
        var failure = Assert.Single(result.SyncResults);
        Assert.Equal(EntryShortcutSyncStatus.Failed, failure.Status);
        Assert.Equal("IOException", failure.ExceptionType);
        Assert.Contains(
            "latest launcher configuration",
            failure.SafeMessage!,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SyncConfiguration_RemovesOnlyInspectedManagedOrphans()
    {
        using var files = new TestFiles();
        var groupId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var managedPath = Path.Combine(files.Root, "Managed-Orphan.lnk");
        var unrelatedPath = Path.Combine(files.Root, "Unrelated.lnk");
        File.WriteAllText(managedPath, "managed");
        File.WriteAllText(unrelatedPath, "unrelated");
        var service = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                InspectShortcutForReconciliation = path =>
                    new EntryShortcutInspection(
                        Exists: true,
                        Path: path,
                        TargetPath: files.ExecutablePath,
                        Arguments: $"--group {groupId:D}",
                        WorkingDirectory: files.Root,
                        IconPath: files.IconPath,
                        IconIndex: 0,
                        Description: "Orphan",
                        AppUserModelId: path == managedPath
                            ? GroupAumid.For(groupId)
                            : GroupAumid.Manager)
            });

        var results = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            LauncherConfiguration.Empty);

        Assert.False(File.Exists(managedPath));
        Assert.True(File.Exists(unrelatedPath));
        Assert.Contains(
            results,
            result => result.Path == managedPath
                && result.IsSuccess);
        Assert.Empty(
            new EntryShortcutDeletionLedger(
                files.DeletionLedgerPath).Load());
    }

    [Theory]
    [InlineData("malformed-aumid")]
    [InlineData("wrong-arguments")]
    [InlineData("wrong-target")]
    [InlineData("wrong-working-directory")]
    [InlineData("invalid-filename")]
    public void SyncConfiguration_AmbiguousManagedOrphanRequiresRepairWithoutDeletion(
        string ownershipMismatch)
    {
        using var files = new TestFiles();
        var groupId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var fileName = ownershipMismatch == "invalid-filename"
            ? "CON.lnk"
            : "Managed-Orphan.lnk";
        var shortcutPath = Path.Combine(files.Root, fileName);
        File.WriteAllText(shortcutPath, "managed");
        var service = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                InspectShortcutForReconciliation = path =>
                    new EntryShortcutInspection(
                        Exists: true,
                        Path: path,
                        TargetPath: ownershipMismatch == "wrong-target"
                            ? Path.Combine(files.Root, "Foreign.exe")
                            : files.ExecutablePath,
                        Arguments: ownershipMismatch == "wrong-arguments"
                            ? "--group wrong"
                            : $"--group {groupId:D}",
                        WorkingDirectory: ownershipMismatch == "wrong-working-directory"
                            ? Path.Combine(files.Root, "Elsewhere")
                            : files.Root,
                        IconPath: files.IconPath,
                        IconIndex: 0,
                        Description: "Orphan",
                        AppUserModelId: ownershipMismatch == "malformed-aumid"
                            ? GroupAumid.Prefix + "deadbeef"
                            : GroupAumid.For(groupId))
            });

        var results = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            LauncherConfiguration.Empty);

        Assert.True(File.Exists(shortcutPath));
        Assert.Contains(
            results,
            result => result.Path == shortcutPath
                && result.Status == EntryShortcutSyncStatus.RepairRequired);
        Assert.DoesNotContain(
            results,
            result => result.Path == shortcutPath
                && result.IsSuccess);
        Assert.Empty(
            new EntryShortcutDeletionLedger(
                files.DeletionLedgerPath).Load());
    }

    [Fact]
    public void SyncConfiguration_InspectionFailureIsNonfatal()
    {
        using var files = new TestFiles();
        var suspectPath = Path.Combine(files.Root, "Suspect.lnk");
        var unrelatedPath = Path.Combine(files.Root, "Unrelated.lnk");
        File.WriteAllText(suspectPath, "suspect");
        File.WriteAllText(unrelatedPath, "unrelated");
        var service = files.CreateService(
            new EntryShortcutServiceTestHooks
            {
                InspectShortcutForReconciliation = path =>
                    throw new InvalidOperationException(
                        $"cannot inspect {Path.GetFileName(path)}")
            });

        var results = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            LauncherConfiguration.Empty);

        Assert.True(File.Exists(suspectPath));
        Assert.True(File.Exists(unrelatedPath));
        Assert.Contains(
            results,
            result => result.Path == suspectPath
                && result.Status == EntryShortcutSyncStatus.Failed);
    }

    private static byte[] WriteSentinel(string path)
    {
        byte[] sentinel =
        [
            0x4D,
            0x41,
            0x4E,
            0x41,
            0x47,
            0x45,
            0x52,
            0x00,
            0xFF
        ];
        File.WriteAllBytes(path, sentinel);
        return sentinel;
    }

    private sealed class TestFiles : IDisposable
    {
        public TestFiles()
        {
            Root = Path.Combine(
                AppContext.BaseDirectory,
                "EntryShortcutServiceGuardTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ExecutablePath = Path.Combine(Root, "GroupsOnTaskbar.App.exe");
            IconPath = Path.Combine(Root, "AppIcon.ico");
            File.WriteAllText(ExecutablePath, "test-host");
            File.WriteAllText(IconPath, "test-icon");
            DeletionLedgerPath = Path.Combine(
                Root,
                "State",
                "entry-shortcut-deletions.json");
        }

        public string Root { get; }

        public string ExecutablePath { get; }

        public string IconPath { get; }

        public string DeletionLedgerPath { get; }

        public EntryShortcutService CreateService(
            EntryShortcutServiceTestHooks? testHooks = null,
            IGroupIconProvider? groupIconProvider = null)
            => new(
                ExecutablePath,
                IconPath,
                Root,
                DeletionLedgerPath,
                testHooks,
                groupIconProvider);

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    private sealed class FakeGroupIconProvider(
        Func<AppGroup, GroupIconResult> resolve)
        : IGroupIconProvider
    {
        public List<Guid> Calls { get; } = [];

        public List<IReadOnlyDictionary<Guid, string?>> PruneCalls { get; } = [];

        public Task<GroupIconResult> GetOrCreateAsync(
            AppGroup group,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(group.Id);
            return Task.FromResult(resolve(group));
        }

        public Task<GroupIconPruneResult> PruneAsync(
            IReadOnlyDictionary<Guid, string?> retainedPaths,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PruneCalls.Add(
                retainedPaths.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value));
            return Task.FromResult(
                new GroupIconPruneResult(
                    IsSuccess: true,
                    RemovedPaths: [],
                    Error: null,
                    SafeMessage: null));
        }
    }
}
