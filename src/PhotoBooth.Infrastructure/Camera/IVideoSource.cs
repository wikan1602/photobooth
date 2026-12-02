using PhotoBooth.Core.Models;

namespace PhotoBooth.Infrastructure.Camera;

/// <summary>
/// A blocking source of full-resolution BGRA frames. This is the seam that lets
/// <see cref="WebcamCameraProvider"/>'s threading, warm-up and disconnect logic be tested without a camera.
/// </summary>
public interface IVideoSource : IDisposable
{
    /// <summary>Blocks until a frame is available. Returns false when no frame could be read.</summary>
    bool TryRead(out ImageData? frame);
}

public interface IVideoSourceFactory
{
    /// <exception cref="Core.Exceptions.CameraException">The device could not be opened.</exception>
    IVideoSource Open(WebcamOptions options);
}
