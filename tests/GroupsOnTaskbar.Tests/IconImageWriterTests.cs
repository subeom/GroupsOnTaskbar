using System.Buffers.Binary;
using GroupsOnTaskbar.App.Services;

namespace GroupsOnTaskbar.Tests;

public sealed class IconImageWriterTests
{
    [Fact]
    public async Task IsValidIco_accepts_unmodified_png_zlib_stream()
    {
        Assert.True(IsValid(await CreateValidIcoAsync()));
    }

    [Fact]
    public async Task IsValidIco_rejects_extra_valid_adler_trailer()
    {
        Assert.False(IsValid(
            AppendExtraAdlerTrailer(await CreateValidIcoAsync())));
    }

    [Fact]
    public async Task IsValidIco_rejects_byte_appended_after_zlib_adler()
    {
        var ico = MutatePngIdat(
            await CreateValidIcoAsync(),
            idat => [.. idat, 0]);

        Assert.False(IsValid(ico));
    }

    [Fact]
    public async Task IsValidIco_rejects_truncated_zlib_stream()
    {
        var ico = MutatePngIdat(
            await CreateValidIcoAsync(),
            idat => idat[..^1]);

        Assert.False(IsValid(ico));
    }

    [Fact]
    public async Task IsValidIco_rejects_corrupted_zlib_adler()
    {
        var ico = MutatePngIdat(
            await CreateValidIcoAsync(),
            idat =>
            {
                idat[^1] ^= 1;
                return idat;
            });

        Assert.False(IsValid(ico));
    }

    [Fact]
    public async Task IsValidIco_rejects_invalid_zlib_compression_method()
    {
        var ico = MutatePngIdat(
            await CreateValidIcoAsync(),
            idat =>
            {
                idat[0] = 0x79;
                MakeFcheckValid(idat);
                return idat;
            });

        Assert.False(IsValid(ico));
    }

    [Fact]
    public async Task IsValidIco_rejects_invalid_zlib_window_size()
    {
        var ico = MutatePngIdat(
            await CreateValidIcoAsync(),
            idat =>
            {
                idat[0] = 0x88;
                MakeFcheckValid(idat);
                return idat;
            });

        Assert.False(IsValid(ico));
    }

    [Fact]
    public async Task IsValidIco_rejects_invalid_zlib_fcheck()
    {
        var ico = MutatePngIdat(
            await CreateValidIcoAsync(),
            idat =>
            {
                idat[1] ^= 1;
                return idat;
            });

        Assert.False(IsValid(ico));
    }

    [Fact]
    public async Task IsValidIco_rejects_zlib_preset_dictionary()
    {
        var ico = MutatePngIdat(
            await CreateValidIcoAsync(),
            idat =>
            {
                idat[1] |= 0x20;
                MakeFcheckValid(idat);
                return idat;
            });

        Assert.False(IsValid(ico));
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

    private static byte[] MutatePngIdat(
        byte[] ico,
        Func<byte[], byte[]> mutation)
    {
        var png = ExtractPng(ico);
        var idat = ExtractIdat(png);
        return ReplacePng(ico, ReplaceIdat(png, mutation(idat)));
    }

    private static byte[] AppendExtraAdlerTrailer(byte[] ico)
        => MutatePngIdat(
            ico,
            idat =>
            {
                const int adlerLength = 4;
                var result = new byte[
                    checked(idat.Length + adlerLength)];
                idat.CopyTo(result, 0);
                idat.AsSpan(idat.Length - adlerLength)
                    .CopyTo(result.AsSpan(idat.Length));
                return result;
            });

    private static byte[] ExtractPng(byte[] ico)
    {
        var entryOffset = 6 + (16 * 6);
        var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(
            ico.AsSpan(entryOffset + 8)));
        var offset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(
            ico.AsSpan(entryOffset + 12)));
        return ico.AsSpan(offset, length).ToArray();
    }

    private static byte[] ExtractIdat(byte[] png)
    {
        using var idat = new MemoryStream();
        for (var position = 8; position <= png.Length - 12;)
        {
            var length = checked((int)ReadChunkLength(png, position));
            if (png.AsSpan(position + 4, 4).SequenceEqual("IDAT"u8))
            {
                idat.Write(png.AsSpan(position + 8, length));
            }

            position = checked(position + length + 12);
        }

        return idat.ToArray();
    }

    private static byte[] ReplaceIdat(
        byte[] png,
        ReadOnlySpan<byte> idat)
    {
        var first = FindChunk(png, "IDAT"u8);
        var after = first;
        do
        {
            after = checked(after + 12 + (int)ReadChunkLength(png, after));
        }
        while (after <= png.Length - 12
            && png.AsSpan(after + 4, 4).SequenceEqual("IDAT"u8));

        using var output = new MemoryStream();
        output.Write(png.AsSpan(0, first));
        WriteChunk(output, "IDAT"u8, idat);
        output.Write(png.AsSpan(after));
        return output.ToArray();
    }

    private static byte[] ReplacePng(
        byte[] ico,
        ReadOnlySpan<byte> png)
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
        for (var position = 8; position <= png.Length - 12;)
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

    private static void WriteChunk(
        Stream output,
        ReadOnlySpan<byte> type,
        ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);
        output.Write(type);
        output.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(type, data));
        output.Write(crc);
    }

    private static void MakeFcheckValid(byte[] idat)
    {
        var nonFcheck = idat[1] & 0xe0;
        for (var fcheck = 0; fcheck < 32; fcheck++)
        {
            var flg = (byte)(nonFcheck | fcheck);
            if (((idat[0] << 8) | flg) % 31 == 0)
            {
                idat[1] = flg;
                return;
            }
        }

        throw new InvalidOperationException(
            "The zlib header FCHECK value could not be repaired.");
    }

    private static bool IsValid(byte[] ico)
    {
        using var stream = new MemoryStream(ico);
        return IconImageWriter.IsValidIco(stream);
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
            crc = (crc >> 1) ^ (0xedb88320u & (0u - (crc & 1)));
        }

        return crc;
    }
}
