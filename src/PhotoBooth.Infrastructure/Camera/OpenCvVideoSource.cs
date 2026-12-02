using System.Runtime.InteropServices;
using OpenCvSharp;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Infrastructure.Camera;

/// <summary>Opens webcams through OpenCV's DirectShow backend, which is the most reliable one on Windows.</summary>
public sealed class OpenCvVideoSourceFactory : IVideoSourceFactory
{
    public IVideoSource Open(WebcamOptions options)
    {
        var capture = new VideoCapture(options.DeviceIndex, VideoCaptureAPIs.DSHOW);
        try
        {
            if (!capture.IsOpened())
            {
                throw new CameraException($"Camera {options.DeviceIndex} could not be opened. Is it in use or unplugged?");
            }

            // MJPG gives much higher frame rates than raw YUY2 at 720p over USB 2.
            capture.FourCC = "MJPG";
            capture.Set(VideoCaptureProperties.FrameWidth, options.Width);
            capture.Set(VideoCaptureProperties.FrameHeight, options.Height);
            return new OpenCvVideoSource(capture);
        }
        catch
        {
            capture.Dispose();
            throw;
        }
    }
}

internal sealed class OpenCvVideoSource : IVideoSource
{
    private readonly VideoCapture _capture;
    private readonly Mat _raw = new();
    private readonly Mat _bgra = new();

    public OpenCvVideoSource(VideoCapture capture) => _capture = capture;

    public bool TryRead(out ImageData? frame)
    {
        frame = null;
        if (!_capture.Read(_raw) || _raw.Empty())
        {
            return false;
        }

        var conversion = _raw.Channels() switch
        {
            3 => ColorConversionCodes.BGR2BGRA,
            1 => ColorConversionCodes.GRAY2BGRA,
            _ => (ColorConversionCodes?)null,
        };

        if (conversion is null)
        {
            if (_raw.Channels() != 4)
            {
                return false;
            }

            _raw.CopyTo(_bgra);
        }
        else
        {
            Cv2.CvtColor(_raw, _bgra, conversion.Value);
        }

        var bytes = new byte[_bgra.Width * _bgra.Height * 4];
        Marshal.Copy(_bgra.Data, bytes, 0, bytes.Length);
        frame = new ImageData(bytes, _bgra.Width, _bgra.Height, ImageFormat.Bgra32);
        return true;
    }

    public void Dispose()
    {
        _capture.Release();
        _capture.Dispose();
        _raw.Dispose();
        _bgra.Dispose();
    }
}
