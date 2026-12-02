using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Imaging;

/// <summary>
/// Photo filters on raw BGRA pixels, written in plain managed code so they behave identically everywhere and
/// can be unit-tested without an imaging library. The alpha channel is never changed.
/// </summary>
public static class PixelFilters
{
    /// <param name="bgra">Tightly packed BGRA pixels, <c>width * height * 4</c> bytes.</param>
    public static void Apply(FilterType filter, Span<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length != width * height * 4)
        {
            throw new ArgumentException("The buffer must hold exactly width * height BGRA pixels.", nameof(bgra));
        }

        switch (filter)
        {
            case FilterType.None:
                break;
            case FilterType.BlackAndWhite:
                ApplyBlackAndWhite(bgra);
                break;
            case FilterType.Sepia:
                ApplySepia(bgra);
                break;
            case FilterType.Vintage:
                ApplyVintage(bgra, width, height);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(filter), filter, "Unknown filter.");
        }
    }

    /// <summary>Rec. 601 luma, the usual weighting for "black and white".</summary>
    public static byte Luma(byte r, byte g, byte b) => (byte)((299 * r + 587 * g + 114 * b + 500) / 1000);

    private static void ApplyBlackAndWhite(Span<byte> bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var y = Luma(bgra[i + 2], bgra[i + 1], bgra[i]);
            bgra[i] = y;
            bgra[i + 1] = y;
            bgra[i + 2] = y;
        }
    }

    private static void ApplySepia(Span<byte> bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            Sepia(bgra[i + 2], bgra[i + 1], bgra[i], out var r, out var g, out var b);
            bgra[i] = ToByte(b);
            bgra[i + 1] = ToByte(g);
            bgra[i + 2] = ToByte(r);
        }
    }

    /// <summary>
    /// Faded, warm look: half sepia, blacks lifted and whites softened, with the corners darkened.
    /// </summary>
    private static void ApplyVintage(Span<byte> bgra, int width, int height)
    {
        var cx = (width - 1) / 2.0;
        var cy = (height - 1) / 2.0;
        for (var y = 0; y < height; y++)
        {
            var dy = cy > 0 ? (y - cy) / cy : 0;
            for (var x = 0; x < width; x++)
            {
                var dx = cx > 0 ? (x - cx) / cx : 0;
                var distance = (dx * dx + dy * dy) / 2.0; // 0 in the centre, 1 in the corners
                var vignette = 1.0 - 0.45 * distance;

                var i = (y * width + x) * 4;
                double r = bgra[i + 2];
                double g = bgra[i + 1];
                double b = bgra[i];
                Sepia(bgra[i + 2], bgra[i + 1], bgra[i], out var sr, out var sg, out var sb);

                r = Fade(r * 0.45 + Math.Min(sr, 255) * 0.55) * vignette;
                g = Fade(g * 0.45 + Math.Min(sg, 255) * 0.55) * vignette;
                b = Fade(b * 0.45 + Math.Min(sb, 255) * 0.55) * vignette;

                bgra[i] = ToByte(b);
                bgra[i + 1] = ToByte(g);
                bgra[i + 2] = ToByte(r);
            }
        }
    }

    private static double Fade(double value) => value * 0.88 + 22;

    private static void Sepia(byte r, byte g, byte b, out double sr, out double sg, out double sb)
    {
        sr = 0.393 * r + 0.769 * g + 0.189 * b;
        sg = 0.349 * r + 0.686 * g + 0.168 * b;
        sb = 0.272 * r + 0.534 * g + 0.131 * b;
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
}
