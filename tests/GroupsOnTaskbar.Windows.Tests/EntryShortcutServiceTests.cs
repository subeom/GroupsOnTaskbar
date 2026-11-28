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
    public void MissingStartEnvironmentReturnsTypedFailureAtSynchronization()
    {
        using var files = new TestFiles();
        var service = new EntryShortcutService(
            files.ExecutablePath,
            files.IconPath,
            " ");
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
    }

    private static EntryShortcutService CreateService(TestFiles files)
        => new(
            files.ExecutablePath,
            files.IconPath,
            files.Root);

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
        }

        public string Root { get; }

        public string ExecutablePath { get; }

        public string IconPath { get; }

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
}
