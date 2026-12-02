namespace PhotoBooth.Infrastructure.Camera;

public sealed record WebcamOptions
{
    /// <summary>OpenCV device index. A machine with several cameras may need something other than 0.</summary>
    public int DeviceIndex { get; init; } = 0;

    /// <summary>Requested capture resolution; the driver may pick the closest supported mode.</summary>
    public int Width { get; init; } = 1280;

    public int Height { get; init; } = 720;

    /// <summary>Preview frames are downscaled to at most this width. Stills keep full resolution.</summary>
    public int PreviewMaxWidth { get; init; } = 640;

    public int PreviewFps { get; init; } = 20;

    /// <summary>Frames discarded after opening so auto-exposure and white balance can settle.</summary>
    public int WarmupFrames { get; init; } = 10;

    /// <summary>Consecutive failed reads before the camera is declared disconnected.</summary>
    public int MaxConsecutiveReadFailures { get; init; } = 50;

    public int ReadRetryDelayMs { get; init; } = 20;

    /// <summary>How long Stop waits for the read loop to finish before giving up on it.</summary>
    public int StopTimeoutMs { get; init; } = 5000;

    public void Validate()
    {
        Require(DeviceIndex >= 0, nameof(DeviceIndex));
        Require(Width > 0 && Height > 0, nameof(Width));
        Require(PreviewMaxWidth > 0, nameof(PreviewMaxWidth));
        Require(PreviewFps is > 0 and <= 60, nameof(PreviewFps));
        Require(WarmupFrames >= 0, nameof(WarmupFrames));
        Require(MaxConsecutiveReadFailures > 0, nameof(MaxConsecutiveReadFailures));
        Require(ReadRetryDelayMs >= 0, nameof(ReadRetryDelayMs));
        Require(StopTimeoutMs > 0, nameof(StopTimeoutMs));
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new ArgumentException($"Invalid webcam option: {name}.", name);
        }
    }
}
