namespace PhotoBooth.Core.Models;

public enum ImageFormat
{
    /// <summary>Uncompressed 32-bit BGRA pixels, row-major, no padding.</summary>
    Bgra32,
    Png,
    Jpeg,
}

/// <summary>
/// Hardware- and UI-neutral image container. Core never decodes pixels; providers and renderers do.
/// </summary>
public sealed record ImageData(byte[] Bytes, int Width, int Height, ImageFormat Format);
