using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhotoBooth.Core.Models;

namespace PhotoBooth.App.Imaging;

public static class ImageConversion
{
    /// <summary>
    /// Converts Core's image container to a frozen bitmap, which is safe to build on a background thread
    /// and hand to the UI thread.
    /// </summary>
    public static BitmapSource ToBitmapSource(ImageData image)
    {
        BitmapSource result;
        if (image.Format == ImageFormat.Bgra32)
        {
            result = BitmapSource.Create(
                image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Bytes, image.Width * 4);
        }
        else
        {
            using var stream = new MemoryStream(image.Bytes);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            result = decoder.Frames[0];
        }

        result.Freeze();
        return result;
    }
}
