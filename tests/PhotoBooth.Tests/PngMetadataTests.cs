using System.Buffers.Binary;
using System.Text;
using PhotoBooth.Infrastructure.Rendering;
using PhotoBooth.Tests.Helpers;
using SkiaSharp;

namespace PhotoBooth.Tests;

public class PngMetadataTests
{
    private static byte[] SamplePng() => ImageHelpers.SolidPng(30, 20, SKColors.CornflowerBlue);

    [Fact]
    public void A_plain_skia_png_declares_no_physical_size()
    {
        Assert.False(PngMetadata.TryReadDpi(SamplePng(), out _, out _));
    }

    [Theory]
    [InlineData(300)]
    [InlineData(72)]
    [InlineData(96)]
    [InlineData(600)]
    public void The_dpi_round_trips(int dpi)
    {
        var png = PngMetadata.WithDpi(SamplePng(), dpi);

        Assert.True(PngMetadata.TryReadDpi(png, out var x, out var y));
        Assert.Equal((dpi, dpi), (x, y));
    }

    [Fact]
    public void The_image_still_decodes_and_keeps_its_pixels()
    {
        var png = PngMetadata.WithDpi(SamplePng(), 300);

        using var bitmap = ImageHelpers.Decode(png);

        Assert.Equal((30, 20), (bitmap.Width, bitmap.Height));
        ImageHelpers.AssertPixel(bitmap, 10, 10, SKColors.CornflowerBlue.Red, SKColors.CornflowerBlue.Green, SKColors.CornflowerBlue.Blue, 0);
    }

    [Fact]
    public void Setting_the_dpi_twice_leaves_exactly_one_physical_size_chunk()
    {
        var png = PngMetadata.WithDpi(PngMetadata.WithDpi(SamplePng(), 72), 300);

        Assert.Equal(1, ChunkTypes(png).Count(t => t == "pHYs"));
        Assert.True(PngMetadata.TryReadDpi(png, out var x, out _));
        Assert.Equal(300, x);
    }

    [Fact]
    public void The_chunk_sits_right_after_the_header_and_the_file_still_ends_with_iend()
    {
        var types = ChunkTypes(PngMetadata.WithDpi(SamplePng(), 300));

        Assert.Equal("IHDR", types[0]);
        Assert.Equal("pHYs", types[1]);
        Assert.Equal("IEND", types[^1]);
    }

    [Fact]
    public void The_chunk_crc_matches_an_independent_calculation()
    {
        var png = PngMetadata.WithDpi(SamplePng(), 300);
        var offset = 8;
        while (offset < png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            var type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == "pHYs")
            {
                var stored = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8 + length, 4));
                Assert.Equal(ReferenceCrc32(png.AsSpan(offset + 4, 4 + length)), stored);
                return;
            }

            offset += 12 + length;
        }

        Assert.Fail("no pHYs chunk found");
    }

    [Fact]
    public void Two_hundred_and_ninety_nine_point_something_dpi_is_stored_as_pixels_per_metre()
    {
        var png = PngMetadata.WithDpi(SamplePng(), 300);

        var types = ChunkTypes(png);
        var offset = 8 + 25; // signature + IHDR chunk (4 length + 4 type + 13 data + 4 crc)
        Assert.Equal("pHYs", types[1]);
        Assert.Equal(11811u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8, 4))); // 300 / 0.0254
        Assert.Equal(1, png[offset + 16]);
    }

    [Fact]
    public void Bad_input_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => PngMetadata.WithDpi([1, 2, 3], 300));
        Assert.Throws<ArgumentException>(() => PngMetadata.WithDpi(SamplePng().Take(40).ToArray(), 300));
        Assert.Throws<ArgumentOutOfRangeException>(() => PngMetadata.WithDpi(SamplePng(), 0));
    }

    private static List<string> ChunkTypes(byte[] png)
    {
        var types = new List<string>();
        var offset = 8;
        while (offset + 12 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            types.Add(Encoding.ASCII.GetString(png, offset + 4, 4));
            offset += 12 + length;
        }

        return types;
    }

    // Bit-by-bit CRC-32 (polynomial 0xEDB88320), deliberately unlike the table-driven code under test.
    private static uint ReferenceCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
