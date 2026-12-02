using PhotoBooth.Core.Templates;

namespace PhotoBooth.Tests;

public class CoverCropTests
{
    [Theory]
    // source W,H   slot W,H    expected crop X,Y,W,H
    [InlineData(1280, 720, 540, 353, 89, 0, 1101, 720)]   // 16:9 photo into a 3:2-ish slot: trim the sides ((1280-1101)/2 = 89)
    [InlineData(1280, 720, 460, 330, 138, 0, 1004, 720)]
    [InlineData(1280, 720, 520, 456, 229, 0, 821, 720)]   // nearly square slot: trim a lot from the sides
    [InlineData(640, 480, 100, 100, 80, 0, 480, 480)]     // 4:3 into a square
    [InlineData(480, 640, 100, 100, 0, 80, 480, 480)]     // portrait photo into a square: trim top and bottom
    [InlineData(1280, 720, 1280, 720, 0, 0, 1280, 720)]   // same aspect ratio: no crop at all
    [InlineData(1280, 720, 64, 36, 0, 0, 1280, 720)]      // same aspect ratio at a different size
    [InlineData(100, 1000, 300, 100, 0, 483, 100, 33)]    // extreme panorama slot: 100 * 100 / 300 = 33 rows, centred at (1000-33)/2
    public void The_crop_has_the_slot_aspect_ratio_and_is_centred(
        int sw, int sh, int tw, int th, int x, int y, int w, int h)
    {
        var crop = CoverCrop.Compute(sw, sh, tw, th);

        Assert.Equal(new PixelRect(x, y, w, h), crop);
    }

    [Theory]
    [InlineData(1280, 720, 540, 353)]
    [InlineData(1920, 1080, 460, 330)]
    [InlineData(640, 480, 520, 456)]
    [InlineData(333, 777, 123, 456)]
    public void The_crop_stays_inside_the_photo_and_matches_the_slot_ratio_within_a_pixel(int sw, int sh, int tw, int th)
    {
        var crop = CoverCrop.Compute(sw, sh, tw, th);

        Assert.True(crop.X >= 0 && crop.Y >= 0 && crop.Right <= sw && crop.Bottom <= sh);
        var cropRatio = (double)crop.Width / crop.Height;
        var slotRatio = (double)tw / th;
        // One pixel of rounding on the cropped side is the most that can be lost.
        Assert.InRange(Math.Abs(cropRatio - slotRatio) / slotRatio, 0, 1.5 / Math.Min(crop.Width, crop.Height));
        // The crop is the largest possible: it touches the photo on at least one axis.
        Assert.True(crop.Width == sw || crop.Height == sh);
    }

    [Theory]
    [InlineData(0, 10, 10, 10)]
    [InlineData(10, 0, 10, 10)]
    [InlineData(10, 10, 0, 10)]
    [InlineData(10, 10, 10, -1)]
    public void Zero_or_negative_sizes_are_rejected(int sw, int sh, int tw, int th)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CoverCrop.Compute(sw, sh, tw, th));
    }
}

public class ColorParserTests
{
    [Theory]
    [InlineData("#FFF", 255, 255, 255, 255)]
    [InlineData("#f80", 255, 255, 136, 0)]
    [InlineData("#000000", 255, 0, 0, 0)]
    [InlineData("#FF9966", 255, 255, 153, 102)]
    [InlineData("#80112233", 128, 17, 34, 51)]
    [InlineData("#aBcDeF", 255, 171, 205, 239)]
    public void Valid_colours_are_parsed(string text, int a, int r, int g, int b)
    {
        Assert.True(ColorParser.TryParse(text, out var color));
        Assert.Equal(new ArgbColor((byte)a, (byte)r, (byte)g, (byte)b), color);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("FFFFFF")]
    [InlineData("#FFFF")]
    [InlineData("#FFFFF")]
    [InlineData("#1234567")]
    [InlineData("#12345678A")]
    [InlineData("#GG0000")]
    [InlineData("red")]
    public void Invalid_colours_are_rejected(string? text)
    {
        Assert.False(ColorParser.TryParse(text, out _));
    }

    [Fact]
    public void Parse_throws_a_helpful_error_for_bad_input()
    {
        var ex = Assert.Throws<FormatException>(() => ColorParser.Parse("purple"));

        Assert.Contains("purple", ex.Message, StringComparison.Ordinal);
    }
}
