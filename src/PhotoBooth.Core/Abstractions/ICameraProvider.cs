using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Abstractions;

public sealed record CameraFaultedEventArgs(string Reason, Exception? Exception = null);

/// <summary>
/// A source of live preview frames and still captures. Webcams, fakes and (later) DSLRs implement this
/// without any change to Core.
/// </summary>
public interface ICameraProvider : IAsyncDisposable
{
    /// <summary>Raised on a background thread for each preview frame while previewing.</summary>
    event EventHandler<ImageData>? PreviewFrame;

    /// <summary>Raised when the device disappears or stops delivering frames.</summary>
    event EventHandler<CameraFaultedEventArgs>? Faulted;

    /// <exception cref="Exceptions.CameraException">The device cannot be opened.</exception>
    Task StartPreviewAsync(CancellationToken cancellationToken = default);

    Task StopPreviewAsync();

    /// <exception cref="Exceptions.CameraException">The still could not be captured.</exception>
    Task<ImageData> CaptureStillAsync(CancellationToken cancellationToken = default);
}
