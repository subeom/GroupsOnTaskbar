using System.Text.Json;
using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Activation;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class EntryShortcutServiceTests
{
    private static readonly Guid GroupId =
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Fact]
    public void Group_shortcut_round_trips_exact_activation_contract()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var outputPath = Path.Combine(files.Root, group.EntryFileName);
        var service = CreateService(files);

        var result = service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            group,
            files.IconPath);
        var inspected = service.Inspect(outputPath);

        Assert.Equal(EntryShortcutSyncStatus.Created, result.Status);
        Assert.True(result.IsSuccess);
        Assert.True(inspected.Exists);
        Assert.Equal(files.ExecutablePath, inspected.TargetPath);
        Assert.Equal($"--group {group.Id:D}", inspected.Arguments);
        Assert.Equal(GroupAumid.For(group.Id), inspected.AppUserModelId);
        Assert.Equal(files.IconPath, inspected.IconPath);
        Assert.Equal(0, inspected.IconIndex);
        Assert.Equal(files.Root, inspected.WorkingDirectory);
        Assert.Equal(group.Name, inspected.Description);
    }

    [Fact]
    public void Manager_shortcut_round_trips_exact_activation_contract()
    {
        using var files = new TestFiles();
        var outputPath = Path.Combine(
            files.Root,
            EntryShortcutPaths.ManagerFileName);
        var service = CreateService(files);

        var result = service.CreateOrUpdateManager(
            outputPath,
            files.ExecutablePath,
            files.IconPath);
        var inspected = service.Inspect(outputPath);

        Assert.Equal(EntryShortcutSyncStatus.Created, result.Status);
        Assert.Equal(files.ExecutablePath, inspected.TargetPath);
        Assert.Equal("--manager", inspected.Arguments);
        Assert.Equal(GroupAumid.Manager, inspected.AppUserModelId);
        Assert.Equal(files.IconPath, inspected.IconPath);
        Assert.Equal(0, inspected.IconIndex);
        Assert.Equal(files.Root, inspected.WorkingDirectory);
        Assert.Equal("Taskbar Groups Manager", inspected.Description);
    }

    [Fact]
    public void CreateOrUpdate_ReturnsUnchangedAfterExactRoundTrip()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var outputPath = Path.Combine(files.Root, group.EntryFileName);
        var service = CreateService(files);

        var created = service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            group,
            files.IconPath);
        var unchanged = service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            group,
            files.IconPath);

        Assert.Equal(EntryShortcutSyncStatus.Created, created.Status);
        Assert.Equal(EntryShortcutSyncStatus.Unchanged, unchanged.Status);
    }

    [Fact]
    public void CreateOrUpdate_ReplacesWrongExistingShortcutAtomically()
    {
        using var files = new TestFiles();
        var expected = CreateGroup(GroupId, "Work");
        var wrong = CreateGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Wrong");
        var outputPath = Path.Combine(files.Root, expected.EntryFileName);
        var wrongExecutablePath = Path.Combine(files.Root, "Wrong.exe");
        File.WriteAllText(wrongExecutablePath, "wrong-host");
        var service = CreateService(files);

        var initial = service.CreateOrUpdate(
            outputPath,
            wrongExecutablePath,
            wrong,
            files.IconPath);
        var repaired = service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            expected,
            files.IconPath);
        var inspected = service.Inspect(outputPath);

        Assert.Equal(EntryShortcutSyncStatus.Created, initial.Status);
        Assert.Equal(EntryShortcutSyncStatus.Updated, repaired.Status);
        Assert.Equal(files.ExecutablePath, inspected.TargetPath);
        Assert.Equal($"--group {expected.Id:D}", inspected.Arguments);
        Assert.Equal(GroupAumid.For(expected.Id), inspected.AppUserModelId);
        Assert.Empty(Directory.GetFiles(
            files.Root,
            $"*.{EntryShortcutService.TemporaryLinkExtension}"));
        Assert.Empty(Directory.GetFiles(
            files.Root,
            $"*.{EntryShortcutService.RollbackLinkExtension}"));
        Assert.Empty(Directory.GetFiles(
            files.Root,
            ".entry-shortcut-*.lnk"));
    }

    [Fact]
    public void CreateOrUpdate_FinalVerificationFailureRestoresExistingShortcut()
    {
        using var files = new TestFiles();
        var original = CreateGroup(GroupId, "Original");
        var replacement = CreateGroup(GroupId, "Replacement");
        var outputPath = Path.Combine(files.Root, original.EntryFileName);
        var service = CreateService(files);
        Assert.True(service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            original,
            files.IconPath).IsSuccess);
        var originalBytes = File.ReadAllBytes(outputPath);
        var mismatchPath = Path.Combine(files.Root, "mismatch.lnk");
        Assert.True(service.CreateOrUpdate(
            mismatchPath,
            files.ExecutablePath,
            CreateGroup(
                Guid.Parse("22222222-2222-2222-2222-222222222222"),
                "Mismatch"),
            files.IconPath).IsSuccess);
        var mutatingService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeFinalVerification = path => File.Copy(
                    mismatchPath,
                    path,
                    overwrite: true)
            });

        var result = mutatingService.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            replacement,
            files.IconPath);
        var restored = service.Inspect(outputPath);

        Assert.Equal(EntryShortcutSyncStatus.RepairRequired, result.Status);
        Assert.Equal(originalBytes, File.ReadAllBytes(outputPath));
        Assert.Equal(files.ExecutablePath, restored.TargetPath);
        Assert.Equal($"--group {original.Id:D}", restored.Arguments);
        Assert.Equal(GroupAumid.For(original.Id), restored.AppUserModelId);
        Assert.Equal(original.Name, restored.Description);
        Assert.Empty(Directory.GetFiles(
            files.Root,
            $"*.{EntryShortcutService.RollbackLinkExtension}"));
    }

    [Fact]
    public void CreateOrUpdate_FinalVerificationFailureDeletesNewShortcutWithoutOriginal()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var outputPath = Path.Combine(files.Root, group.EntryFileName);
        var service = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeFinalVerification = path =>
                    File.WriteAllText(path, "corrupted after publish")
            });

        var result = service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            group,
            files.IconPath);

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.False(File.Exists(outputPath));
    }

    [Fact]
    public void CreateOrUpdate_RollbackFailureReturnsAggregateAndPreservesCopy()
    {
        using var files = new TestFiles();
        var original = CreateGroup(GroupId, "Original");
        var replacement = CreateGroup(GroupId, "Replacement");
        var outputPath = Path.Combine(files.Root, original.EntryFileName);
        var service = CreateService(files);
        Assert.True(service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            original,
            files.IconPath).IsSuccess);
        var originalBytes = File.ReadAllBytes(outputPath);
        var failingService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeFinalVerification = path =>
                    File.WriteAllText(path, "corrupted after publish"),
                BeforeRollbackMove = (_, _) =>
                    throw new IOException("simulated rollback failure")
            });

        var result = failingService.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            replacement,
            files.IconPath);
        var rollbackPath = Assert.Single(Directory.GetFiles(
            files.Root,
            $"*.{EntryShortcutService.RollbackLinkExtension}"));
        var rollbackInspection = service.Inspect(rollbackPath);

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal("AggregateException", result.ExceptionType);
        Assert.Contains(
            "rollback",
            result.SafeMessage!,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(files.ExecutablePath, rollbackInspection.TargetPath);
        Assert.Equal($"--group {original.Id:D}", rollbackInspection.Arguments);
        Assert.Equal(GroupAumid.For(original.Id), rollbackInspection.AppUserModelId);
        Assert.Equal(original.Name, rollbackInspection.Description);
        Assert.Equal(originalBytes, File.ReadAllBytes(rollbackPath));

        var desiredReplacement = original with
        {
            Name = replacement.Name
        };
        var recovery = CreateService(files);
        var results = recovery.SyncConfiguration(
            LauncherConfiguration.Empty,
            Configuration(desiredReplacement));
        var repairedInspection = recovery.Inspect(outputPath);

        Assert.All(results, item => Assert.True(item.IsSuccess));
        Assert.Equal(replacement.Name, repairedInspection.Description);
        Assert.False(File.Exists(rollbackPath));
    }

    [Fact]
    public void CreateOrUpdate_RollbackCleanupFailureReturnsFailedAndPreservesCopy()
    {
        using var files = new TestFiles();
        var original = CreateGroup(GroupId, "Original");
        var replacement = CreateGroup(GroupId, "Replacement");
        var outputPath = Path.Combine(files.Root, original.EntryFileName);
        var service = CreateService(files);
        Assert.True(service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            original,
            files.IconPath).IsSuccess);
        var originalBytes = File.ReadAllBytes(outputPath);
        var failingService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeRollbackDelete = _ =>
                    throw new IOException("simulated rollback cleanup failure")
            });

        var result = failingService.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            replacement,
            files.IconPath);
        var rollbackPath = Assert.Single(Directory.GetFiles(
            files.Root,
            $"*.{EntryShortcutService.RollbackLinkExtension}"));

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal("IOException", result.ExceptionType);
        Assert.Contains(
            "rollback",
            result.SafeMessage!,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalBytes, File.ReadAllBytes(rollbackPath));
        Assert.Equal(
            replacement.Name,
            service.Inspect(outputPath).Description);

        var reconciled = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            Configuration(original with { Name = replacement.Name }));

        Assert.All(reconciled, result => Assert.True(result.IsSuccess));
        Assert.False(File.Exists(rollbackPath));
    }

    [Fact]
    public void CreateOrUpdate_MissingExecutableOrIconRequiresRepair()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var outputPath = Path.Combine(files.Root, group.EntryFileName);
        var service = CreateService(files);

        var missingExecutable = service.CreateOrUpdate(
            outputPath,
            Path.Combine(files.Root, "Missing.exe"),
            group,
            files.IconPath);
        var missingIcon = service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            group,
            Path.Combine(files.Root, "Missing.ico"));

        Assert.Equal(
            EntryShortcutSyncStatus.RepairRequired,
            missingExecutable.Status);
        Assert.Equal(
            "FileNotFoundException",
            missingExecutable.ExceptionType);
        Assert.Equal(
            EntryShortcutSyncStatus.RepairRequired,
            missingIcon.Status);
        Assert.Equal(
            "FileNotFoundException",
            missingIcon.ExceptionType);
        Assert.False(File.Exists(outputPath));
    }

    [Fact]
    public void CreateOrUpdate_InaccessibleOutputReturnsFailed()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var blockedDirectory = Path.Combine(files.Root, "blocked");
        File.WriteAllText(blockedDirectory, "not a directory");
        var outputPath = Path.Combine(blockedDirectory, group.EntryFileName);
        var service = CreateService(files);

        var result = service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            group,
            files.IconPath);

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal("IOException", result.ExceptionType);
        Assert.NotNull(result.SafeMessage);
        Assert.False(File.Exists(outputPath));
    }

    [Fact]
    public void CreateOrUpdate_FailedInspectionLeavesExistingFileUntouched()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var outputPath = Path.Combine(files.Root, group.EntryFileName);
        var service = CreateService(files);
        Assert.True(service.CreateOrUpdate(
            outputPath,
            files.ExecutablePath,
            group,
            files.IconPath).IsSuccess);
        var originalBytes = File.ReadAllBytes(outputPath);
        EntryShortcutSyncResult result;

        using (var exclusiveRead = new FileStream(
            outputPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.None))
        {
            result = service.CreateOrUpdate(
                outputPath,
                files.ExecutablePath,
                group,
                files.IconPath);
        }

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal(originalBytes, File.ReadAllBytes(outputPath));
        Assert.Empty(Directory.GetFiles(
            files.Root,
            $"*.{EntryShortcutService.TemporaryLinkExtension}"));
    }

    [Fact]
    public void Constructor_DoesNotCreateStartFolderUntilSynchronization()
    {
        using var files = new TestFiles();
        var startFolder = Path.Combine(files.Root, "Start", "Taskbar Groups");
        var service = new EntryShortcutService(
            files.ExecutablePath,
            files.IconPath,
            startFolder);

        Assert.False(Directory.Exists(startFolder));

        var result = service.CreateOrUpdate(
            CreateGroup(GroupId, "Work"));

        Assert.True(result.IsSuccess);
        Assert.True(Directory.Exists(startFolder));
    }

    [Fact]
    public void Constructor_UsesInstalledRuntimeExecutableByDefault()
    {
        using var files = new TestFiles();
        var service = new EntryShortcutService(
            iconPath: files.IconPath,
            startFolderPath: files.Root);

        Assert.Equal(
            EntryShortcutPaths.GetDefaultRuntimeExecutablePath(),
            service.ExecutablePath);
        Assert.NotEqual(Environment.ProcessPath, service.ExecutablePath);
    }

    [Fact]
    public void Constructor_UsesLocalApplicationDataDeletionLedgerByDefault()
    {
        using var files = new TestFiles();
        var service = new EntryShortcutService(
            files.ExecutablePath,
            files.IconPath,
            files.Root);

        Assert.Equal(
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "GroupsOnTaskbar",
                "entry-shortcut-deletions.json"),
            service.DeletionLedgerPath);
    }

    [Fact]
    public void Constructor_UsesLocalApplicationDataSyncLeaseByDefault()
    {
        using var files = new TestFiles();
        var service = new EntryShortcutService(
            files.ExecutablePath,
            files.IconPath,
            files.Root);

        Assert.Equal(
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "GroupsOnTaskbar",
                "entry-shortcut-sync.lock"),
            service.SyncLeasePath);
    }

    [Fact]
    public void DeletionLedger_RoundTripsExactValidatedFileNames()
    {
        using var files = new TestFiles();
        var ledger = new EntryShortcutDeletionLedger(
            files.DeletionLedgerPath);
        var fileName = CreateGroup(GroupId, "Work").EntryFileName;

        ledger.Save([fileName]);

        Assert.Equal(new[] { fileName }, ledger.Load());
        Assert.Equal(new[] { fileName }, ReadLedgerEntryFileNames(files));
    }

    [Theory]
    [InlineData("../outside.lnk")]
    [InlineData("Taskbar Groups Manager.lnk")]
    [InlineData("invalid-name.txt")]
    public void DeletionLedger_RejectsTamperedFileNames(
        string tamperedEntryFileName)
    {
        using var files = new TestFiles();
        Directory.CreateDirectory(
            Path.GetDirectoryName(files.DeletionLedgerPath)!);
        File.WriteAllText(
            files.DeletionLedgerPath,
            JsonSerializer.Serialize(
                new
                {
                    schemaVersion = EntryShortcutDeletionLedger.SchemaVersion,
                    entryFileNames = new[] { tamperedEntryFileName }
                }));
        var ledger = new EntryShortcutDeletionLedger(
            files.DeletionLedgerPath);

        Assert.Throws<InvalidDataException>(ledger.Load);
    }

    [Fact]
    public void StageDeletionIntents_UnionsExactRemovedNamesDurably()
    {
        using var files = new TestFiles();
        var pending = CreateGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Pending");
        var removed = CreateGroup(GroupId, "Removed");
        var retained = CreateGroup(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "Retained");
        new EntryShortcutDeletionLedger(files.DeletionLedgerPath)
            .Save([pending.EntryFileName]);
        var service = CreateService(files);

        var result = service.StageDeletionIntents(
            Configuration(removed, retained),
            Configuration(retained));

        Assert.Equal(EntryShortcutSyncStatus.Updated, result.Status);
        Assert.Equal(
            new[]
            {
                pending.EntryFileName,
                removed.EntryFileName
            }.Order(StringComparer.Ordinal),
            ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void StageDeletionIntents_DoesNotClearPendingIntentBeforeConfigSave()
    {
        using var files = new TestFiles();
        var pending = CreateGroup(GroupId, "Pending");
        new EntryShortcutDeletionLedger(files.DeletionLedgerPath)
            .Save([pending.EntryFileName]);
        var service = CreateService(files);

        var result = service.StageDeletionIntents(
            LauncherConfiguration.Empty,
            Configuration(pending));

        Assert.Equal(EntryShortcutSyncStatus.Unchanged, result.Status);
        Assert.Equal(
            [pending.EntryFileName],
            ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void StageDeletionIntents_DoesNotStageRenameBeforeReplacement()
    {
        using var files = new TestFiles();
        var previousGroup = CreateGroup(GroupId, "Previous name");
        var renamedGroup = CreateGroup(GroupId, "Renamed");
        Assert.NotEqual(
            previousGroup.EntryFileName,
            renamedGroup.EntryFileName);
        var service = CreateService(files);

        var result = service.StageDeletionIntents(
            Configuration(previousGroup),
            Configuration(renamedGroup));

        Assert.Equal(EntryShortcutSyncStatus.Unchanged, result.Status);
        Assert.Empty(ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void StageDeletionIntents_NeverStagesManagerFilename()
    {
        using var files = new TestFiles();
        var managerCollision = new AppGroup(
            GroupId,
            "Manager",
            0,
            EntryShortcutPaths.ManagerFileName,
            [],
            GroupIconAppearance.Default);
        var service = CreateService(files);

        var result = service.StageDeletionIntents(
            Configuration(managerCollision),
            LauncherConfiguration.Empty);

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal("InvalidDataException", result.ExceptionType);
        Assert.False(File.Exists(files.DeletionLedgerPath));
    }

    [Fact]
    public async Task SaveAndSyncAsync_PrunesGeneratedIconsWithAllActivePaths()
    {
        using var files = new TestFiles();
        var first = CreateGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "First");
        var second = CreateGroup(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "Second");
        var current = Configuration(first, second);
        var firstIconPath = Path.Combine(
            files.Root,
            $"group-{first.Id:N}-11111111.ico");
        var secondIconPath = Path.Combine(
            files.Root,
            $"group-{second.Id:N}-22222222.ico");
        File.Copy(files.IconPath, firstIconPath);
        File.Copy(files.IconPath, secondIconPath);
        var iconPaths = new Dictionary<Guid, string>
        {
            [first.Id] = firstIconPath,
            [second.Id] = secondIconPath
        };
        var provider = new FakeGroupIconProvider(
            group => new GroupIconResult(
                iconPaths[group.Id],
                "hash",
                Unchanged: false));
        var service = CreateService(
            files,
            groupIconProvider: provider);

        var result = await service.SaveAndSyncAsync(
            LauncherConfiguration.Empty,
            current,
            _ => Task.FromResult(current));

        Assert.Equal(current, result.SavedConfiguration);
        Assert.All(result.SyncResults, item => Assert.True(item.IsSuccess));
        var retainedPaths = Assert.Single(provider.PruneCalls);
        Assert.Equal(2, retainedPaths.Count);
        Assert.Equal(firstIconPath, retainedPaths[first.Id]);
        Assert.Equal(secondIconPath, retainedPaths[second.Id]);
        Assert.Empty(
            ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public async Task SaveAndSyncAsync_ManagerFailureDoesNotPruneIcons()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var managerPath = Path.Combine(
            files.Root,
            EntryShortcutPaths.ManagerFileName);
        Directory.CreateDirectory(managerPath);
        var provider = new FakeGroupIconProvider(
            _ => new GroupIconResult(
                files.IconPath,
                "hash",
                Unchanged: false));
        var service = CreateService(
            files,
            groupIconProvider: provider);

        var result = await service.SaveAndSyncAsync(
            LauncherConfiguration.Empty,
            Configuration(group),
            _ => Task.FromResult(Configuration(group)));

        Assert.Contains(
            result.SyncResults,
            item => item.Path == managerPath && !item.IsSuccess);
        Assert.Contains(
            result.SyncResults,
            item => item.Path.EndsWith(
                group.EntryFileName,
                StringComparison.OrdinalIgnoreCase)
                && item.IsSuccess);
        Assert.Empty(provider.PruneCalls);
    }

    [Fact]
    public async Task SaveAndSyncAsync_PruneFailureReturnsSavedRepairResult()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var current = Configuration(group);
        var provider = new FakeGroupIconProvider(
            _ => new GroupIconResult(
                files.IconPath,
                "hash",
                Unchanged: false),
            new GroupIconPruneResult(
                IsSuccess: false,
                RemovedPaths: [],
                Error: new IOException(
                    "simulated generated icon cleanup failure"),
                SafeMessage:
                    "Generated group icons could not be cleaned up. "
                    + "The Start shortcuts remain valid."));
        var service = CreateService(
            files,
            groupIconProvider: provider);

        var result = await service.SaveAndSyncAsync(
            LauncherConfiguration.Empty,
            current,
            _ => Task.FromResult(current));

        Assert.Equal(current, result.SavedConfiguration);
        Assert.True(
            File.Exists(Path.Combine(files.Root, group.EntryFileName)));
        var failure = Assert.Single(
            result.SyncResults,
            item => item.Status == EntryShortcutSyncStatus.Failed);
        Assert.Equal("IOException", failure.ExceptionType);
        Assert.Equal(
            "Generated group icons could not be cleaned up. "
            + "The Start shortcuts remain valid.",
            failure.SafeMessage);
        Assert.Single(provider.PruneCalls);
    }

    [Fact]
    public async Task SaveAndSyncAsync_RenamedGroupIconFailurePreservesOldShortcut()
    {
        using var files = new TestFiles();
        var previousGroup = CreateGroup(GroupId, "Previous name");
        var renamedGroup = CreateGroup(GroupId, "Renamed");
        Assert.NotEqual(
            previousGroup.EntryFileName,
            renamedGroup.EntryFileName);
        var previous = Configuration(previousGroup);
        var current = Configuration(renamedGroup);
        var initialService = CreateService(files);
        Assert.All(
            initialService.SyncConfiguration(
                LauncherConfiguration.Empty,
                previous),
            result => Assert.True(result.IsSuccess));
        var oldShortcutPath = Path.Combine(
            files.Root,
            previousGroup.EntryFileName);
        var oldBytes = File.ReadAllBytes(oldShortcutPath);
        var provider = new FakeGroupIconProvider(
            _ => GroupIconResult.Failed(
                new IOException("simulated renamed icon failure"),
                "The renamed group icon could not be generated."));
        var service = CreateService(
            files,
            groupIconProvider: provider);

        var result = await service.SaveAndSyncAsync(
            previous,
            current,
            _ => Task.FromResult(current));

        var repair = Assert.Single(
            result.SyncResults,
            syncResult => syncResult.Path.EndsWith(
                renamedGroup.EntryFileName,
                StringComparison.OrdinalIgnoreCase));
        Assert.Equal(EntryShortcutSyncStatus.RepairRequired, repair.Status);
        Assert.Equal(oldBytes, File.ReadAllBytes(oldShortcutPath));
        Assert.Empty(ReadLedgerEntryFileNames(files));
        Assert.Empty(provider.PruneCalls);
    }

    [Fact]
    public async Task SaveAndSyncAsync_RenamedGroupSuccessDeletesOldShortcut()
    {
        using var files = new TestFiles();
        var previousGroup = CreateGroup(GroupId, "Previous name");
        var renamedGroup = CreateGroup(GroupId, "Renamed");
        Assert.NotEqual(
            previousGroup.EntryFileName,
            renamedGroup.EntryFileName);
        var previous = Configuration(previousGroup);
        var current = Configuration(renamedGroup);
        var initialService = CreateService(files);
        Assert.All(
            initialService.SyncConfiguration(
                LauncherConfiguration.Empty,
                previous),
            result => Assert.True(result.IsSuccess));
        var oldShortcutPath = Path.Combine(
            files.Root,
            previousGroup.EntryFileName);
        var provider = new FakeGroupIconProvider(
            _ => new GroupIconResult(
                files.IconPath,
                "hash",
                Unchanged: false));
        var service = CreateService(
            files,
            groupIconProvider: provider);

        var result = await service.SaveAndSyncAsync(
            previous,
            current,
            _ => Task.FromResult(current));

        Assert.True(
            File.Exists(Path.Combine(
                files.Root,
                renamedGroup.EntryFileName)));
        Assert.False(File.Exists(oldShortcutPath));
        Assert.Contains(
            result.SyncResults,
            syncResult => syncResult.Path == oldShortcutPath
                && syncResult.Status == EntryShortcutSyncStatus.Updated);
        Assert.All(
            result.SyncResults,
            syncResult => Assert.True(syncResult.IsSuccess));
        Assert.Empty(ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void StageDeletionIntents_LoadOrSaveFailureReturnsTypedFailure()
    {
        using var files = new TestFiles();
        var removed = CreateGroup(GroupId, "Removed");
        Directory.CreateDirectory(files.DeletionLedgerPath);
        var service = CreateService(files);

        var result = service.StageDeletionIntents(
            Configuration(removed),
            LauncherConfiguration.Empty);

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal("IOException", result.ExceptionType);
    }

    [Fact]
    public async Task StageDeletionIntents_UsesExclusiveFileLease()
    {
        using var files = new TestFiles();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var removed = CreateGroup(GroupId, "Removed");
        var firstService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeSyncStep = () =>
                {
                    entered.Set();
                    release.Wait();
                }
            });
        var secondService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                SyncLeaseTimeout = TimeSpan.FromMilliseconds(100)
            });
        var first = Task.Run(
            () => firstService.StageDeletionIntents(
                Configuration(removed),
                LauncherConfiguration.Empty));

        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));

            var second = secondService.StageDeletionIntents(
                LauncherConfiguration.Empty,
                LauncherConfiguration.Empty);

            Assert.Equal(EntryShortcutSyncStatus.Failed, second.Status);
            Assert.Equal("IOException", second.ExceptionType);
            Assert.Equal(firstService.SyncLeasePath, second.Path);
        }
        finally
        {
            release.Set();
            Assert.True((await first).IsSuccess);
        }
    }

    [Fact]
    public async Task SaveAndSyncAsync_HoldsLeaseAcrossStageSaveAndSync()
    {
        using var files = new TestFiles();
        using var staged = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var secondLeaseAttempted = new ManualResetEventSlim();
        var firstSaveEntered = 0;
        var secondSaveEntered = 0;
        var firstService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                SyncLeaseTimeout = TimeSpan.FromSeconds(5),
                AfterDeletionIntentsStaged = () =>
                {
                    staged.Set();
                    release.Wait();
                }
            });
        var secondService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeSyncLeaseAcquire = secondLeaseAttempted.Set,
                SyncLeaseTimeout = TimeSpan.FromSeconds(5)
            });
        var firstTransaction = Task.Run(
            () => firstService.SaveAndSyncAsync(
                LauncherConfiguration.Empty,
                LauncherConfiguration.Empty,
                _ =>
                {
                    Interlocked.Increment(ref firstSaveEntered);
                    return Task.FromResult(
                        LauncherConfiguration.Empty);
                }));

        Assert.True(staged.Wait(TimeSpan.FromSeconds(5)));
        var secondTransaction = Task.Run(
            () => secondService.SaveAndSyncAsync(
                LauncherConfiguration.Empty,
                LauncherConfiguration.Empty,
                _ =>
                {
                    Interlocked.Increment(ref secondSaveEntered);
                    return Task.FromResult(
                        LauncherConfiguration.Empty);
                }));
        Assert.True(
            secondLeaseAttempted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, Volatile.Read(ref firstSaveEntered));
        Assert.Equal(0, Volatile.Read(ref secondSaveEntered));

        release.Set();
        var first = await firstTransaction;
        var second = await secondTransaction;

        Assert.NotNull(first.SavedConfiguration);
        Assert.NotNull(second.SavedConfiguration);
        Assert.True(first.StageResult.IsSuccess);
        Assert.True(second.StageResult.IsSuccess);
        Assert.Equal(1, Volatile.Read(ref firstSaveEntered));
        Assert.Equal(1, Volatile.Read(ref secondSaveEntered));
    }

    [Fact]
    public async Task ReconcileAsync_ReplaysPendingDeletionOnRestart()
    {
        using var files = new TestFiles();
        var removed = CreateGroup(GroupId, "Removed");
        var previous = Configuration(removed);
        var initialService = CreateService(files);
        Assert.All(
            initialService.SyncConfiguration(
                LauncherConfiguration.Empty,
                previous),
            result => Assert.True(result.IsSuccess));
        var shortcutPath = Path.Combine(
            files.Root,
            removed.EntryFileName);
        Assert.True(
            initialService.StageDeletionIntents(
                previous,
                LauncherConfiguration.Empty).IsSuccess);
        var provider = new FakeGroupIconProvider(
            _ => throw new InvalidOperationException(
                "No active groups should resolve an icon."));
        var restartedService = CreateService(
            files,
            groupIconProvider: provider);

        var results = await restartedService.ReconcileAsync(
            LauncherConfiguration.Empty);

        Assert.True(
            Assert.Single(
                results,
                result => result.Path == shortcutPath).IsSuccess);
        Assert.False(File.Exists(shortcutPath));
        Assert.Empty(ReadLedgerEntryFileNames(files));
        var retainedPaths = Assert.Single(provider.PruneCalls);
        Assert.Empty(retainedPaths);
    }

    [Fact]
    public async Task ReconcileLatestAsync_HoldsLeaseWhileLoadingFreshConfiguration()
    {
        using var files = new TestFiles();
        using var loadEntered = new ManualResetEventSlim();
        using var releaseLoad = new ManualResetEventSlim();
        using var saveLeaseAttempted = new ManualResetEventSlim();
        var fresh = Configuration(CreateGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Fresh"));
        var provider = new FakeGroupIconProvider(
            _ => new GroupIconResult(
                files.IconPath,
                "hash",
                Unchanged: true));
        var reconciler = CreateService(
            files,
            groupIconProvider: provider);
        var saver = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeSyncLeaseAcquire = saveLeaseAttempted.Set,
                SyncLeaseTimeout = TimeSpan.FromSeconds(5)
            });
        var saves = 0;
        var reconcile = Task.Run(
            () => reconciler.ReconcileLatestAsync(
                _ =>
                {
                    loadEntered.Set();
                    releaseLoad.Wait();
                    return Task.FromResult(fresh);
                }));

        Assert.True(loadEntered.Wait(TimeSpan.FromSeconds(5)));
        var save = saver.SaveAndSyncAsync(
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
        Assert.All(
            reconcileResult.SyncResults,
            result => Assert.True(result.IsSuccess));
        Assert.Contains(
            reconcileResult.SyncResults,
            result => result.Path.EndsWith(
                fresh.Groups[0].EntryFileName,
                StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, Volatile.Read(ref saves));
        Assert.True(saveResult.StageResult.IsSuccess);
        var retainedPaths = Assert.Single(provider.PruneCalls);
        Assert.Equal(files.IconPath, retainedPaths[fresh.Groups[0].Id]);
    }

    [Fact]
    public void SyncConfiguration_DeletesOrphanedManagedShortcut()
    {
        using var files = new TestFiles();
        var orphan = CreateGroup(GroupId, "Orphan");
        var orphanPath = Path.Combine(files.Root, orphan.EntryFileName);
        var service = CreateService(files);
        Assert.True(
            service.CreateOrUpdate(
                orphanPath,
                files.ExecutablePath,
                orphan,
                files.IconPath).IsSuccess);

        var results = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            LauncherConfiguration.Empty);

        Assert.Contains(
            results,
            result => result.Path == orphanPath
                && result.IsSuccess);
        Assert.False(File.Exists(orphanPath));
        Assert.Empty(ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void MissingStartEnvironmentReturnsTypedFailureAtSynchronization()
    {
        using var files = new TestFiles();
        var service = new EntryShortcutService(
            files.ExecutablePath,
            files.IconPath,
            " ",
            files.DeletionLedgerPath,
            testHooks: null);
        var group = CreateGroup(GroupId, "Work");

        var results = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            Configuration(group));

        Assert.Equal(2, results.Length);
        Assert.All(
            results,
            result => Assert.Equal(
                EntryShortcutSyncStatus.Failed,
                result.Status));
    }

    [Fact]
    public void Delete_UsesExactRegisteredStartPathAndRejectsTraversal()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var service = CreateService(files);
        var created = service.CreateOrUpdate(group);

        var deleted = service.Delete(group.EntryFileName);
        var missing = service.Delete(group.EntryFileName);

        Assert.Equal(EntryShortcutSyncStatus.Created, created.Status);
        Assert.Equal(EntryShortcutSyncStatus.Updated, deleted.Status);
        Assert.Equal(EntryShortcutSyncStatus.Unchanged, missing.Status);
        Assert.False(File.Exists(created.Path));
        Assert.Throws<ArgumentException>(
            () => service.Delete(@"..\outside.lnk"));
    }

    [Fact]
    public void Delete_WhenShortcutPathIsDirectory_ReturnsFailed()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var outputPath = Path.Combine(files.Root, group.EntryFileName);
        Directory.CreateDirectory(outputPath);
        var service = CreateService(files);

        var result = service.Delete(group.EntryFileName);

        Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
        Assert.Equal("IOException", result.ExceptionType);
        Assert.True(Directory.Exists(outputPath));
    }

    [Fact]
    public void Delete_WhenShortcutIsReadOnlySurfacesPermissionFailure()
    {
        using var files = new TestFiles();
        var group = CreateGroup(GroupId, "Work");
        var outputPath = Path.Combine(files.Root, group.EntryFileName);
        File.WriteAllText(outputPath, "read-only shortcut");
        File.SetAttributes(outputPath, FileAttributes.ReadOnly);
        var service = CreateService(files);

        try
        {
            var result = service.Delete(group.EntryFileName);

            Assert.Equal(EntryShortcutSyncStatus.Failed, result.Status);
            Assert.Equal("UnauthorizedAccessException", result.ExceptionType);
            Assert.True(File.Exists(outputPath));
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.SetAttributes(outputPath, FileAttributes.Normal);
            }
        }
    }

    [Fact]
    public void SyncConfiguration_UpdatesManagerGroupsAndExactDeletedEntry()
    {
        using var files = new TestFiles();
        var removed = CreateGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Removed");
        var retained = CreateGroup(GroupId, "Work");
        var previous = Configuration(removed, retained);
        var current = Configuration(retained);
        var service = CreateService(files);
        var initial = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            previous);

        var synchronized = service.SyncConfiguration(previous, current);

        Assert.All(initial, result => Assert.True(result.IsSuccess));
        Assert.Equal(3, synchronized.Length);
        Assert.All(synchronized, result => Assert.True(result.IsSuccess));
        Assert.False(File.Exists(
            Path.Combine(files.Root, removed.EntryFileName)));
        Assert.True(File.Exists(
            Path.Combine(files.Root, retained.EntryFileName)));
        Assert.True(File.Exists(
            Path.Combine(files.Root, EntryShortcutPaths.ManagerFileName)));
        Assert.Equal(
            EntryShortcutSyncStatus.Updated,
            Assert.Single(
                synchronized,
                result => result.Path == Path.Combine(
                    files.Root,
                    removed.EntryFileName)).Status);
        Assert.Empty(ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void SyncConfiguration_CleansAbandonedTransactionFiles()
    {
        using var files = new TestFiles();
        var temporaryPath = Path.Combine(
            files.Root,
            $".entry-shortcut-{Guid.NewGuid():N}.tmp");
        var rollbackPath = Path.Combine(
            files.Root,
            $".entry-shortcut-{Guid.NewGuid():N}.rollback.recovery");
        File.WriteAllText(temporaryPath, "abandoned temporary");
        File.WriteAllText(rollbackPath, "abandoned rollback");
        var service = CreateService(files);

        var results = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            LauncherConfiguration.Empty);

        Assert.All(results, result => Assert.True(result.IsSuccess));
        Assert.False(File.Exists(temporaryPath));
        Assert.True(File.Exists(rollbackPath));
        Assert.Empty(Directory.GetFiles(
            files.Root,
            ".entry-shortcut-*.lnk"));
    }

    [Fact]
    public void SyncConfiguration_CleanupFailureIsReportedWithoutStoppingDeletion()
    {
        using var files = new TestFiles();
        var removed = CreateGroup(GroupId, "Removed");
        var previous = Configuration(removed);
        var initialService = CreateService(files);
        Assert.All(
            initialService.SyncConfiguration(
                LauncherConfiguration.Empty,
                previous),
            result => Assert.True(result.IsSuccess));
        Assert.True(
            initialService.StageDeletionIntents(
                previous,
                LauncherConfiguration.Empty).IsSuccess);
        var temporaryPath = Path.Combine(
            files.Root,
            $".entry-shortcut-{Guid.NewGuid():N}.tmp");
        var blockedTemporaryPath = Path.Combine(
            files.Root,
            $".entry-shortcut-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(temporaryPath, "abandoned temporary");
        File.WriteAllText(blockedTemporaryPath, "blocked temporary");
        var cleanupFailingService = CreateService(
            files,
            new EntryShortcutServiceTestHooks
            {
                BeforeTransactionArtifactDelete = path =>
                {
                    if (path == blockedTemporaryPath)
                    {
                        throw new IOException(
                            "simulated abandoned temporary cleanup failure");
                    }
                }
            });

        var results = cleanupFailingService.SyncConfiguration(
            previous,
            LauncherConfiguration.Empty);

        var cleanupFailure = Assert.Single(
            results,
            result => result.Path == blockedTemporaryPath
                && !result.IsSuccess);
        Assert.Equal(EntryShortcutSyncStatus.Failed, cleanupFailure.Status);
        Assert.False(File.Exists(temporaryPath));
        Assert.True(File.Exists(blockedTemporaryPath));
        Assert.False(File.Exists(
            Path.Combine(files.Root, removed.EntryFileName)));
        Assert.Empty(ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void StageThenConfigSaveFailureAllowsNextSyncToDeleteOldEntry()
    {
        using var files = new TestFiles();
        var removed = CreateGroup(GroupId, "Removed");
        var previous = Configuration(removed);
        var service = CreateService(files);
        Assert.All(
            service.SyncConfiguration(
                LauncherConfiguration.Empty,
                previous),
            result => Assert.True(result.IsSuccess));
        var shortcutPath = Path.Combine(files.Root, removed.EntryFileName);

        var staged = service.StageDeletionIntents(
            previous,
            LauncherConfiguration.Empty);

        Assert.True(staged.IsSuccess);
        Assert.Equal([removed.EntryFileName], ReadLedgerEntryFileNames(files));
        Assert.True(File.Exists(shortcutPath));

        var nextSync = service.SyncConfiguration(
            previous,
            LauncherConfiguration.Empty);

        Assert.True(
            Assert.Single(
                nextSync,
                result => result.Path == shortcutPath).IsSuccess);
        Assert.False(File.Exists(shortcutPath));
        Assert.Empty(ReadLedgerEntryFileNames(files));
    }

    [Fact]
    public void SyncConfiguration_RestartRetriesDirectoryBlockedDeletion()
    {
        using var files = new TestFiles();
        var removed = CreateGroup(GroupId, "Removed");
        var previous = Configuration(removed);
        var firstService = CreateService(files);
        Assert.All(
            firstService.SyncConfiguration(
                LauncherConfiguration.Empty,
                previous),
            result => Assert.True(result.IsSuccess));
        var shortcutPath = Path.Combine(files.Root, removed.EntryFileName);
        var originalBytes = File.ReadAllBytes(shortcutPath);
        File.Delete(shortcutPath);
        Directory.CreateDirectory(shortcutPath);
        Assert.True(
            firstService.StageDeletionIntents(
                previous,
                LauncherConfiguration.Empty).IsSuccess);

        var firstRetry = firstService.SyncConfiguration(
            previous,
            LauncherConfiguration.Empty);
        var blockedDeletion = Assert.Single(
            firstRetry,
            result => result.Path == shortcutPath);

        Assert.Equal(EntryShortcutSyncStatus.Failed, blockedDeletion.Status);
        Assert.True(Directory.Exists(shortcutPath));
        Assert.Equal(
            [removed.EntryFileName],
            ReadLedgerEntryFileNames(files));

        Directory.Delete(shortcutPath);
        File.WriteAllBytes(shortcutPath, originalBytes);
        var restartedService = CreateService(files);

        var secondRetry = restartedService.SyncConfiguration(
            LauncherConfiguration.Empty,
            LauncherConfiguration.Empty);
        var completedDeletion = Assert.Single(
            secondRetry,
            result => result.Path == shortcutPath);

        Assert.Equal(
            EntryShortcutSyncStatus.Updated,
            completedDeletion.Status);
        Assert.False(File.Exists(shortcutPath));
        Assert.Empty(ReadLedgerEntryFileNames(files));
    }

    [Theory]
    [InlineData("../outside.lnk")]
    [InlineData("Taskbar Groups Manager.lnk")]
    [InlineData("invalid-name.txt")]
    public void SyncConfiguration_TamperedLedgerReturnsFailedWithoutDeleting(
        string tamperedEntryFileName)
    {
        using var files = new TestFiles();
        var outsidePath = Path.Combine(
            Path.GetDirectoryName(files.Root)!,
            $"outside-{Guid.NewGuid():N}.lnk");
        File.WriteAllText(outsidePath, "sentinel");
        Directory.CreateDirectory(
            Path.GetDirectoryName(files.DeletionLedgerPath)!);
        File.WriteAllText(
            files.DeletionLedgerPath,
            JsonSerializer.Serialize(
                new
                {
                    schemaVersion = EntryShortcutDeletionLedger.SchemaVersion,
                    entryFileNames = new[] { tamperedEntryFileName }
                }));
        var service = CreateService(files);

        try
        {
            var results = service.SyncConfiguration(
                LauncherConfiguration.Empty,
                LauncherConfiguration.Empty);

            var failure = Assert.Single(
                results,
                result => result.Status == EntryShortcutSyncStatus.Failed);
            Assert.Equal("InvalidDataException", failure.ExceptionType);
            Assert.Equal("sentinel", File.ReadAllText(outsidePath));
            Assert.True(File.Exists(Path.Combine(
                files.Root,
                EntryShortcutPaths.ManagerFileName)));
        }
        finally
        {
            File.Delete(outsidePath);
        }
    }

    [Fact]
    public void SyncConfiguration_LedgerWriteFailureDoesNotDeleteEntry()
    {
        using var files = new TestFiles();
        var removed = CreateGroup(GroupId, "Removed");
        var previous = Configuration(removed);
        var initialService = CreateService(files);
        Assert.All(
            initialService.SyncConfiguration(
                LauncherConfiguration.Empty,
                previous),
            result => Assert.True(result.IsSuccess));
        var shortcutPath = Path.Combine(files.Root, removed.EntryFileName);
        var blockedParent = Path.Combine(files.Root, "blocked-state");
        File.WriteAllText(blockedParent, "not a directory");
        var failingService = new EntryShortcutService(
            files.ExecutablePath,
            files.IconPath,
            files.Root,
            Path.Combine(
                blockedParent,
                "entry-shortcut-deletions.json"),
            Path.Combine(files.Root, "entry-shortcut-sync.lock"),
            testHooks: null);

        var results = failingService.SyncConfiguration(
            previous,
            LauncherConfiguration.Empty);

        Assert.Contains(
            results,
            result => result.Status == EntryShortcutSyncStatus.Failed
                && result.Path.EndsWith(
                    "entry-shortcut-deletions.json",
                    StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(shortcutPath));
    }

    [Fact]
    public void SyncConfiguration_RejectsGroupCollisionWithManager()
    {
        using var files = new TestFiles();
        var collidingGroup = new AppGroup(
            GroupId,
            "Collision",
            0,
            EntryShortcutPaths.ManagerFileName,
            [],
            GroupIconAppearance.Default);
        var service = CreateService(files);

        var results = service.SyncConfiguration(
            LauncherConfiguration.Empty,
            Configuration(collidingGroup));
        var managerPath = Path.Combine(
            files.Root,
            EntryShortcutPaths.ManagerFileName);
        var collision = Assert.Single(
            results,
            result => result.Path == managerPath
                && result.Status == EntryShortcutSyncStatus.RepairRequired);

        Assert.Equal(EntryShortcutSyncStatus.Created, results[0].Status);
        Assert.Equal(
            "--manager",
            service.Inspect(managerPath).Arguments);
        Assert.Contains(
            "reserved",
            collision.SafeMessage!,
            StringComparison.OrdinalIgnoreCase);
    }

    private static string[] ReadLedgerEntryFileNames(TestFiles files)
    {
        using var document = JsonDocument.Parse(
            File.ReadAllBytes(files.DeletionLedgerPath));
        var root = document.RootElement;
        Assert.Equal(
            EntryShortcutDeletionLedger.SchemaVersion,
            root.GetProperty("schemaVersion").GetInt32());
        return root
            .GetProperty("entryFileNames")
            .EnumerateArray()
            .Select(element => element.GetString()!)
            .ToArray();
    }

    private static EntryShortcutService CreateService(
        TestFiles files,
        EntryShortcutServiceTestHooks? testHooks = null,
        IGroupIconProvider? groupIconProvider = null)
        => new(
            files.ExecutablePath,
            files.IconPath,
            files.Root,
            files.DeletionLedgerPath,
            testHooks,
            groupIconProvider);

    private static AppGroup CreateGroup(Guid id, string name)
        => new(
            id,
            name,
            0,
            []);

    private static LauncherConfiguration Configuration(
        params AppGroup[] groups)
        => new(
            LauncherConfiguration.CurrentSchemaVersion,
            groups);

    private sealed class TestFiles : IDisposable
    {
        public TestFiles()
        {
            Root = Path.Combine(
                AppContext.BaseDirectory,
                "EntryShortcutServiceTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ExecutablePath = Path.Combine(
                Root,
                "GroupsOnTaskbar.App.exe");
            File.WriteAllText(ExecutablePath, "test-host");
            IconPath = FindRepositoryFile(
                "src",
                "GroupsOnTaskbar.App",
                "Assets",
                "AppIcon.ico");
            DeletionLedgerPath = Path.Combine(
                Root,
                "State",
                "entry-shortcut-deletions.json");
        }

        public string Root { get; }

        public string ExecutablePath { get; }

        public string IconPath { get; }

        public string DeletionLedgerPath { get; }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }

        private static string FindRepositoryFile(params string[] segments)
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null
                && !File.Exists(
                    Path.Combine(directory.FullName, "GroupsOnTaskbar.sln")))
            {
                directory = directory.Parent;
            }

            return directory is null
                ? throw new DirectoryNotFoundException(
                    "Repository root was not found.")
                : Path.Combine([directory.FullName, .. segments]);
        }
    }

    private sealed class FakeGroupIconProvider(
        Func<AppGroup, GroupIconResult> resolve,
        GroupIconPruneResult? pruneResult = null)
        : IGroupIconProvider
    {
        public List<IReadOnlyDictionary<Guid, string?>> PruneCalls { get; } = [];

        public Task<GroupIconResult> GetOrCreateAsync(
            AppGroup group,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
                pruneResult
                ?? new GroupIconPruneResult(
                    IsSuccess: true,
                    RemovedPaths: [],
                    Error: null,
                    SafeMessage: null));
        }
    }
}
