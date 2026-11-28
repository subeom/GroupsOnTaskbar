using System.Buffers.Binary;
using System.IO.Compression;
#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
#endif

namespace GroupsOnTaskbar.App.Services;

public static class IconImageWriter
{
    private static readonly int[] IcoSizes =
    [
        16, 24, 32, 48, 64, 128, 256
    ];

    public static async Task WriteIcoAsync(
        string outputPath,
        ReadOnlyMemory<byte> rgbaPixels,
        int width,
        int height,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ValidatePixels(rgbaPixels, width, height);

        var fullPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException(
                "The icon output path must have a parent directory.",
                nameof(outputPath));
        Directory.CreateDirectory(outputDirectory);

        await using var stream = new FileStream(
            fullPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            FileOptions.Asynchronous);
        await WriteIcoAsync(
            stream,
            rgbaPixels,
            width,
            height,
            cancellationToken);
    }

    public static async Task WriteIcoAsync(
        Stream output,
        ReadOnlyMemory<byte> rgbaPixels,
        int width,
        int height,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ValidatePixels(rgbaPixels, width, height);

        var images = new List<byte[]>(IcoSizes.Length);
        foreach (var size in IcoSizes)
        {
            var resized = width == size && height == size
                ? rgbaPixels.ToArray()
                : ResizeRgba(rgbaPixels.Span, width, height, size, size);
            images.Add(size == 256
                ? await EncodePngAsync(
                    resized,
                    size,
                    size,
                    cancellationToken)
                : EncodeIcoDib(resized, size, size));
        }

        var header = new byte[6 + (16 * images.Count)];
        BinaryPrimitives.WriteUInt16LittleEndian(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(
            header.AsSpan(4),
            (ushort)images.Count);
        var imageOffset = header.Length;
        for (var index = 0; index < images.Count; index++)
        {
            var size = IcoSizes[index];
            var image = images[index];
            var entryOffset = 6 + (16 * index);
            header[entryOffset] = (byte)(size == 256 ? 0 : size);
            header[entryOffset + 1] = (byte)(size == 256 ? 0 : size);
            header[entryOffset + 2] = 0;
            header[entryOffset + 3] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(
                header.AsSpan(entryOffset + 4),
                1);
            BinaryPrimitives.WriteUInt16LittleEndian(
                header.AsSpan(entryOffset + 6),
                32);
            BinaryPrimitives.WriteUInt32LittleEndian(
                header.AsSpan(entryOffset + 8),
                checked((uint)image.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(
                header.AsSpan(entryOffset + 12),
                checked((uint)imageOffset));
            imageOffset += image.Length;
        }

        await output.WriteAsync(header, cancellationToken);
        foreach (var image in images)
        {
            await output.WriteAsync(image, cancellationToken);
        }

        await output.FlushAsync(cancellationToken);
    }

    public static async Task<byte[]> EncodePngAsync(
        ReadOnlyMemory<byte> rgbaPixels,
        int width,
        int height,
        CancellationToken cancellationToken = default)
    {
#if WINDOWS
        ValidatePixels(rgbaPixels, width, height);
        cancellationToken.ThrowIfCancellationRequested();
        using var bitmap = new SoftwareBitmap(
            BitmapPixelFormat.Rgba8,
            width,
            height,
            BitmapAlphaMode.Straight);
        bitmap.CopyFromBuffer(rgbaPixels.ToArray().AsBuffer());
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(
            BitmapEncoder.PngEncoderId,
            stream).AsTask(cancellationToken);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync().AsTask(cancellationToken);

        var png = new byte[checked((int)stream.Size)];
        stream.Seek(0);
        using var reader = new DataReader(stream);
        var bytesRead = await reader.LoadAsync(
            (uint)png.Length).AsTask(cancellationToken);
        if (bytesRead != png.Length)
        {
            throw new IOException(
                "The encoded PNG could not be read in full.");
        }

        reader.ReadBytes(png);
        return png;
#else
        return await EncodePngPortableAsync(
            rgbaPixels,
            width,
            height,
            cancellationToken);
#endif
    }

#if !WINDOWS
    private static async Task<byte[]> EncodePngPortableAsync(
        ReadOnlyMemory<byte> rgbaPixels,
        int width,
        int height,
        CancellationToken cancellationToken)
    {
        ValidatePixels(rgbaPixels, width, height);

        using var output = new MemoryStream();
        await output.WriteAsync(
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 },
            cancellationToken);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, checked((uint)width));
        BinaryPrimitives.WriteUInt32BigEndian(
            ihdr.AsSpan(4),
            checked((uint)height));
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WritePngChunk(output, "IHDR"u8, ihdr);

        using var uncompressed = new MemoryStream();
        var pixels = rgbaPixels.Span;
        var rowSize = checked(width * 4);
        for (var y = 0; y < height; y++)
        {
            uncompressed.WriteByte(0);
            uncompressed.Write(pixels.Slice(y * rowSize, rowSize));
        }

        using var compressed = new MemoryStream();
        uncompressed.Position = 0;
        using (var zlib = new ZLibStream(
            compressed,
            CompressionLevel.SmallestSize,
            leaveOpen: true))
        {
            await uncompressed.CopyToAsync(zlib, cancellationToken);
        }

        WritePngChunk(output, "IDAT"u8, compressed.ToArray());
        WritePngChunk(output, "IEND"u8, []);
        return output.ToArray();
    }
#endif

    public static bool IsValidIco(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            return IsValidIco(stream);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool IsValidIco(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek || stream.Length < 22)
        {
            return false;
        }

        try
        {
            stream.Position = 0;
            Span<byte> header = stackalloc byte[6];
            if (stream.Read(header) != header.Length
                || BinaryPrimitives.ReadUInt16LittleEndian(header) != 0
                || BinaryPrimitives.ReadUInt16LittleEndian(header[2..]) != 1)
            {
                return false;
            }

            var count = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
            if (count != IcoSizes.Length || stream.Length < 6 + (16L * count))
            {
                return false;
            }

            var foundSizes = new HashSet<int>();
            var images = new List<(int Size, uint Length, uint Offset)>(
                count);
            Span<byte> entry = stackalloc byte[16];
            for (var index = 0; index < count; index++)
            {
                if (stream.Read(entry) != entry.Length)
                {
                    return false;
                }

                var width = entry[0] == 0 ? 256 : entry[0];
                var height = entry[1] == 0 ? 256 : entry[1];
                var imageLength = BinaryPrimitives.ReadUInt32LittleEndian(
                    entry[8..]);
                var imageOffset = BinaryPrimitives.ReadUInt32LittleEndian(
                    entry[12..]);
                if (width != height
                    || BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]) != 1
                    || BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]) != 32
                    || !IcoSizes.Contains(width)
                    || imageLength == 0
                    || imageOffset > stream.Length
                    || imageLength > stream.Length - imageOffset)
                {
                    return false;
                }

                foundSizes.Add(width);
                images.Add((width, imageLength, imageOffset));
            }

            if (!foundSizes.SetEquals(IcoSizes))
            {
                return false;
            }

            Span<byte> bitmapHeader = stackalloc byte[40];
            var directoryEnd = 6 + (16L * count);
            foreach (var image in images)
            {
                if (image.Offset < directoryEnd)
                {
                    return false;
                }

                stream.Position = image.Offset;
                if (image.Size == 256)
                {
                    if (!IsValidPngFrame(
                        stream,
                        image.Length,
                        image.Size,
                        image.Size))
                    {
                        return false;
                    }

                    continue;
                }

                var expectedLength = 40
                    + (image.Size * image.Size * 4)
                    + ((((image.Size + 31) / 32) * 4) * image.Size);
                if (image.Length != expectedLength)
                {
                    return false;
                }

                if (stream.Read(bitmapHeader) != bitmapHeader.Length
                    || BinaryPrimitives.ReadUInt32LittleEndian(
                        bitmapHeader) != 40
                    || BinaryPrimitives.ReadInt32LittleEndian(
                        bitmapHeader[4..]) != image.Size
                    || BinaryPrimitives.ReadInt32LittleEndian(
                        bitmapHeader[8..]) != image.Size * 2
                    || BinaryPrimitives.ReadUInt16LittleEndian(
                        bitmapHeader[12..]) != 1
                    || BinaryPrimitives.ReadUInt16LittleEndian(
                        bitmapHeader[14..]) != 32
                    || BinaryPrimitives.ReadUInt32LittleEndian(
                        bitmapHeader[16..]) != 0)
                {
                    return false;
                }
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsValidPngFrame(
        Stream stream,
        uint imageLength,
        int expectedWidth,
        int expectedHeight)
    {
        if (expectedWidth <= 0
            || expectedHeight <= 0
            || imageLength > int.MaxValue
            || stream.Position > stream.Length
            || imageLength > stream.Length - stream.Position)
        {
            return false;
        }

        var frame = new byte[checked((int)imageLength)];
        var frameOffset = 0;
        while (frameOffset < frame.Length)
        {
            var read = stream.Read(
                frame,
                frameOffset,
                frame.Length - frameOffset);
            if (read == 0)
            {
                return false;
            }

            frameOffset += read;
        }

        ReadOnlySpan<byte> signature =
            [137, 80, 78, 71, 13, 10, 26, 10];
        if (frame.Length < signature.Length
            || !frame.AsSpan(0, signature.Length).SequenceEqual(signature))
        {
            return false;
        }

        using var idat = new MemoryStream();
        var position = signature.Length;
        var sawChunk = false;
        var sawIhdr = false;
        var sawPlte = false;
        var sawIdat = false;
        var idatSequenceEnded = false;
        var sawIend = false;
        while (position < frame.Length)
        {
            if (position > frame.Length - 12)
            {
                return false;
            }

            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(
                frame.AsSpan(position));
            position += 4;
            if (chunkLength > int.MaxValue
                || chunkLength > frame.Length - position - 8)
            {
                return false;
            }

            var dataLength = checked((int)chunkLength);
            var type = frame.AsSpan(position, 4);
            position += 4;
            var data = frame.AsSpan(position, dataLength);
            var storedCrc = BinaryPrimitives.ReadUInt32BigEndian(
                frame.AsSpan(position + dataLength));
            if (!IsValidPngChunkType(type)
                || storedCrc != Crc32(type, data))
            {
                return false;
            }

            var isIhdr = type.SequenceEqual("IHDR"u8);
            var isPlte = type.SequenceEqual("PLTE"u8);
            var isIdat = type.SequenceEqual("IDAT"u8);
            var isIend = type.SequenceEqual("IEND"u8);
            if (!sawChunk && !isIhdr)
            {
                return false;
            }

            sawChunk = true;
            if (isIhdr)
            {
                if (sawIhdr
                    || dataLength != 13
                    || BinaryPrimitives.ReadUInt32BigEndian(data)
                        != expectedWidth
                    || BinaryPrimitives.ReadUInt32BigEndian(data[4..])
                        != expectedHeight
                    || data[8] != 8
                    || data[9] != 6
                    || data[10] != 0
                    || data[11] != 0
                    || data[12] != 0)
                {
                    return false;
                }

                sawIhdr = true;
            }
            else if (isPlte)
            {
                if (sawPlte
                    || sawIdat
                    || dataLength < 3
                    || dataLength > 768
                    || dataLength % 3 != 0)
                {
                    return false;
                }

                sawPlte = true;
            }
            else if (isIdat)
            {
                if (idatSequenceEnded)
                {
                    return false;
                }

                idat.Write(data);
                sawIdat = true;
            }
            else if (isIend)
            {
                if (dataLength != 0
                    || !sawIdat
                    || position + dataLength + 4 != frame.Length)
                {
                    return false;
                }

                sawIend = true;
            }
            else if ((type[0] & 0x20) == 0)
            {
                return false;
            }

            if (!isIdat && sawIdat && !isIend)
            {
                idatSequenceEnded = true;
            }

            position += dataLength + 4;
            if (sawIend && position != frame.Length)
            {
                return false;
            }
        }

        if (!sawIhdr || !sawIdat || !sawIend)
        {
            return false;
        }

        var compressed = idat.ToArray();
        if (compressed.Length < 6)
        {
            return false;
        }

        var cmf = compressed[0];
        var flg = compressed[1];
        if ((cmf & 0x0f) != 8
            || (cmf >> 4) > 7
            || (((cmf << 8) | flg) % 31) != 0
            || (flg & 0x20) != 0)
        {
            return false;
        }

        var storedAdler = BinaryPrimitives.ReadUInt32BigEndian(
            compressed.AsSpan(compressed.Length - 4));
        var rowLength = checked(1L + (checked((long)expectedWidth) * 4));
        var expectedLength = checked(rowLength * expectedHeight);
        if (expectedLength >= int.MaxValue)
        {
            return false;
        }

        var scanlines = new byte[checked((int)expectedLength + 1)];
        try
        {
            using var compressedInput = new SingleByteInputStream(compressed);
            using var zlib = new ZLibStream(
                compressedInput,
                CompressionMode.Decompress,
                leaveOpen: true);
            var actualLength = 0;
            while (actualLength < scanlines.Length)
            {
                var read = zlib.Read(
                    scanlines,
                    actualLength,
                    scanlines.Length - actualLength);
                if (read == 0)
                {
                    break;
                }

                actualLength += read;
            }

            if (actualLength != expectedLength
                || compressedInput.BytesRead != compressed.Length)
            {
                return false;
            }
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (OverflowException)
        {
            return false;
        }

        if (storedAdler != Adler32(
                scanlines.AsSpan(0, checked((int)expectedLength))))
        {
            return false;
        }

        var stride = checked((int)rowLength);
        for (var row = 0; row < expectedHeight; row++)
        {
            if (scanlines[row * stride] > 4)
            {
                return false;
            }
        }

        return true;
    }

    private sealed class SingleByteInputStream(byte[] compressed) : Stream
    {
        public int BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => compressed.Length;

        public override long Position
        {
            get => BytesRead;
            set => throw new NotSupportedException();
        }

        public override void Flush()
            => throw new NotSupportedException();

        public override int Read(
            byte[] buffer,
            int offset,
            int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty || BytesRead >= compressed.Length)
            {
                return 0;
            }

            buffer[0] = compressed[BytesRead];
            BytesRead++;
            return 1;
        }

        public override int ReadByte()
        {
            if (BytesRead >= compressed.Length)
            {
                return -1;
            }

            return compressed[BytesRead++];
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();
    }

    private static bool IsValidPngChunkType(ReadOnlySpan<byte> type)
    {
        foreach (var value in type)
        {
            if (value is not (>= (byte)'A' and <= (byte)'Z')
                and not (>= (byte)'a' and <= (byte)'z'))
            {
                return false;
            }
        }

        return (type[2] & 0x20) == 0;
    }

    private static uint Adler32(ReadOnlySpan<byte> data)
    {
        const uint modulus = 65521;
        var a = 1u;
        var b = 0u;
        foreach (var value in data)
        {
            a = (a + value) % modulus;
            b = (b + a) % modulus;
        }

        return (b << 16) | a;
    }

    public static byte[] ResizeRgba(
        ReadOnlySpan<byte> source,
        int sourceWidth,
        int sourceHeight,
        int targetWidth,
        int targetHeight)
    {
        ValidateDimensions(sourceWidth, sourceHeight);
        ValidateDimensions(targetWidth, targetHeight);
        if (source.Length != PixelBufferLength(
                sourceWidth,
                sourceHeight))
        {
            throw new ArgumentException(
                "The RGBA buffer length does not match its dimensions.",
                nameof(source));
        }

        if (sourceWidth == targetWidth && sourceHeight == targetHeight)
        {
            return source.ToArray();
        }

        var target = new byte[targetWidth * targetHeight * 4];
        var scaleX = (double)sourceWidth / targetWidth;
        var scaleY = (double)sourceHeight / targetHeight;

        for (var y = 0; y < targetHeight; y++)
        {
            var sourceY = ((y + 0.5) * scaleY) - 0.5;
            var y0 = Math.Max(0, (int)Math.Floor(sourceY));
            var y1 = Math.Min(sourceHeight - 1, y0 + 1);
            var yMix = Clamp01(sourceY - y0);

            for (var x = 0; x < targetWidth; x++)
            {
                var sourceX = ((x + 0.5) * scaleX) - 0.5;
                var x0 = Math.Max(0, (int)Math.Floor(sourceX));
                var x1 = Math.Min(sourceWidth - 1, x0 + 1);
                var xMix = Clamp01(sourceX - x0);
                var outputOffset = ((y * targetWidth) + x) * 4;

                var alpha00 = Sample(source, x0, y0, sourceWidth, 3) / 255d;
                var alpha10 = Sample(source, x1, y0, sourceWidth, 3) / 255d;
                var alpha01 = Sample(source, x0, y1, sourceWidth, 3) / 255d;
                var alpha11 = Sample(source, x1, y1, sourceWidth, 3) / 255d;
                var alpha = Bilinear(alpha00, alpha10, alpha01, alpha11, xMix, yMix);

                for (var channel = 0; channel < 3; channel++)
                {
                    var c00 = Sample(source, x0, y0, sourceWidth, channel) * alpha00;
                    var c10 = Sample(source, x1, y0, sourceWidth, channel) * alpha10;
                    var c01 = Sample(source, x0, y1, sourceWidth, channel) * alpha01;
                    var c11 = Sample(source, x1, y1, sourceWidth, channel) * alpha11;
                    var premultiplied = Bilinear(
                        c00,
                        c10,
                        c01,
                        c11,
                        xMix,
                        yMix);
                    target[outputOffset + channel] = alpha > 0
                        ? (byte)Math.Round(premultiplied / alpha)
                        : (byte)0;
                }

                target[outputOffset + 3] = (byte)Math.Round(alpha * 255);
            }
        }

        return target;
    }

    private static double Bilinear(
        double topLeft,
        double topRight,
        double bottomLeft,
        double bottomRight,
        double xMix,
        double yMix)
    {
        var top = topLeft + ((topRight - topLeft) * xMix);
        var bottom = bottomLeft + ((bottomRight - bottomLeft) * xMix);
        return top + ((bottom - top) * yMix);
    }

    private static int Sample(
        ReadOnlySpan<byte> pixels,
        int x,
        int y,
        int width,
        int channel)
        => pixels[(((y * width) + x) * 4) + channel];

    private static byte[] EncodeIcoDib(byte[] rgbaPixels, int width, int height)
    {
        var xorStride = checked(width * 4);
        var maskStride = checked(((width + 31) / 32) * 4);
        var imageLength = 40 + (xorStride * height) + (maskStride * height);
        var image = new byte[imageLength];
        BinaryPrimitives.WriteUInt32LittleEndian(image, 40);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(
            image.AsSpan(8),
            checked(height * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(14), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(16), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(
            image.AsSpan(20),
            checked((uint)(xorStride * height)));
        var pixelOffset = 40;
        for (var targetY = 0; targetY < height; targetY++)
        {
            var sourceY = height - 1 - targetY;
            var sourceRow = sourceY * xorStride;
            var targetRow = pixelOffset + (targetY * xorStride);
            for (var x = 0; x < width; x++)
            {
                var sourceOffset = sourceRow + (x * 4);
                var targetOffset = targetRow + (x * 4);
                image[targetOffset] = rgbaPixels[sourceOffset + 2];
                image[targetOffset + 1] = rgbaPixels[sourceOffset + 1];
                image[targetOffset + 2] = rgbaPixels[sourceOffset];
                image[targetOffset + 3] = rgbaPixels[sourceOffset + 3];
            }
        }

        return image;
    }

#if !WINDOWS
    private static void WritePngChunk(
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
        var crc = Crc32(type, data);
        Span<byte> checksum = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(checksum, crc);
        output.Write(checksum);
    }
#endif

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
            crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xEDB88320u : 0);
        }

        return crc;
    }

    private static void ValidatePixels(
        ReadOnlyMemory<byte> pixels,
        int width,
        int height)
    {
        ValidateDimensions(width, height);
        if (pixels.Length != PixelBufferLength(width, height))
        {
            throw new ArgumentException(
                "The RGBA buffer length does not match its dimensions.",
                nameof(pixels));
        }
    }

    private static void ValidateDimensions(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
        {
            throw new ArgumentOutOfRangeException(
                width <= 0 || width > 4096 ? nameof(width) : nameof(height),
                "Image dimensions must be between 1 and 4096 pixels.");
        }
    }

    private static long PixelBufferLength(int width, int height)
        => checked((long)width * height * 4);

    private static double Clamp01(double value)
        => Math.Clamp(value, 0, 1);
}
