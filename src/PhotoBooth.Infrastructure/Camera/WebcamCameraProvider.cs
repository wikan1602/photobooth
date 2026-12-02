using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Infrastructure.Camera;

/// <summary>
/// Webcam provider built on an <see cref="IVideoSource"/>. While previewing, a dedicated thread reads frames
/// as fast as the device delivers them, keeps the newest one for stills, and raises downscaled, throttled
/// preview frames. Stopping the preview releases the device (privacy light off).
/// </summary>
public sealed class WebcamCameraProvider : ICameraProvider
{
    private readonly IVideoSourceFactory _factory;
    private readonly WebcamOptions _options;
    private readonly ILogger<WebcamCameraProvider> _logger;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);

    private CancellationTokenSource? _loopCts;
    private Task? _loop;
    private ImageData? _latest;
    private long _sequence;

    public WebcamCameraProvider(IVideoSourceFactory factory, WebcamOptions options, ILogger<WebcamCameraProvider> logger)
    {
        options.Validate();
        _factory = factory;
        _options = options;
        _logger = logger;
    }

    public event EventHandler<ImageData>? PreviewFrame;

    public event EventHandler<CameraFaultedEventArgs>? Faulted;

    public bool IsRunning
    {
        get
        {
            var loop = Volatile.Read(ref _loop);
            return loop is not null && !loop.IsCompleted;
        }
    }

    public async Task StartPreviewAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (IsRunning)
            {
                return;
            }

            CleanUpFinishedLoop();
            cancellationToken.ThrowIfCancellationRequested();

            // Opening a webcam can take a second or more; keep it off the caller's (UI) thread.
            var opening = Task.Run(() => _factory.Open(_options), CancellationToken.None);
            IVideoSource source;
            try
            {
                source = await opening.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _ = opening.ContinueWith(
                    t => t.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                throw;
            }
            catch (CameraException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CameraException($"Camera {_options.DeviceIndex} could not be opened.", ex);
            }

            Volatile.Write(ref _latest, null);
            Interlocked.Exchange(ref _sequence, 0);
            _loopCts = new CancellationTokenSource();
            var token = _loopCts.Token;
            Volatile.Write(
                ref _loop,
                Task.Factory.StartNew(() => ReadLoop(source, token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            _logger.LogInformation("Webcam {Index} preview started", _options.DeviceIndex);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task StopPreviewAsync()
    {
        await _lifecycle.WaitAsync();
        try
        {
            var loop = _loop;
            if (loop is null)
            {
                return;
            }

            _loopCts?.Cancel();
            try
            {
                await loop.WaitAsync(TimeSpan.FromMilliseconds(_options.StopTimeoutMs));
            }
            catch (TimeoutException)
            {
                _logger.LogWarning("The webcam read loop did not stop within {Timeout} ms", _options.StopTimeoutMs);
            }

            if (loop.IsCompleted)
            {
                CleanUpFinishedLoop();
            }

            _logger.LogInformation("Webcam {Index} preview stopped", _options.DeviceIndex);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Returns the first frame that arrives after the call, so a shot never shows a stale moment.</summary>
    public async Task<ImageData> CaptureStillAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var loop = Volatile.Read(ref _loop);
        if (loop is null || loop.IsCompleted)
        {
            throw new CameraException("The camera is not running.");
        }

        var startSequence = Interlocked.Read(ref _sequence);
        while (true)
        {
            if (Interlocked.Read(ref _sequence) > startSequence && Volatile.Read(ref _latest) is { } frame)
            {
                return frame;
            }

            if (loop.IsCompleted)
            {
                throw new CameraException("The camera stopped before a still could be captured.");
            }

            await Task.Delay(5, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopPreviewAsync();
        _lifecycle.Dispose();
    }

    private void ReadLoop(IVideoSource source, CancellationToken token)
    {
        var failures = 0;
        var warmupLeft = _options.WarmupFrames;
        var previewIntervalMs = 1000.0 / _options.PreviewFps;
        var clock = Stopwatch.StartNew();
        var lastPreviewMs = double.NegativeInfinity;

        try
        {
            while (!token.IsCancellationRequested)
            {
                ImageData? frame = null;
                var ok = false;
                try
                {
                    ok = source.TryRead(out frame);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Reading a webcam frame threw");
                }

                if (!ok || frame is null)
                {
                    if (++failures >= _options.MaxConsecutiveReadFailures)
                    {
                        RaiseFaulted($"The camera stopped delivering frames ({failures} failed reads in a row).", null);
                        return;
                    }

                    token.WaitHandle.WaitOne(_options.ReadRetryDelayMs);
                    continue;
                }

                failures = 0;
                if (warmupLeft > 0)
                {
                    warmupLeft--;
                    continue;
                }

                Volatile.Write(ref _latest, frame);
                Interlocked.Increment(ref _sequence);

                if (PreviewFrame is not null && clock.Elapsed.TotalMilliseconds - lastPreviewMs >= previewIntervalMs)
                {
                    lastPreviewMs = clock.Elapsed.TotalMilliseconds;
                    RaisePreview(FrameScaler.DownscaleToMaxWidth(frame, _options.PreviewMaxWidth));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The webcam read loop crashed");
            RaiseFaulted("The camera read loop crashed.", ex);
        }
        finally
        {
            try
            {
                source.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Releasing the webcam failed");
            }
        }
    }

    private void RaisePreview(ImageData frame)
    {
        try
        {
            PreviewFrame?.Invoke(this, frame);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A preview frame handler threw");
        }
    }

    private void RaiseFaulted(string reason, Exception? exception)
    {
        _logger.LogError(exception, "Webcam {Index} faulted: {Reason}", _options.DeviceIndex, reason);
        try
        {
            Faulted?.Invoke(this, new CameraFaultedEventArgs(reason, exception));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A camera fault handler threw");
        }
    }

    // Caller holds _lifecycle and the loop is not running.
    private void CleanUpFinishedLoop()
    {
        _loopCts?.Dispose();
        _loopCts = null;
        Volatile.Write(ref _loop, null);
        Volatile.Write(ref _latest, null);
    }
}
