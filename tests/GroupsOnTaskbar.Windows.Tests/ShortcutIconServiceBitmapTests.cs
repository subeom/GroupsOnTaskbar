using GroupsOnTaskbar.App.Services;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class ShortcutIconServiceBitmapTests
{
    [Fact]
    public void NormalizeShellBitmap_ResizesSmallRgbaWithoutBlankPixels()
    {
        const int width = 16;
        const int height = 16;
        var source = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (((y * width) + x) * 4);
                source[offset] = x < width / 2 ? (byte)0xff : (byte)0;
                source[offset + 1] = 0;
                source[offset + 2] = x < width / 2 ? (byte)0 : (byte)0xff;
                source[offset + 3] = 0xff;
            }
        }

        var normalized = ShortcutIconService.NormalizeShellBitmap(
            source,
            width,
            height);

        Assert.Equal(48 * 48 * 4, normalized.Length);
        AssertPixel(normalized, 48, 0, 0, 0xff, 0, 0, 0xff);
        AssertPixel(normalized, 48, 47, 47, 0, 0, 0xff, 0xff);
        var center = (((24 * 48) + 24) * 4);
        Assert.InRange(normalized[center], 80, 90);
        Assert.Equal(0, normalized[center + 1]);
        Assert.InRange(normalized[center + 2], 165, 175);
        Assert.Equal(0xff, normalized[center + 3]);
    }

    [Fact]
    public void NormalizeShellBitmap_RejectsMismatchedBufferLength()
    {
        var source = new byte[(16 * 16 * 4) - 1];

        Assert.Throws<ArgumentException>(
            () => ShortcutIconService.NormalizeShellBitmap(
                source,
                16,
                16));
    }

    [Fact]
    public void NormalizeShellBitmap_RejectsUnsafeNativeDimensions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ShortcutIconService.NormalizeShellBitmap([], 4097, 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ShortcutIconService.NormalizeShellBitmap([], 1, 4097));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ShortcutIconService.NormalizeShellBitmap([], 4096, 4096));
    }

    private static void AssertPixel(
        byte[] pixels,
        int width,
        int x,
        int y,
        byte red,
        byte green,
        byte blue,
        byte alpha)
    {
        var offset = (((y * width) + x) * 4);
        Assert.Equal(red, pixels[offset]);
        Assert.Equal(green, pixels[offset + 1]);
        Assert.Equal(blue, pixels[offset + 2]);
        Assert.Equal(alpha, pixels[offset + 3]);
    }
}
