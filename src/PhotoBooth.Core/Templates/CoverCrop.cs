namespace PhotoBooth.Core.Templates;

public static class CoverCrop
{
    /// <summary>
    /// The part of a <paramref name="sourceWidth"/> x <paramref name="sourceHeight"/> photo that fills a
    /// <paramref name="targetWidth"/> x <paramref name="targetHeight"/> slot without distortion: the largest
    /// centred rectangle with the slot's aspect ratio.
    /// </summary>
    public static PixelRect Compute(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0 || targetHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "All dimensions must be positive.");
        }

        // Compare aspect ratios with integer cross-multiplication to avoid floating-point error.
        long sourceCross = (long)sourceWidth * targetHeight;
        long targetCross = (long)targetWidth * sourceHeight;

        int cropWidth;
        int cropHeight;
        if (sourceCross > targetCross)
        {
            // Source is wider than the slot: trim the sides.
            cropHeight = sourceHeight;
            cropWidth = (int)Math.Min(sourceWidth, Math.Round((double)sourceHeight * targetWidth / targetHeight));
        }
        else
        {
            // Source is taller (or equal): trim top and bottom.
            cropWidth = sourceWidth;
            cropHeight = (int)Math.Min(sourceHeight, Math.Round((double)sourceWidth * targetHeight / targetWidth));
        }

        cropWidth = Math.Max(1, cropWidth);
        cropHeight = Math.Max(1, cropHeight);
        return new PixelRect((sourceWidth - cropWidth) / 2, (sourceHeight - cropHeight) / 2, cropWidth, cropHeight);
    }
}
