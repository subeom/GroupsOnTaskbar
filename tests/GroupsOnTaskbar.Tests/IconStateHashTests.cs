using System.Buffers.Binary;
using System.Globalization;
using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Launch;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

public sealed class IconStateHashTests
{
    [Fact]
    public void For_ReturnsStableLowercaseEightHexCharacters()
    {
        var group = CreateGroup(CreateShortcut("11111111-1111-1111-1111-111111111111"));

        var first = IconStateHash.For(group);
        var second = IconStateHash.For(group);

        Assert.Equal(first, second);
        Assert.Equal(8, first.Length);
        Assert.Matches("^[0-9a-f]{8}$", first);
    }

    [Fact]
    public void For_IsInvariantAcrossCultures()
    {
        var group = CreateGroup(
            CreateShortcut("11111111-1111-1111-1111-111111111111"));
        var expected = IconStateHash.For(group);
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");

            Assert.Equal(expected, IconStateHash.For(group));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    public sealed class GroupIconPortableContractTests
    {
        [Fact]
        public async Task Group_service_writes_valid_cached_ico_artifact()
        {
            using var files = new IconTestFiles();
            var first = CreateShortcut(
                "11111111-1111-1111-1111-111111111111",
                0);
            var missing = CreateShortcut(
                "22222222-2222-2222-2222-222222222222",
                1);
            var group = CreateGroup(first, missing);
            var provider = new FakeShortcutIconProvider(
                new Dictionary<Guid, ShortcutIconAsset>
                {
                    [first.Id] = CreateAsset("first")
                });
            var service = new GroupIconService(provider, files.Root);

            var created = await service.GetGroupIconPathAsync(group);
            var cached = await service.GetGroupIconPathAsync(group);

            Assert.False(created.Unchanged);
            Assert.True(cached.Unchanged);
            Assert.Equal(created.Path, cached.Path);
            Assert.True(IconImageWriter.IsValidIco(created.Path));
            Assert.EndsWith(
                $"-{IconStateHash.For(
                    group,
                    new Dictionary<Guid, string>
                    {
                        [first.Id] = "first"
                    })}.ico",
                created.Path,
                StringComparison.Ordinal);
        }

        [Fact]
        public async Task WriteIcoAsync_UsesPngFor256AndDibForOtherSizes()
        {
            var pixels = new byte[16 * 16 * 4];
            for (var offset = 0; offset < pixels.Length; offset += 4)
            {
                pixels[offset] = 0xe0;
                pixels[offset + 1] = 0x70;
                pixels[offset + 2] = 0x20;
                pixels[offset + 3] = 0xff;
            }

            using var output = new MemoryStream();
            await IconImageWriter.WriteIcoAsync(
                output,
                pixels,
                16,
                16);
            var ico = output.ToArray();

            using var validationStream = new MemoryStream(ico);
            Assert.True(IconImageWriter.IsValidIco(validationStream));
            Assert.Equal(7, BinaryPrimitives.ReadUInt16LittleEndian(
                ico.AsSpan(4, 2)));
            var parsedSizes = new List<int>();
            for (var index = 0; index < 7; index++)
            {
                var entryOffset = 6 + (16 * index);
                var entry = ico.AsSpan(entryOffset, 16);
                var width = entry[0] == 0 ? 256 : entry[0];
                var height = entry[1] == 0 ? 256 : entry[1];
                var payloadLength = checked((int)
                    BinaryPrimitives.ReadUInt32LittleEndian(entry[8..12]));
                var payloadOffset = checked((int)
                    BinaryPrimitives.ReadUInt32LittleEndian(entry[12..16]));
                var payload = ico.AsSpan(payloadOffset, payloadLength);

                Assert.Equal(width, height);
                parsedSizes.Add(width);
                if (width == 256)
                {
                    Assert.True(payload.StartsWith(
                        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
                }
                else
                {
                    Assert.Equal(
                        40u,
                        BinaryPrimitives.ReadUInt32LittleEndian(payload));
                }
            }

            Assert.Equal(
                [16, 24, 32, 48, 64, 128, 256],
                parsedSizes);
        }

        [Fact]
        public async Task Group_service_only_extracts_the_visible_top_four_icons()
        {
            using var files = new IconTestFiles();
            var shortcuts = Enumerable.Range(0, 5)
                .Select(index => CreateShortcut(
                    $"10000000-0000-0000-0000-{index + 1:D12}",
                    index))
                .ToArray();
            var provider = new FakeShortcutIconProvider(
                shortcuts.ToDictionary(
                    shortcut => shortcut.Id,
                    shortcut => CreateAsset($"icon-{shortcut.SortOrder}")));
            var service = new GroupIconService(provider, files.Root);

            var result = await service.GetGroupIconPathAsync(
                CreateGroup(shortcuts));

            Assert.True(IconImageWriter.IsValidIco(result.Path));
            Assert.Equal(4, provider.Calls.Count);
            Assert.DoesNotContain(shortcuts[4].Id, provider.Calls);
        }

        [Fact]
        public async Task Invalid_existing_ico_is_replaced_atomically()
        {
            using var files = new IconTestFiles();
            var shortcut = CreateShortcut(
                "11111111-1111-1111-1111-111111111111",
                0);
            var group = CreateGroup(shortcut);
            var provider = new FakeShortcutIconProvider(
                new Dictionary<Guid, ShortcutIconAsset>
                {
                    [shortcut.Id] = CreateAsset("valid")
                });
            var service = new GroupIconService(provider, files.Root);
            var outputPath = service.GetExpectedPath(
                group,
                new Dictionary<Guid, string>
                {
                    [shortcut.Id] = "valid"
                });
            File.WriteAllText(outputPath, "not-an-icon");

            var result = await service.GetGroupIconPathAsync(group);

            Assert.False(result.Unchanged);
            Assert.Equal(outputPath, result.Path);
            Assert.True(IconImageWriter.IsValidIco(outputPath));
            Assert.Empty(Directory.GetFiles(files.Root, ".*.tmp"));
        }

        [Fact]
        public async Task Async_provider_returns_repairable_failure()
        {
            using var files = new IconTestFiles();
            var blockedOutputRoot = Path.Combine(
                files.Root,
                "blocked-output");
            File.WriteAllText(blockedOutputRoot, "not a directory");
            var shortcut = CreateShortcut(
                "11111111-1111-1111-1111-111111111111",
                0);
            var group = CreateGroup(shortcut);
            var service = new GroupIconService(
                new FakeShortcutIconProvider(
                    new Dictionary<Guid, ShortcutIconAsset>
                    {
                        [shortcut.Id] = CreateAsset("valid")
                    }),
                blockedOutputRoot);

            var result = await service.GetOrCreateAsync(group);

            Assert.False(result.IsSuccess);
            Assert.Equal("IOException", result.ExceptionType);
            Assert.Empty(result.Path);
            Assert.Contains(
                "not updated",
                result.SafeMessage!,
                StringComparison.OrdinalIgnoreCase);
        }

        private static AppGroup CreateGroup(params AppShortcut[] shortcuts)
            => new(
                Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                "Icons",
                0,
                "Taskbar Group-aaaaaaaa.lnk",
                shortcuts,
                GroupIconAppearance.Default);

        private static AppShortcut CreateShortcut(string id, int order)
            => new(
                Guid.Parse(id),
                $"Target {order}",
                order,
                new TargetPlatformBindings(
                    new WindowsTargetBinding(
                        WindowsTargetKind.Executable,
                        $@"C:\Apps\Target-{order}.exe",
                        $@"C:\Apps\Target-{order}.exe",
                        null),
                    null));

        private static ShortcutIconAsset CreateAsset(string fingerprint)
        {
            var pixels = new byte[16 * 16 * 4];
            for (var offset = 0; offset < pixels.Length; offset += 4)
            {
                pixels[offset] = 0xe0;
                pixels[offset + 1] = 0x70;
                pixels[offset + 2] = 0x20;
                pixels[offset + 3] = 0xff;
            }

            return new ShortcutIconAsset(
                16,
                16,
                pixels,
                fingerprint);
        }

        private sealed class FakeShortcutIconProvider(
            IReadOnlyDictionary<Guid, ShortcutIconAsset> assets)
            : IShortcutIconProvider
        {
            public List<Guid> Calls { get; } = [];

            public Task<ShortcutIconAsset?> GetIconAssetAsync(
                AppShortcut shortcut,
                CancellationToken cancellationToken = default)
            {
                Calls.Add(shortcut.Id);
                return Task.FromResult(
                    assets.TryGetValue(shortcut.Id, out var asset)
                        ? asset
                        : null);
            }
        }

        private sealed class IconTestFiles : IDisposable
        {
            public IconTestFiles()
            {
                Root = Path.Combine(
                    AppContext.BaseDirectory,
                    "IconWriterTests",
                    Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Root);
            }

            public string Root { get; }

            public void Dispose()
                => Directory.Delete(Root, recursive: true);
        }
    }

    [Fact]
    public void For_OrdersShortcutsBySortOrderThenIdRegardlessOfArrayOrder()
    {
        var laterBySortOrder = CreateShortcut(
            "00000000-0000-0000-0000-000000000001",
            order: 1);
        var secondById = CreateShortcut(
            "20000000-0000-0000-0000-000000000001",
            order: 0);
        var firstById = CreateShortcut(
            "10000000-0000-0000-0000-000000000001",
            order: 0);
        var group = CreateGroup(laterBySortOrder, secondById, firstById);
        var reordered = group with
        {
            Shortcuts = [firstById, laterBySortOrder, secondById]
        };

        Assert.Equal(IconStateHash.For(group), IconStateHash.For(reordered));
    }

    [Fact]
    public void For_ChangesWhenVisibleIconOrderChanges()
    {
        var first = CreateShortcut(
            "10000000-0000-0000-0000-000000000001",
            @"C:\Apps\First.exe",
            order: 0);
        var second = CreateShortcut(
            "20000000-0000-0000-0000-000000000001",
            @"C:\Apps\Second.exe",
            order: 1);
        var original = CreateGroup(first, second);
        var reordered = CreateGroup(
            first with { SortOrder = 1 },
            second with { SortOrder = 0 });

        Assert.NotEqual(
            IconStateHash.For(original),
            IconStateHash.For(reordered));
    }

    [Fact]
    public void For_ChangesWhenBackgroundChanges()
    {
        var group = CreateGroup(CreateShortcut("11111111-1111-1111-1111-111111111111"));
        var changed = group with { Icon = new GroupIconAppearance("navy") };

        Assert.NotEqual(IconStateHash.For(group), IconStateHash.For(changed));
    }

    [Fact]
    public void For_ChangesWhenTargetPathOrResolvedPathChanges()
    {
        var shortcut = CreateShortcut("11111111-1111-1111-1111-111111111111");
        var targetPathChanged = shortcut with
        {
            PlatformBindings = new TargetPlatformBindings(
                shortcut.PlatformBindings.Windows! with
                {
                    Path = @"C:\Apps\Other.exe"
                },
                null)
        };
        var resolvedPathChanged = shortcut with
        {
            PlatformBindings = new TargetPlatformBindings(
                shortcut.PlatformBindings.Windows! with
                {
                    LastVerifiedResolvedPath = @"C:\Resolved\Other.exe"
                },
                null)
        };

        Assert.NotEqual(
            IconStateHash.For(CreateGroup(shortcut)),
            IconStateHash.For(CreateGroup(targetPathChanged)));
        Assert.NotEqual(
            IconStateHash.For(CreateGroup(shortcut)),
            IconStateHash.For(CreateGroup(resolvedPathChanged)));
    }

    [Fact]
    public void For_ChangesWhenAFirstFourTargetIconFingerprintChanges()
    {
        var shortcut = CreateShortcut("11111111-1111-1111-1111-111111111111");
        var group = CreateGroup(shortcut);
        var before = new Dictionary<Guid, string>
        {
            [shortcut.Id] = "11111111"
        };
        var after = new Dictionary<Guid, string>
        {
            [shortcut.Id] = "22222222"
        };

        Assert.NotEqual(
            IconStateHash.For(group, before),
            IconStateHash.For(group, after));
    }

    [Fact]
    public void For_IgnoresTheFifthShortcut()
    {
        var firstFour = Enumerable.Range(0, 4)
            .Select(index => CreateShortcut(
                $"10000000-0000-0000-0000-{index + 1:D12}",
                order: index))
            .ToArray();
        var fifth = CreateShortcut(
            "50000000-0000-0000-0000-000000000001",
            order: 4);
        var changedFifth = fifth with { Id = Guid.NewGuid() };
        var group = CreateGroup([.. firstFour, fifth]);
        var changed = CreateGroup([.. firstFour, changedFifth]);

        var fifthFingerprints = new Dictionary<Guid, string>
        {
            [fifth.Id] = "before",
            [changedFifth.Id] = "after"
        };

        Assert.Equal(
            IconStateHash.For(group, fifthFingerprints),
            IconStateHash.For(changed, fifthFingerprints));
    }

    [Fact]
    public void For_NormalizesEquivalentWindowsPaths()
    {
        var upper = CreateShortcut(
            "11111111-1111-1111-1111-111111111111",
            @"C:\Apps\.\Tool.EXE",
            @"C:\Resolved\Tool.EXE");
        var normalized = CreateShortcut(
            upper.Id.ToString("D"),
            @"c:/apps/Tool.exe",
            @"c:/resolved/Tool.exe");

        Assert.Equal(
            IconStateHash.For(CreateGroup(upper)),
            IconStateHash.For(CreateGroup(normalized)));
    }

    [Fact]
    public void For_UsesStableUnavailableMarkersForInvalidOrMissingBindings()
    {
        var missing = CreateGroup(
            new AppShortcut(
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                "Missing",
                0,
                new TargetPlatformBindings(null, null)));
        var invalid = CreateGroup(
            new AppShortcut(
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                "Invalid",
                0,
                new TargetPlatformBindings(
                    new WindowsTargetBinding(
                        WindowsTargetKind.Executable,
                        "relative.exe",
                        "relative-resolved.exe",
                        null),
                    null)));

        Assert.Matches(
            "^[0-9a-f]{8}$",
            IconStateHash.For(missing, (IReadOnlyDictionary<Guid, string>?)null));
        Assert.Matches(
            "^[0-9a-f]{8}$",
            IconStateHash.For(invalid, new Dictionary<Guid, string>
            {
                [invalid.Shortcuts[0].Id] = null!
            }));
    }

    [Fact]
    public void For_TreatsMissingIconFingerprintsAndNullAppearanceAsStable()
    {
        var group = CreateGroup(CreateShortcut("11111111-1111-1111-1111-111111111111"))
            with
            {
                Icon = null!
            };

        var expected = IconStateHash.For(group);

        Assert.Equal(expected, IconStateHash.For(group, new Dictionary<Guid, string>()));
        Assert.Equal(expected, IconStateHash.For(group, null));
    }

    [Fact]
    public void For_HandlesNullShortcutArrayWithoutThrowing()
    {
        var group = CreateGroup() with { Shortcuts = null! };

        Assert.Matches("^[0-9a-f]{8}$", IconStateHash.For(group));
    }

    private static AppGroup CreateGroup(params AppShortcut[] shortcuts)
        => new(
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            "Work",
            0,
            "Taskbar Group-aaaaaaaa.lnk",
            shortcuts,
            GroupIconAppearance.Default);

    private static AppShortcut CreateShortcut(
        string id,
        string path = @"C:\Apps\Tool.exe",
        string? resolvedPath = @"C:\Resolved\Tool.exe",
        int order = 0)
        => new(
            Guid.Parse(id),
            "Tool",
            order,
            new TargetPlatformBindings(
                new WindowsTargetBinding(
                    WindowsTargetKind.Executable,
                    path,
                    resolvedPath,
                    null),
                null));
}
