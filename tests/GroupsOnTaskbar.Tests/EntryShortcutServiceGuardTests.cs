using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.App.Services;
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
        }

        public string Root { get; }

        public string ExecutablePath { get; }

        public string IconPath { get; }

        public EntryShortcutService CreateService()
            => new(ExecutablePath, IconPath, Root);

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
