using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

public sealed class GroupIconPruneTests
{
    [Fact]
    public async Task PruneAsync_RemovesOnlyObsoleteGeneratedFiles()
    {
        using var files = new TestFiles();
        var retainedId = Guid.Parse(
            "11111111-1111-1111-1111-111111111111");
        var preservedId = Guid.Parse(
            "22222222-2222-2222-2222-222222222222");
        var deletedId = Guid.Parse(
            "33333333-3333-3333-3333-333333333333");
        var currentPath = ArtifactPath(
            files.Root,
            retainedId,
            "aaaaaaaa");
        var oldPath = ArtifactPath(
            files.Root,
            retainedId,
            "bbbbbbbb");
        var preservedOldPath = ArtifactPath(
            files.Root,
            preservedId,
            "cccccccc");
        var preservedNewerPath = ArtifactPath(
            files.Root,
            preservedId,
            "dddddddd");
        var deletedPath = Path.Combine(
            files.Root,
            $"GROUP-{deletedId:N}-EEEEEEEE.ICO");
        var malformedPath = Path.Combine(
            files.Root,
            $"group-{retainedId:N}-notahash.ico");
        var unrelatedPath = Path.Combine(
            files.Root,
            "manual-icon.ico");
        var matchingDirectoryPath = ArtifactPath(
            files.Root,
            deletedId,
            "ffffffff");
        foreach (var path in new[]
        {
            currentPath,
            oldPath,
            preservedOldPath,
            preservedNewerPath,
            deletedPath,
            malformedPath,
            unrelatedPath
        })
        {
            File.WriteAllText(path, Path.GetFileName(path));
        }

        Directory.CreateDirectory(matchingDirectoryPath);
        var service = CreateService(files.Root);

        var result = await service.PruneAsync(
            new Dictionary<Guid, string?>
            {
                [retainedId] = currentPath,
                [preservedId] = null
            });

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Null(result.SafeMessage);
        Assert.Equal(2, result.RemovedPaths.Length);
        Assert.Contains(oldPath, result.RemovedPaths);
        Assert.Contains(deletedPath, result.RemovedPaths);
        Assert.True(File.Exists(currentPath));
        Assert.True(File.Exists(preservedOldPath));
        Assert.True(File.Exists(preservedNewerPath));
        Assert.True(File.Exists(malformedPath));
        Assert.True(File.Exists(unrelatedPath));
        Assert.True(Directory.Exists(matchingDirectoryPath));
        Assert.False(File.Exists(oldPath));
        Assert.False(File.Exists(deletedPath));
    }

    [Fact]
    public async Task PruneAsync_MissingOutputRootIsSuccessfulNoOp()
    {
        using var files = new TestFiles();
        var outputRoot = Path.Combine(files.Root, "missing");
        var service = CreateService(outputRoot);

        var result = await service.PruneAsync(
            new Dictionary<Guid, string?>());

        Assert.True(result.IsSuccess);
        Assert.Empty(result.RemovedPaths);
        Assert.Null(result.Error);
        Assert.False(Directory.Exists(outputRoot));
    }

    [Fact]
    public async Task PruneAsync_OutputRootFileReturnsFailure()
    {
        using var files = new TestFiles();
        var outputRoot = Path.Combine(files.Root, "icons");
        File.WriteAllText(outputRoot, "not a directory");
        var service = CreateService(outputRoot);

        var result = await service.PruneAsync(
            new Dictionary<Guid, string?>());

        Assert.False(result.IsSuccess);
        Assert.Empty(result.RemovedPaths);
        Assert.IsType<IOException>(result.Error);
        Assert.False(string.IsNullOrWhiteSpace(result.SafeMessage));
        Assert.True(File.Exists(outputRoot));
    }

    [Fact]
    public async Task PruneAsync_CancellationPropagates()
    {
        using var files = new TestFiles();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var service = CreateService(files.Root);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.PruneAsync(
                new Dictionary<Guid, string?>(),
                cancellation.Token));
    }

    [Fact]
    public async Task IGroupIconProvider_DefaultPruneIsSuccessfulNoOp()
    {
        IGroupIconProvider provider = new LegacyGroupIconProvider();

        var result = await provider.PruneAsync(
            new Dictionary<Guid, string?>());

        Assert.True(result.IsSuccess);
        Assert.Empty(result.RemovedPaths);
        Assert.Null(result.Error);
        Assert.Null(result.SafeMessage);
    }

    private static GroupIconService CreateService(string outputRoot)
        => new(
            new NoOpShortcutIconProvider(),
            outputRoot);

    private static string ArtifactPath(
        string root,
        Guid groupId,
        string hash)
        => Path.Combine(
            root,
            $"group-{groupId:N}-{hash}.ico");

    private sealed class NoOpShortcutIconProvider : IShortcutIconProvider
    {
        public Task<ShortcutIconAsset?> GetIconAssetAsync(
            AppShortcut shortcut,
            CancellationToken cancellationToken = default)
            => Task.FromResult<ShortcutIconAsset?>(null);
    }

    private sealed class LegacyGroupIconProvider : IGroupIconProvider
    {
        public Task<GroupIconResult> GetOrCreateAsync(
            AppGroup group,
            CancellationToken cancellationToken = default)
            => Task.FromResult(
                new GroupIconResult(
                    string.Empty,
                    string.Empty,
                    Unchanged: true));
    }

    private sealed class TestFiles : IDisposable
    {
        public TestFiles()
        {
            Root = Path.Combine(
                AppContext.BaseDirectory,
                "GroupIconPruneTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
            => Directory.Delete(Root, recursive: true);
    }
}
