using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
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

public sealed class IconPngFrameValidationTests
{
    [Fact]
    public async Task Portable_png_encoding_has_valid_chunks_and_crc()
    {
        var png = await IconImageWriter.EncodePngAsync(
            new byte[] { 0x20, 0x40, 0x60, 0xff },
            1,
            1);

        AssertValidPngChunks(png);
    }

    [Fact]
    public async Task IsValidIco_accepts_valid_ancillary_png_chunks()
    {
        var valid = await CreateValidIcoAsync();
        var png = ExtractPng(valid);
        var ihdr = FindChunk(png, "IHDR"u8);
        var ihdrEnd = ihdr + 12 + checked((int)ReadChunkLength(png, ihdr));
        var withSrgb = new byte[png.Length + 13];
        png.AsSpan(0, ihdrEnd).CopyTo(withSrgb);
        CreateChunk("sRGB"u8, [0]).CopyTo(withSrgb, ihdrEnd);
        png.AsSpan(ihdrEnd).CopyTo(withSrgb.AsSpan(ihdrEnd + 13));

        Assert.True(IsValid(ReplacePng(valid, withSrgb)));
    }

    [Fact]
    public async Task IsValidIco_rejects_truncated_png_frames()
    {
        var valid = await CreateValidIcoAsync();

        Assert.True(IsValid(valid));
        Assert.False(IsValid(ReplacePng(
            valid,
            ExtractPng(valid).AsSpan(0, 8).ToArray())));
        Assert.False(IsValid(ReplacePng(
            valid,
            ExtractPng(valid)[..^12])));
    }

    [Fact]
    public async Task IsValidIco_rejects_bad_ihdr_and_chunk_crc()
    {
        var valid = await CreateValidIcoAsync();
        var wrongWidth = ExtractPng(valid);
        var ihdr = FindChunk(wrongWidth, "IHDR"u8);
        BinaryPrimitives.WriteUInt32BigEndian(
            wrongWidth.AsSpan(ihdr + 8),
            255);
        RewriteChunkCrc(wrongWidth, ihdr);

        Assert.False(IsValid(ReplacePng(valid, wrongWidth)));

        var wrongCrc = ExtractPng(valid);
        ihdr = FindChunk(wrongCrc, "IHDR"u8);
        var crcOffset = ihdr + 8
            + checked((int)ReadChunkLength(wrongCrc, ihdr));
        wrongCrc[crcOffset] ^= 0xff;

        Assert.False(IsValid(ReplacePng(valid, wrongCrc)));

        var oversizedChunk = ExtractPng(valid);
        ihdr = FindChunk(oversizedChunk, "IHDR"u8);
        BinaryPrimitives.WriteUInt32BigEndian(
            oversizedChunk.AsSpan(ihdr),
            uint.MaxValue);
        Assert.False(IsValid(ReplacePng(valid, oversizedChunk)));
    }

    [Fact]
    public async Task IsValidIco_rejects_bad_filter_and_scanline_length()
    {
        var valid = await CreateValidIcoAsync();
        var scanlines = DecompressIdat(ExtractPng(valid));

        Assert.Equal(256 * (1 + (256 * 4)), scanlines.Length);
        var badFilter = scanlines.ToArray();
        badFilter[0] = 5;
        Assert.False(IsValid(ReplacePng(
            valid,
            ReplaceIdat(ExtractPng(valid), Compress(badFilter)))));

        Assert.False(IsValid(ReplacePng(
            valid,
            ReplaceIdat(
                ExtractPng(valid),
                Compress(scanlines.AsSpan(0, scanlines.Length - 1))))));
    }

    [Fact]
    public async Task IsValidIco_rejects_wrong_iend_and_trailing_bytes()
    {
        var valid = await CreateValidIcoAsync();
        var missingIend = ExtractPng(valid);
        var iend = FindChunk(missingIend, "IEND"u8);
        Assert.False(IsValid(ReplacePng(
            valid,
            missingIend.AsSpan(0, iend).ToArray())));

        var wrongIend = missingIend.AsSpan(0, iend).ToArray();
        wrongIend = [.. wrongIend, .. CreateChunk("IEND"u8, [0])];
        Assert.False(IsValid(ReplacePng(valid, wrongIend)));

        var trailing = ExtractPng(valid);
        trailing = [.. trailing, 0];
        Assert.False(IsValid(ReplacePng(valid, trailing)));
    }

    private static async Task<byte[]> CreateValidIcoAsync()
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
        return output.ToArray();
    }

    private static bool IsValid(byte[] ico)
    {
        using var stream = new MemoryStream(ico);
        return IconImageWriter.IsValidIco(stream);
    }

    private static byte[] ExtractPng(byte[] ico)
    {
        var entryOffset = 6 + (16 * 6);
        var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(
            ico.AsSpan(entryOffset + 8)));
        var offset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(
            ico.AsSpan(entryOffset + 12)));
        return ico.AsSpan(offset, length).ToArray();
    }

    private static byte[] ReplacePng(byte[] ico, ReadOnlySpan<byte> png)
    {
        var entryOffset = 6 + (16 * 6);
        var offset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(
            ico.AsSpan(entryOffset + 12)));
        var result = new byte[checked(offset + png.Length)];
        ico.AsSpan(0, offset).CopyTo(result);
        png.CopyTo(result.AsSpan(offset));
        BinaryPrimitives.WriteUInt32LittleEndian(
            result.AsSpan(entryOffset + 8),
            checked((uint)png.Length));
        return result;
    }

    private static int FindChunk(byte[] png, ReadOnlySpan<byte> type)
    {
        var position = 8;
        while (position <= png.Length - 12)
        {
            if (png.AsSpan(position + 4, 4).SequenceEqual(type))
            {
                return position;
            }

            position = checked(
                position + 12 + (int)ReadChunkLength(png, position));
        }

        throw new InvalidDataException("The PNG chunk was not found.");
    }

    private static uint ReadChunkLength(byte[] png, int position)
        => BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position));

    private static byte[] DecompressIdat(byte[] png)
    {
        using var compressed = new MemoryStream();
        var position = 8;
        while (position <= png.Length - 12)
        {
            var length = checked((int)ReadChunkLength(png, position));
            var data = png.AsSpan(position + 8, length);
            if (png.AsSpan(position + 4, 4).SequenceEqual("IDAT"u8))
            {
                compressed.Write(data);
            }

            position = checked(position + length + 12);
        }

        compressed.Position = 0;
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(
            compressed,
            CompressionMode.Decompress,
            leaveOpen: true))
        {
            zlib.CopyTo(output);
        }

        return output.ToArray();
    }

    private static byte[] ReplaceIdat(byte[] png, byte[] compressed)
    {
        var first = FindChunk(png, "IDAT"u8);
        var after = first;
        do
        {
            after = checked(
                after + 12 + (int)ReadChunkLength(png, after));
        }
        while (after <= png.Length - 12
            && png.AsSpan(after + 4, 4).SequenceEqual("IDAT"u8));

        using var output = new MemoryStream();
        output.Write(png.AsSpan(0, first));
        WriteChunk(output, "IDAT"u8, compressed);
        output.Write(png.AsSpan(after));
        return output.ToArray();
    }

    private static byte[] Compress(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(
            output,
            CompressionLevel.SmallestSize,
            leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

    private static byte[] CreateChunk(
        ReadOnlySpan<byte> type,
        ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        WriteChunk(output, type, data);
        return output.ToArray();
    }

    private static void WriteChunk(
        Stream output,
        ReadOnlySpan<byte> type,
        ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(
            length,
            checked((uint)data.Length));
        output.Write(length);
        output.Write(type);
        output.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(type, data));
        output.Write(crc);
    }

    private static void RewriteChunkCrc(byte[] png, int position)
    {
        var length = checked((int)ReadChunkLength(png, position));
        var type = png.AsSpan(position + 4, 4);
        var data = png.AsSpan(position + 8, length);
        BinaryPrimitives.WriteUInt32BigEndian(
            png.AsSpan(position + 8 + length),
            Crc32(type, data));
    }

    private static void AssertValidPngChunks(byte[] png)
    {
        Assert.True(png.AsSpan(0, 8).SequenceEqual(
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        var position = 8;
        var sawIhdr = false;
        var sawIdat = false;
        var sawIend = false;
        while (position <= png.Length - 12)
        {
            var length = checked((int)ReadChunkLength(png, position));
            var type = png.AsSpan(position + 4, 4);
            var data = png.AsSpan(position + 8, length);
            Assert.Equal(
                Crc32(type, data),
                BinaryPrimitives.ReadUInt32BigEndian(
                    png.AsSpan(position + 8 + length)));
            sawIhdr |= type.SequenceEqual("IHDR"u8);
            sawIdat |= type.SequenceEqual("IDAT"u8);
            if (type.SequenceEqual("IEND"u8))
            {
                Assert.Equal(0, length);
                Assert.Equal(png.Length, position + length + 12);
                sawIend = true;
            }

            position = checked(position + length + 12);
        }

        Assert.Equal(png.Length, position);
        Assert.True(sawIhdr);
        Assert.True(sawIdat);
        Assert.True(sawIend);
    }

    private static uint Crc32(
        ReadOnlySpan<byte> type,
        ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in type)
        {
            crc = Crc32Byte(crc, value);
        }

        foreach (var value in data)
        {
            crc = Crc32Byte(crc, value);
        }

        return crc ^ uint.MaxValue;
    }

    private static uint Crc32Byte(uint crc, byte value)
    {
        crc ^= value;
        for (var bit = 0; bit < 8; bit++)
        {
            crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
        }

        return crc;
    }
}
