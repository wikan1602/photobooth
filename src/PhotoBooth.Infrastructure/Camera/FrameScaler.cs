using System.Runtime.InteropServices;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Infrastructure.Camera;

public static class FrameScaler
{
    /// <summary>
    /// Cheap integer decimation (every n-th pixel) used for live preview. Returns the original frame when it
    /// is already small enough. Not meant for final output quality.
    /// </summary>
    public static ImageData DownscaleToMaxWidth(ImageData source, int maxWidth)
    {
        if (source.Format != ImageFormat.Bgra32)
        {
            throw new ArgumentException("Only raw BGRA frames can be downscaled.", nameof(source));
        }

        if (maxWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxWidth));
        }

        if (source.Width <= maxWidth)
        {
            return source;
        }

        var factor = (source.Width + maxWidth - 1) / maxWidth;
        var width = Math.Max(1, source.Width / factor);
        var height = Math.Max(1, source.Height / factor);
        var target = new byte[width * height * 4];

        ReadOnlySpan<uint> from = MemoryMarshal.Cast<byte, uint>(source.Bytes.AsSpan());
        Span<uint> to = MemoryMarshal.Cast<byte, uint>(target.AsSpan());
        for (var y = 0; y < height; y++)
        {
            var sourceRow = y * factor * source.Width;
            var targetRow = y * width;
            for (var x = 0; x < width; x++)
            {
                to[targetRow + x] = from[sourceRow + x * factor];
            }
        }

        return new ImageData(target, width, height, ImageFormat.Bgra32);
    }
}
