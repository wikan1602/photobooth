using PhotoBooth.Core.Imaging;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Tests;

public class PixelFilterTests
{
    private static byte[] OnePixel(byte r, byte g, byte b, byte a = 255) => [b, g, r, a];

    private static (byte R, byte G, byte B, byte A) Filtered(FilterType filter, byte r, byte g, byte b, byte a = 255)
    {
        var pixel = OnePixel(r, g, b, a);
        PixelFilters.Apply(filter, pixel, 1, 1);
        return (pixel[2], pixel[1], pixel[0], pixel[3]);
    }

    private static byte[] Solid(int width, int height, byte r, byte g, byte b)
    {
        var bytes = new byte[width * height * 4];
        for (var i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = b;
            bytes[i + 1] = g;
            bytes[i + 2] = r;
            bytes[i + 3] = 255;
        }

        return bytes;
    }

    // ------------------------------------------------------------------ none

    [Fact]
    public void None_leaves_every_byte_alone()
    {
        var bytes = Enumerable.Range(0, 4 * 4 * 4).Select(i => (byte)(i * 7)).ToArray();
        var copy = bytes.ToArray();

        PixelFilters.Apply(FilterType.None, bytes, 4, 4);

        Assert.Equal(copy, bytes);
    }

    // ------------------------------------------------------------------ black and white

    [Theory]
    [InlineData(255, 0, 0, 76)]      // 0.299 * 255
    [InlineData(0, 255, 0, 150)]     // 0.587 * 255
    [InlineData(0, 0, 255, 29)]      // 0.114 * 255
    [InlineData(255, 255, 255, 255)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(128, 128, 128, 128)]
    public void Black_and_white_uses_rec_601_luma_for_all_three_channels(byte r, byte g, byte b, byte expected)
    {
        var (fr, fg, fb, _) = Filtered(FilterType.BlackAndWhite, r, g, b);

        Assert.Equal((expected, expected, expected), (fr, fg, fb));
    }

    [Fact]
    public void Black_and_white_leaves_every_pixel_grey_and_keeps_alpha()
    {
        var bytes = Enumerable.Range(0, 8 * 8 * 4).Select(i => (byte)(i * 13 + 5)).ToArray();
        for (var i = 3; i < bytes.Length; i += 4)
        {
            bytes[i] = 200;
        }

        PixelFilters.Apply(FilterType.BlackAndWhite, bytes, 8, 8);

        for (var i = 0; i < bytes.Length; i += 4)
        {
            Assert.Equal(bytes[i], bytes[i + 1]);
            Assert.Equal(bytes[i], bytes[i + 2]);
            Assert.Equal(200, bytes[i + 3]);
        }
    }

    // ------------------------------------------------------------------ sepia

    [Fact]
    public void Sepia_of_white_is_a_warm_off_white_with_clamped_channels()
    {
        // R: 1.351 and G: 1.203 clamp to 255; B: 0.937 * 255 = 239.
        Assert.Equal(((byte)255, (byte)255, (byte)239, (byte)255), Filtered(FilterType.Sepia, 255, 255, 255));
    }

    [Fact]
    public void Sepia_of_black_stays_black()
    {
        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), Filtered(FilterType.Sepia, 0, 0, 0));
    }

    [Fact]
    public void Sepia_of_mid_grey_is_warmer_than_grey()
    {
        var (r, g, b, _) = Filtered(FilterType.Sepia, 128, 128, 128);

        Assert.True(r > g && g > b, $"expected R > G > B, got {r},{g},{b}");
        Assert.Equal(173, r); // 128 * (0.393 + 0.769 + 0.189) = 172.9, rounded
    }

    [Fact]
    public void Sepia_keeps_alpha()
    {
        Assert.Equal(77, Filtered(FilterType.Sepia, 10, 20, 30, 77).A);
    }

    // ------------------------------------------------------------------ vintage

    [Fact]
    public void Vintage_darkens_the_corners_compared_with_the_centre()
    {
        const int size = 21;
        var bytes = Solid(size, size, 160, 160, 160);

        PixelFilters.Apply(FilterType.Vintage, bytes, size, size);

        var centre = bytes[(10 * size + 10) * 4 + 2];
        var corner = bytes[2];
        Assert.True(centre > corner + 20, $"centre {centre} should be clearly brighter than corner {corner}");
    }

    [Fact]
    public void Vintage_lifts_the_blacks_in_the_middle_of_the_picture()
    {
        const int size = 21;
        var bytes = Solid(size, size, 0, 0, 0);

        PixelFilters.Apply(FilterType.Vintage, bytes, size, size);

        Assert.True(bytes[(10 * size + 10) * 4 + 2] >= 20, "faded blacks should no longer be pure black");
    }

    [Fact]
    public void Vintage_never_pushes_white_above_255_and_keeps_alpha()
    {
        const int size = 9;
        var bytes = Solid(size, size, 255, 255, 255);

        PixelFilters.Apply(FilterType.Vintage, bytes, size, size);

        for (var i = 0; i < bytes.Length; i += 4)
        {
            Assert.Equal(255, bytes[i + 3]);
        }

        Assert.True(bytes[(4 * size + 4) * 4 + 2] <= 255);
    }

    [Fact]
    public void Vintage_is_warm_red_over_blue_in_the_centre()
    {
        const int size = 9;
        var bytes = Solid(size, size, 128, 128, 128);

        PixelFilters.Apply(FilterType.Vintage, bytes, size, size);

        var centre = (4 * size + 4) * 4;
        Assert.True(bytes[centre + 2] > bytes[centre], "red should exceed blue");
    }

    [Fact]
    public void Vintage_is_symmetric_left_to_right()
    {
        const int size = 15;
        var bytes = Solid(size, size, 120, 130, 140);

        PixelFilters.Apply(FilterType.Vintage, bytes, size, size);

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size / 2; x++)
            {
                var left = (y * size + x) * 4;
                var right = (y * size + (size - 1 - x)) * 4;
                Assert.Equal(bytes[left + 2], bytes[right + 2]);
            }
        }
    }

    [Fact]
    public void Vintage_works_on_one_pixel_and_one_row_images()
    {
        PixelFilters.Apply(FilterType.Vintage, OnePixel(50, 60, 70), 1, 1);
        PixelFilters.Apply(FilterType.Vintage, Solid(7, 1, 50, 60, 70), 7, 1);
        PixelFilters.Apply(FilterType.Vintage, Solid(1, 7, 50, 60, 70), 1, 7);
    }

    // ------------------------------------------------------------------ guards

    [Theory]
    [InlineData(0, 4, 0)]
    [InlineData(4, 4, 10)]
    [InlineData(-1, 4, 16)]
    public void A_buffer_of_the_wrong_size_is_rejected(int width, int height, int length)
    {
        Assert.Throws<ArgumentException>(() => PixelFilters.Apply(FilterType.Sepia, new byte[length], width, height));
    }

    [Fact]
    public void An_unknown_filter_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PixelFilters.Apply((FilterType)99, new byte[4], 1, 1));
    }
}
