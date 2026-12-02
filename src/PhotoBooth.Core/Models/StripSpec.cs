namespace PhotoBooth.Core.Models;

/// <summary>Physical and pixel size of the finished photo strip (2 x 6 inch at 300 DPI).</summary>
public static class StripSpec
{
    public const double WidthInches = 2.0;
    public const double HeightInches = 6.0;
    public const int Dpi = 300;
    public const int PixelWidth = 600;
    public const int PixelHeight = 1800;
}
