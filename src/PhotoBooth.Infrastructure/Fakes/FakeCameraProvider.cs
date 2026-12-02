using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Infrastructure.Fakes;

/// <summary>
/// Camera stand-in for tests and for running the app without hardware. Each capture returns a small,
/// distinct BGRA test pattern; failures can be scripted.
/// </summary>
public sealed class FakeCameraProvider : ICameraProvider
{
    public const int FrameWidth = 64;
    public const int FrameHeight = 48;

    private int _captureCount;

    public event EventHandler<ImageData>? PreviewFrame;

    public event EventHandler<CameraFaultedEventArgs>? Faulted;

    public bool IsPreviewing { get; private set; }

    public int CaptureCount => Volatile.Read(ref _captureCount);

    /// <summary>When true, the next stills throw <see cref="CameraException"/>.</summary>
    public bool FailOnCapture { get; set; }

    /// <summary>When true, <see cref="StartPreviewAsync"/> throws <see cref="CameraException"/>.</summary>
    public bool FailOnStart { get; set; }

    /// <summary>When true, captures never complete (until cancelled) to exercise the capture timeout.</summary>
    public bool HangOnCapture { get; set; }

    public Task StartPreviewAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailOnStart)
        {
            throw new CameraException("Simulated: camera could not be opened.");
        }

        IsPreviewing = true;
        return Task.CompletedTask;
    }

    public Task StopPreviewAsync()
    {
        IsPreviewing = false;
        return Task.CompletedTask;
    }

    public async Task<ImageData> CaptureStillAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailOnCapture)
        {
            throw new CameraException("Simulated: capture failed.");
        }

        if (HangOnCapture)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        var shot = Interlocked.Increment(ref _captureCount);
        return CreateTestImage(shot);
    }

    /// <summary>Raises <see cref="Faulted"/> as if the USB cable was pulled.</summary>
    public void SimulateDisconnect(string reason = "Simulated: camera unplugged.")
    {
        IsPreviewing = false;
        Faulted?.Invoke(this, new CameraFaultedEventArgs(reason));
    }

    public ValueTask DisposeAsync()
    {
        IsPreviewing = false;
        return ValueTask.CompletedTask;
    }

    /// <summary>A flat colour that depends on the shot number, so tests can tell shots apart.</summary>
    public static ImageData CreateTestImage(int shotNumber)
    {
        var bytes = new byte[FrameWidth * FrameHeight * 4];
        var blue = (byte)(shotNumber * 40 % 256);
        var green = (byte)(shotNumber * 70 % 256);
        var red = (byte)(shotNumber * 110 % 256);
        for (var i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = blue;
            bytes[i + 1] = green;
            bytes[i + 2] = red;
            bytes[i + 3] = 255;
        }

        return new ImageData(bytes, FrameWidth, FrameHeight, ImageFormat.Bgra32);
    }

    // PreviewFrame is part of the interface; the fake raises no frames in M1.
    internal void RaisePreviewFrame(ImageData frame) => PreviewFrame?.Invoke(this, frame);
}
