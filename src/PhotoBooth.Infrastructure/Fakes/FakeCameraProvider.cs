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
    private int _captureCount;
    private CancellationTokenSource? _previewCts;

    public event EventHandler<ImageData>? PreviewFrame;

    public event EventHandler<CameraFaultedEventArgs>? Faulted;

    public bool IsPreviewing { get; private set; }

    /// <summary>Size of the stills and preview frames the fake produces.</summary>
    public int Width { get; set; } = 64;

    public int Height { get; set; } = 48;

    /// <summary>
    /// When true, previewing emits a moving test pattern (about 15 fps) so the UI can be exercised without
    /// a camera. Off by default so unit tests stay free of background activity.
    /// </summary>
    public bool EmitPreviewFrames { get; set; }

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
        if (EmitPreviewFrames)
        {
            StopPreviewLoop();
            var cts = _previewCts = new CancellationTokenSource();
            _ = Task.Run(() => PreviewLoopAsync(cts.Token), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    public Task StopPreviewAsync()
    {
        IsPreviewing = false;
        StopPreviewLoop();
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
        return CreateTestImage(shot, Width, Height);
    }

    /// <summary>Raises <see cref="Faulted"/> as if the USB cable was pulled.</summary>
    public void SimulateDisconnect(string reason = "Simulated: camera unplugged.")
    {
        IsPreviewing = false;
        StopPreviewLoop();
        Faulted?.Invoke(this, new CameraFaultedEventArgs(reason));
    }

    public ValueTask DisposeAsync()
    {
        IsPreviewing = false;
        StopPreviewLoop();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// A test pattern for one shot. The blue channel is constant per shot (so tests can tell shots apart by
    /// the first byte); red and green form a gradient so thumbnails are recognisable on screen.
    /// </summary>
    public static ImageData CreateTestImage(int shotNumber, int width = 64, int height = 48)
    {
        var bytes = new byte[width * height * 4];
        var blue = (byte)(shotNumber * 40 % 256);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                bytes[i] = blue;
                bytes[i + 1] = (byte)(255 * y / Math.Max(1, height - 1));
                bytes[i + 2] = (byte)(255 * x / Math.Max(1, width - 1));
                bytes[i + 3] = 255;
            }
        }

        return new ImageData(bytes, width, height, ImageFormat.Bgra32);
    }

    private async Task PreviewLoopAsync(CancellationToken token)
    {
        var frame = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                PreviewFrame?.Invoke(this, CreateMovingFrame(frame++));
                await Task.Delay(66, token);
            }
        }
        catch (OperationCanceledException)
        {
            // Preview stopped.
        }
    }

    private ImageData CreateMovingFrame(int frame)
    {
        var image = CreateTestImage(0, Width, Height);
        var bytes = image.Bytes;
        var barX = frame * 6 % Width;
        for (var y = 0; y < Height; y++)
        {
            for (var x = barX; x < Math.Min(Width, barX + 8); x++)
            {
                var i = (y * Width + x) * 4;
                bytes[i] = 255;
                bytes[i + 1] = 255;
                bytes[i + 2] = 255;
            }
        }

        return image;
    }

    private void StopPreviewLoop()
    {
        var cts = Interlocked.Exchange(ref _previewCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
