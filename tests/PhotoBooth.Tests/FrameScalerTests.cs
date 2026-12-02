using PhotoBooth.Core.Models;
using PhotoBooth.Infrastructure.Camera;
using PhotoBooth.Infrastructure.Fakes;

namespace PhotoBooth.Tests;

public class FrameScalerTests
{
    [Fact]
    public void Small_frames_are_returned_unchanged()
    {
        var frame = FakeCameraProvider.CreateTestImage(1, 320, 240);

        var result = FrameScaler.DownscaleToMaxWidth(frame, 640);

        Assert.Same(frame, result);
    }

    [Theory]
    [InlineData(1280, 720, 640, 640, 360)]
    [InlineData(1920, 1080, 640, 640, 360)]
    [InlineData(1280, 720, 500, 426, 240)]
    [InlineData(100, 50, 10, 10, 5)]
    public void Frames_are_decimated_by_a_whole_factor_and_keep_their_aspect_ratio(
        int width, int height, int maxWidth, int expectedWidth, int expectedHeight)
    {
        var frame = new ImageData(new byte[width * height * 4], width, height, ImageFormat.Bgra32);

        var result = FrameScaler.DownscaleToMaxWidth(frame, maxWidth);

        Assert.Equal(expectedWidth, result.Width);
        Assert.Equal(expectedHeight, result.Height);
        Assert.Equal(expectedWidth * expectedHeight * 4, result.Bytes.Length);
        Assert.True(result.Width <= maxWidth);
    }

    [Fact]
    public void Pixels_are_sampled_from_the_expected_source_positions()
    {
        // 4x2 image, each pixel's blue byte is its index; factor 2 keeps pixels (0,0) and (2,0).
        var bytes = new byte[4 * 2 * 4];
        for (var p = 0; p < 8; p++)
        {
            bytes[p * 4] = (byte)p;
        }

        var result = FrameScaler.DownscaleToMaxWidth(new ImageData(bytes, 4, 2, ImageFormat.Bgra32), 2);

        Assert.Equal(2, result.Width);
        Assert.Equal(1, result.Height);
        Assert.Equal(0, result.Bytes[0]);
        Assert.Equal(2, result.Bytes[4]);
    }

    [Fact]
    public void Encoded_images_cannot_be_downscaled_this_way()
    {
        var png = new ImageData(new byte[10], 100, 100, ImageFormat.Png);

        Assert.Throws<ArgumentException>(() => FrameScaler.DownscaleToMaxWidth(png, 10));
    }
}
