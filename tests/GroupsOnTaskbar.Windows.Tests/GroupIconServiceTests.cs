using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Logging;
using GroupsOnTaskbar.Core.Models;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class GroupIconServiceTests
{
    private static readonly int[] ExpectedSizes =
    [
        16, 24, 32, 48, 64, 128, 256
    ];

    [Fact]
    public async Task GetGroupIconPathAsync_GeneratesDecodableMultiSizeIco()
    {
        using var files = new TestFiles();
        var shortcuts = Enumerable.Range(0, 4)
            .Select(index => CreateShortcut(index))
            .ToArray();
        var group = CreateGroup(shortcuts);
        var provider = new FakeIconProvider(
            shortcuts.ToDictionary(
                shortcut => shortcut.Id,
                shortcut => CreateAsset(
                    0xd0,
                    (byte)(0x50 + (shortcut.SortOrder * 0x20)),
                    0x30,
                    $"fingerprint-{shortcut.SortOrder}")));
        var service = new GroupIconService(provider, files.Root);

        var result = await service.GetGroupIconPathAsync(group);
        var decodedSizes = await ReadDecodedSizesAsync(result.Path);

        Assert.False(result.Unchanged);
        Assert.Equal(
            $"group-{group.Id:N}-{result.Hash}.ico",
            Path.GetFileName(result.Path));
        Assert.Equal(ExpectedSizes, decodedSizes);
        Assert.True(File.Exists(result.Path));
    }

    [Fact]
    public async Task GetGroupIconPathAsync_ReusesValidFileForUnchangedState()
    {
        using var files = new TestFiles();
        var shortcut = CreateShortcut(0);
        var group = CreateGroup(shortcut);
        var provider = new FakeIconProvider(
            new Dictionary<Guid, ShortcutIconAsset>
            {
                [shortcut.Id] = CreateAsset(0xe0, 0x70, 0x20, "stable")
            });
        var service = new GroupIconService(provider, files.Root);
        var first = await service.GetGroupIconPathAsync(group);
        var originalBytes = await File.ReadAllBytesAsync(first.Path);
        var sentinelWriteTime = new DateTime(
            2020,
            1,
            2,
            3,
            4,
            5,
            DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(first.Path, sentinelWriteTime);

        var second = await service.GetGroupIconPathAsync(group);

        Assert.True(second.Unchanged);
        Assert.Equal(first.Path, second.Path);
        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(second.Path));
        Assert.Equal(sentinelWriteTime, File.GetLastWriteTimeUtc(second.Path));
    }

    [Fact]
    public async Task GetGroupIconPathAsync_ChangesPathWhenTargetFingerprintChanges()
    {
        using var files = new TestFiles();
        var shortcut = CreateShortcut(0);
        var group = CreateGroup(shortcut);
        var service = new GroupIconService(
            new FakeIconProvider(new Dictionary<Guid, ShortcutIconAsset>
            {
                [shortcut.Id] = CreateAsset(0xe0, 0x70, 0x20, "before")
            }),
            files.Root);
        var before = await service.GetGroupIconPathAsync(group);
        var changedService = new GroupIconService(
            new FakeIconProvider(new Dictionary<Guid, ShortcutIconAsset>
            {
                [shortcut.Id] = CreateAsset(0xe0, 0x70, 0x20, "after")
            }),
            files.Root);

        var after = await changedService.GetGroupIconPathAsync(group);

        Assert.NotEqual(before.Hash, after.Hash);
        Assert.NotEqual(before.Path, after.Path);
        Assert.True(File.Exists(after.Path));
        Assert.False(after.Unchanged);
    }

    [Fact]
    public async Task GetGroupIconPathAsync_KeepsMissingIconInItsOriginalSlot()
    {
        using var files = new TestFiles();
        var missing = CreateShortcut(0);
        var present = CreateShortcut(1);
        var group = CreateGroup(missing, present);
        var service = new GroupIconService(
            new FakeIconProvider(new Dictionary<Guid, ShortcutIconAsset>
            {
                [present.Id] = CreateSolidAsset(0xff, 0, 0, "red")
            }),
            files.Root);

        var result = await service.GetGroupIconPathAsync(group);
        var pixels = await ReadPixelsAsync(result.Path, 256);
        var leftRedPixels = CountRedPixels(pixels, 0, 128);
        var rightRedPixels = CountRedPixels(pixels, 128, 256);

        Assert.True(rightRedPixels > 100);
        Assert.Equal(0, leftRedPixels);
    }

    [Fact]
    public async Task GetGroupIconPathAsync_ReplacesInvalidExistingArtifact()
    {
        using var files = new TestFiles();
        var shortcut = CreateShortcut(0);
        var group = CreateGroup(shortcut);
        var provider = new FakeIconProvider(
            new Dictionary<Guid, ShortcutIconAsset>
            {
                [shortcut.Id] = CreateAsset(0x40, 0x80, 0xf0, "valid")
            });
        var service = new GroupIconService(provider, files.Root);
        var outputPath = service.GetExpectedPath(
            group,
            new Dictionary<Guid, string>
            {
                [shortcut.Id] = provider.Assets[shortcut.Id].Fingerprint
            });
        File.WriteAllBytes(outputPath, [0, 0, 1]);

        var result = await service.GetGroupIconPathAsync(group);

        Assert.False(result.Unchanged);
        Assert.Equal(outputPath, result.Path);
        Assert.Contains(
            256,
            await ReadDecodedSizesAsync(result.Path));
    }

    [Fact]
    public async Task Shortcut_icon_failure_logs_once_and_returns_generic_asset()
    {
        using var files = new TestFiles();
        var logger = new CapturingLogger();
        var service = new ShortcutIconService(files.Root, logger);
        var missingPath = Path.Combine(
            files.Root,
            "missing-target.exe");
        var lastWriteUtc = new DateTimeOffset(
            2026,
            8,
            18,
            12,
            30,
            0,
            TimeSpan.Zero);

        var asset = await service.GetIconAssetAsync(
            missingPath,
            lastWriteUtc);

        Assert.True(asset.IsGeneric);
        Assert.Equal(48, asset.Width);
        Assert.Equal(48, asset.Height);
        Assert.NotEmpty(asset.Fingerprint);
        Assert.Single(logger.Exceptions);
        Assert.False(string.IsNullOrWhiteSpace(logger.Exceptions[0].GetType().Name));
    }

    [Fact]
    public async Task Shortcut_link_explicit_icon_wins_before_other_sources()
    {
        using var files = new TestFiles();
        var pixels = CreatePixels(48, 48, 0xe0, 0x70, 0x20, 0xff);
        var extractor = new RecordingIconExtractor
        {
            ExplicitLink = (_, _) => pixels
        };
        var service = new ShortcutIconService(
            files.Root,
            new CapturingLogger(),
            extractor);
        var shortcut = CreateShortcut(
            0,
            WindowsTargetKind.ShellLink,
            @"C:\Apps\Launcher.lnk",
            @"C:\Apps\Target.exe");

        var asset = await service.GetIconAssetAsync(shortcut);

        Assert.False(asset!.IsGeneric);
        Assert.Equal(pixels, asset.RgbaPixels);
        Assert.Equal(
            [@"explicit:C:\Apps\Launcher.lnk:48"],
            extractor.Calls);
    }

    [Fact]
    public async Task Shortcut_link_extraction_uses_resolved_target_before_link_fallback()
    {
        using var files = new TestFiles();
        var logger = new CapturingLogger();
        var extractor = new RecordingIconExtractor
        {
            ExplicitLink = (_, _) => throw new FileNotFoundException(
                "The configured link icon is unavailable.")
        };
        var service = new ShortcutIconService(
            files.Root,
            logger,
            extractor);
        var shortcut = CreateShortcut(
            0,
            WindowsTargetKind.ShellLink,
            @"C:/Apps/./Launcher.lnk",
            @"C:\Apps\Target.exe");

        var asset = await service.GetIconAssetAsync(shortcut);

        Assert.True(asset!.IsGeneric);
        Assert.Equal(
            [
                @"explicit:C:\Apps\Launcher.lnk:48",
                @"shell:C:\Apps\Target.exe:48",
                @"shell:C:\Apps\Launcher.lnk:48"
            ],
            extractor.Calls);
        Assert.NotEmpty(asset.Fingerprint);
        Assert.Single(logger.Exceptions);
    }

    [Fact]
    public async Task Shortcut_link_explicit_failure_does_not_skip_resolved_target()
    {
        using var files = new TestFiles();
        var logger = new CapturingLogger();
        var pixels = CreatePixels(48, 48, 0x10, 0x80, 0xe0, 0xff);
        var extractor = new RecordingIconExtractor
        {
            ExplicitLink = (_, _) => throw new IOException(
                "The configured link icon could not be read."),
            Shell = (path, _) => path.Equals(
                @"C:\Apps\Target.exe",
                StringComparison.Ordinal)
                ? pixels
                : null
        };
        var service = new ShortcutIconService(
            files.Root,
            logger,
            extractor);
        var shortcut = CreateShortcut(
            0,
            WindowsTargetKind.ShellLink,
            @"C:\Apps\Launcher.lnk",
            @"C:\Apps\Target.exe");

        var asset = await service.GetIconAssetAsync(shortcut);

        Assert.False(asset!.IsGeneric);
        Assert.Equal(pixels, asset.RgbaPixels);
        Assert.Equal(
            [
                @"explicit:C:\Apps\Launcher.lnk:48",
                @"shell:C:\Apps\Target.exe:48"
            ],
            extractor.Calls);
        Assert.Empty(logger.Exceptions);
    }

    [Fact]
    public async Task Shortcut_link_without_resolved_path_derives_target_before_fallback()
    {
        using var files = new TestFiles();
        var pixels = CreatePixels(48, 48, 0x20, 0xd0, 0x60, 0xff);
        var extractor = new RecordingIconExtractor
        {
            ResolveTarget = _ => @"C:/Apps/./Target.exe",
            ExplicitLink = (_, _) => null,
            Shell = (path, _) => path.Equals(
                @"C:\Apps\Target.exe",
                StringComparison.Ordinal)
                ? pixels
                : null
        };
        var service = new ShortcutIconService(
            files.Root,
            new CapturingLogger(),
            extractor);
        var shortcut = CreateShortcut(
            0,
            WindowsTargetKind.ShellLink,
            @"C:\Apps\Launcher.lnk",
            resolvedTargetPath: null);

        var asset = await service.GetIconAssetAsync(shortcut);

        Assert.False(asset!.IsGeneric);
        Assert.Equal(
            [@"C:\Apps\Launcher.lnk"],
            extractor.ResolutionCalls);
        Assert.Equal(
            [
                @"explicit:C:\Apps\Launcher.lnk:48",
                @"shell:C:\Apps\Target.exe:48"
            ],
            extractor.Calls);
    }

    [Fact]
    public async Task Shortcut_exe_without_resolved_target_uses_original_path_once()
    {
        using var files = new TestFiles();
        var pixels = CreatePixels(48, 48, 0xe0, 0x70, 0x20, 0xff);
        var extractor = new RecordingIconExtractor
        {
            Shell = (_, _) => pixels
        };
        var service = new ShortcutIconService(
            files.Root,
            new CapturingLogger(),
            extractor);
        var shortcut = CreateShortcut(
            0,
            WindowsTargetKind.Executable,
            @"C:/Apps/./Target.exe",
            resolvedTargetPath: null);

        var asset = await service.GetIconAssetAsync(shortcut);

        Assert.False(asset!.IsGeneric);
        Assert.Equal(
            [@"shell:C:\Apps\Target.exe:48"],
            extractor.Calls);
    }

    [Fact]
    public async Task Shortcut_icon_fingerprint_is_stable_after_cache_hit()
    {
        using var files = new TestFiles();
        var logger = new CapturingLogger();
        var pixels = CreatePixels(48, 48, 0x40, 0x90, 0xd0, 0xff);
        var extractor = new RecordingIconExtractor
        {
            Shell = (_, _) => pixels
        };
        var cacheReads = 0;
        var hooks = new ShortcutIconServiceTestHooks
        {
            ReadCachedPixelsAsync = (cachePath, _) =>
            {
                cacheReads++;
                return Task.FromResult(
                    File.Exists(cachePath)
                        ? pixels
                        : null);
            }
        };
        var service = new ShortcutIconService(
            files.Root,
            logger,
            extractor,
            hooks);
        var targetPath = @"C:\Apps\Target.exe";
        var lastWriteUtc = new DateTimeOffset(
            2026,
            8,
            18,
            12,
            30,
            0,
            TimeSpan.Zero);

        var extracted = await service.GetIconAssetAsync(
            targetPath,
            lastWriteUtc);
        var cached = await service.GetIconAssetAsync(
            targetPath,
            lastWriteUtc);

        Assert.False(extracted.IsGeneric);
        Assert.Equal(extracted.Fingerprint, cached.Fingerprint);
        Assert.Equal(extracted.RgbaPixels, cached.RgbaPixels);
        Assert.Equal(2, cacheReads);
        Assert.Equal(
            [@"shell:C:\Apps\Target.exe:48"],
            extractor.Calls);
        Assert.Empty(logger.Exceptions);
    }

    private static async Task<int[]> ReadDecodedSizesAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var sizes = new List<int>();
        for (uint frameIndex = 0; frameIndex < decoder.FrameCount; frameIndex++)
        {
            var frame = await decoder.GetFrameAsync(frameIndex);
            if (frame.PixelWidth == frame.PixelHeight)
            {
                sizes.Add((int)frame.PixelWidth);
            }
        }

        return sizes.Order().ToArray();
    }

    private static async Task<byte[]> ReadPixelsAsync(string path, int size)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        for (uint frameIndex = 0; frameIndex < decoder.FrameCount; frameIndex++)
        {
            var frame = await decoder.GetFrameAsync(frameIndex);
            if (frame.PixelWidth != size || frame.PixelHeight != size)
            {
                continue;
            }

            var pixels = await frame.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Straight,
                new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);
            return pixels.DetachPixelData();
        }

        throw new Xunit.Sdk.XunitException(
            $"The icon did not contain a {size} pixel frame.");
    }

    private static int CountRedPixels(
        byte[] pixels,
        int left,
        int right)
    {
        var count = 0;
        for (var y = 0; y < 256; y++)
        {
            for (var x = left; x < right; x++)
            {
                var offset = ((y * 256) + x) * 4;
                if (pixels[offset + 3] > 128
                    && pixels[offset + 2] > 180
                    && pixels[offset + 1] < 80
                    && pixels[offset] < 80)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static AppGroup CreateGroup(params AppShortcut[] shortcuts)
        => new(
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            "Icons",
            0,
            "Taskbar Group-aaaaaaaa.lnk",
            shortcuts,
            GroupIconAppearance.Default);

    private static AppShortcut CreateShortcut(int order)
        => CreateShortcut(
            order,
            WindowsTargetKind.Executable,
            $@"C:\Apps\Target-{order + 1}.exe",
            resolvedTargetPath: $@"C:\Apps\Target-{order + 1}.exe");

    private static AppShortcut CreateShortcut(
        int order,
        WindowsTargetKind kind,
        string path,
        string? resolvedTargetPath)
    {
        var id = Guid.Parse(
            $"10000000-0000-0000-0000-{order + 1:D12}");
        return new(
            id,
            $"Target {order + 1}",
            order,
            new TargetPlatformBindings(
                new WindowsTargetBinding(
                    kind,
                    path,
                    resolvedTargetPath,
                    null),
                null));
    }

    private static ShortcutIconAsset CreateAsset(
        byte red,
        byte green,
        byte blue,
        string fingerprint)
        => new(
            Width: 32,
            Height: 32,
            RgbaPixels: CreatePixels(32, 32, red, green, blue, 0xff),
            Fingerprint: fingerprint);

    private static ShortcutIconAsset CreateSolidAsset(
        byte red,
        byte green,
        byte blue,
        string fingerprint)
        => CreateAsset(red, green, blue, fingerprint);

    private static byte[] CreatePixels(
        int width,
        int height,
        byte red,
        byte green,
        byte blue,
        byte alpha)
    {
        var pixels = new byte[width * height * 4];
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset] = red;
            pixels[offset + 1] = green;
            pixels[offset + 2] = blue;
            pixels[offset + 3] = alpha;
        }

        return pixels;
    }

    private sealed class FakeIconProvider : IShortcutIconProvider
    {
        public FakeIconProvider(IReadOnlyDictionary<Guid, ShortcutIconAsset> assets)
        {
            Assets = assets;
        }

        public IReadOnlyDictionary<Guid, ShortcutIconAsset> Assets { get; }

        public Task<ShortcutIconAsset?> GetIconAssetAsync(
            AppShortcut shortcut,
            CancellationToken cancellationToken = default)
            => Task.FromResult(
                Assets.TryGetValue(shortcut.Id, out var asset)
                    ? asset
                    : null);
    }

    private sealed class RecordingIconExtractor : IWindowsIconExtractor
    {
        public Func<string, int, byte[]?> ExplicitLink { get; init; } =
            (_, _) => null;

        public Func<string, int, byte[]?> Shell { get; init; } =
            (_, _) => null;

        public Func<string, string?> ResolveTarget { get; init; } =
            _ => null;

        public List<string> Calls { get; } = [];

        public List<string> ResolutionCalls { get; } = [];

        public byte[]? ExtractExplicitLinkIcon(
            string shortcutPath,
            int iconSize)
        {
            Calls.Add($"explicit:{shortcutPath}:{iconSize}");
            return ExplicitLink(shortcutPath, iconSize);
        }

        public byte[]? ExtractShellIcon(
            string path,
            int iconSize)
        {
            Calls.Add($"shell:{path}:{iconSize}");
            return Shell(path, iconSize);
        }

        public string? ResolveLinkTargetPath(string shortcutPath)
        {
            ResolutionCalls.Add(shortcutPath);
            return ResolveTarget(shortcutPath);
        }
    }

    private sealed class TestFiles : IDisposable
    {
        public TestFiles()
        {
            Root = Path.Combine(
                AppContext.BaseDirectory,
                "GroupIconServiceTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
            => Directory.Delete(Root, recursive: true);
    }

    private sealed class CapturingLogger : IAppLogger
    {
        public List<Exception> Exceptions { get; } = [];

        public Task WriteAsync(
            string category,
            Exception exception,
            CancellationToken cancellationToken = default)
        {
            Exceptions.Add(exception);
            return Task.CompletedTask;
        }

        public Task WriteAsync(
            string category,
            string message,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
