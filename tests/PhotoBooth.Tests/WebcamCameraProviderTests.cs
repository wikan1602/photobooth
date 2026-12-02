using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Session;
using PhotoBooth.Infrastructure.Camera;
using PhotoBooth.Infrastructure.Fakes;
using PhotoBooth.Tests.Helpers;

namespace PhotoBooth.Tests;

public class WebcamCameraProviderTests
{
    private static WebcamCameraProvider Create(ScriptedVideoSourceFactory factory, WebcamOptions? options = null) =>
        new(factory, options ?? FastOptions(), NullLogger<WebcamCameraProvider>.Instance);

    private static WebcamOptions FastOptions() => new()
    {
        WarmupFrames = 0,
        PreviewFps = 60,
        PreviewMaxWidth = 640,
        MaxConsecutiveReadFailures = 5,
        ReadRetryDelayMs = 1,
        StopTimeoutMs = 2000,
    };

    // ------------------------------------------------------------------ preview

    [Fact]
    public async Task Preview_raises_frames_and_stops_cleanly()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);
        var frames = new List<ImageData>();
        camera.PreviewFrame += (_, f) => { lock (frames) { frames.Add(f); } };

        await camera.StartPreviewAsync();
        await TestWait.UntilAsync(() => { lock (frames) { return frames.Count >= 3; } }, "preview frames");
        await camera.StopPreviewAsync();

        Assert.False(camera.IsRunning);
        Assert.Single(factory.Opened);
        Assert.True(factory.Opened[0].IsDisposed, "the device must be released when the preview stops");
    }

    [Fact]
    public async Task Preview_frames_are_downscaled_but_stills_keep_full_resolution()
    {
        var factory = new ScriptedVideoSourceFactory(_ => new ScriptedVideoSource(width: 64, height: 48));
        var options = FastOptions() with { PreviewMaxWidth = 16 };
        await using var camera = Create(factory, options);
        ImageData? preview = null;
        camera.PreviewFrame += (_, f) => preview ??= f;

        await camera.StartPreviewAsync();
        await TestWait.UntilAsync(() => preview is not null, "a preview frame");
        var still = await camera.CaptureStillAsync();

        Assert.Equal(16, preview!.Width);
        Assert.Equal(12, preview.Height);
        Assert.Equal(64, still.Width);
        Assert.Equal(48, still.Height);
    }

    [Fact]
    public async Task Preview_is_throttled_to_the_configured_frame_rate()
    {
        var factory = new ScriptedVideoSourceFactory(_ => new ScriptedVideoSource(frameIntervalMs: 1));
        var options = FastOptions() with { PreviewFps = 10 };
        await using var camera = Create(factory, options);
        var count = 0;
        camera.PreviewFrame += (_, _) => Interlocked.Increment(ref count);

        await camera.StartPreviewAsync();
        await Task.Delay(500);
        await camera.StopPreviewAsync();

        // 10 fps for half a second is about 5 preview frames, while the source delivers far more
        // (Windows sleeps in ~15 ms steps, so roughly 30 frames here).
        Assert.InRange(count, 2, 9);
        Assert.True(
            factory.Opened[0].FramesRead >= count * 2,
            $"source delivered {factory.Opened[0].FramesRead} frames for {count} preview frames");
    }

    [Fact]
    public async Task Starting_twice_keeps_one_device_open()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);

        await camera.StartPreviewAsync();
        await camera.StartPreviewAsync();

        Assert.Single(factory.Opened);
    }

    [Fact]
    public async Task Preview_can_be_restarted_after_stopping()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);

        await camera.StartPreviewAsync();
        await camera.StopPreviewAsync();
        await camera.StartPreviewAsync();
        var still = await camera.CaptureStillAsync();

        Assert.NotNull(still);
        Assert.Equal(2, factory.Opened.Count);
        Assert.True(factory.Opened[0].IsDisposed);
        Assert.False(factory.Opened[1].IsDisposed);
    }

    [Fact]
    public async Task Stopping_without_starting_is_harmless()
    {
        await using var camera = Create(new ScriptedVideoSourceFactory());

        await camera.StopPreviewAsync();
        await camera.StopPreviewAsync();

        Assert.False(camera.IsRunning);
    }

    // ------------------------------------------------------------------ stills

    [Fact]
    public async Task Warm_up_frames_are_discarded()
    {
        var factory = new ScriptedVideoSourceFactory();
        var options = FastOptions() with { WarmupFrames = 5 };
        await using var camera = Create(factory, options);

        await camera.StartPreviewAsync();
        var still = await camera.CaptureStillAsync();

        Assert.True(TestFrames.IdOf(still) >= 5, $"first usable frame had id {TestFrames.IdOf(still)}");
    }

    [Fact]
    public async Task A_still_is_always_newer_than_the_moment_it_was_requested()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);
        var lastSeen = -1;
        camera.PreviewFrame += (_, f) => Volatile.Write(ref lastSeen, TestFrames.IdOf(f));

        await camera.StartPreviewAsync();
        await TestWait.UntilAsync(() => Volatile.Read(ref lastSeen) >= 3, "some frames to flow");

        for (var i = 0; i < 5; i++)
        {
            // A frame that was already being read when we asked may still be delivered; anything older may not.
            var inFlight = factory.Opened[0].FramesRead - 1;
            var still = await camera.CaptureStillAsync();
            Assert.True(TestFrames.IdOf(still) >= inFlight, $"still {TestFrames.IdOf(still)} was staler than frame {inFlight}");
        }
    }

    [Fact]
    public async Task Capturing_without_a_running_preview_fails_with_a_camera_exception()
    {
        await using var camera = Create(new ScriptedVideoSourceFactory());

        await Assert.ThrowsAsync<CameraException>(() => camera.CaptureStillAsync());
    }

    [Fact]
    public async Task Capture_honours_cancellation()
    {
        var factory = new ScriptedVideoSourceFactory(_ => new ScriptedVideoSource(frameIntervalMs: 200));
        await using var camera = Create(factory);
        await camera.StartPreviewAsync();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => camera.CaptureStillAsync(cts.Token));
    }

    // ------------------------------------------------------------------ failures

    [Fact]
    public async Task A_device_that_cannot_be_opened_throws_a_camera_exception_and_can_be_retried()
    {
        var factory = new ScriptedVideoSourceFactory { FailToOpen = true };
        await using var camera = Create(factory);

        await Assert.ThrowsAsync<CameraException>(() => camera.StartPreviewAsync());
        Assert.False(camera.IsRunning);

        factory.FailToOpen = false;
        await camera.StartPreviewAsync();
        Assert.True(camera.IsRunning);
    }

    [Fact]
    public async Task An_unexpected_exception_while_opening_becomes_a_camera_exception()
    {
        var factory = new ThrowingFactory();
        await using var camera = new WebcamCameraProvider(factory, FastOptions(), NullLogger<WebcamCameraProvider>.Instance);

        var ex = await Assert.ThrowsAsync<CameraException>(() => camera.StartPreviewAsync());

        Assert.IsType<DllNotFoundException>(ex.InnerException);
    }

    [Fact]
    public async Task Unplugging_the_camera_raises_one_fault_and_releases_the_device()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);
        var faults = new List<CameraFaultedEventArgs>();
        camera.Faulted += (_, e) => { lock (faults) { faults.Add(e); } };
        await camera.StartPreviewAsync();
        await camera.CaptureStillAsync();

        factory.Opened[0].Unplug();
        await TestWait.UntilAsync(() => { lock (faults) { return faults.Count > 0; } }, "the fault event");
        await TestWait.UntilAsync(() => factory.Opened[0].IsDisposed, "the device to be released");
        await Task.Delay(50);

        lock (faults)
        {
            Assert.Single(faults);
        }

        Assert.False(camera.IsRunning);
        await Assert.ThrowsAsync<CameraException>(() => camera.CaptureStillAsync());
    }

    [Fact]
    public async Task Unplugging_while_a_capture_is_waiting_fails_the_capture()
    {
        var factory = new ScriptedVideoSourceFactory(_ => new ScriptedVideoSource(frameIntervalMs: 2));
        await using var camera = Create(factory);
        await camera.StartPreviewAsync();
        await camera.CaptureStillAsync();
        factory.Opened[0].Unplug();

        await Assert.ThrowsAsync<CameraException>(async () =>
        {
            for (var i = 0; i < 1000; i++)
            {
                await camera.CaptureStillAsync();
                await Task.Delay(2);
            }
        });
    }

    [Fact]
    public async Task Camera_can_be_started_again_after_a_fault()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);
        var faulted = false;
        camera.Faulted += (_, _) => faulted = true;
        await camera.StartPreviewAsync();
        factory.Opened[0].Unplug();
        await TestWait.UntilAsync(() => faulted, "the fault");
        await TestWait.UntilAsync(() => !camera.IsRunning, "the loop to end");

        await camera.StopPreviewAsync();
        await camera.StartPreviewAsync();
        var still = await camera.CaptureStillAsync();

        Assert.NotNull(still);
        Assert.Equal(2, factory.Opened.Count);
    }

    [Fact]
    public async Task A_throwing_preview_handler_does_not_kill_the_camera()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);
        camera.PreviewFrame += (_, _) => throw new InvalidOperationException("UI bug");

        await camera.StartPreviewAsync();
        var still = await camera.CaptureStillAsync();

        Assert.NotNull(still);
        Assert.True(camera.IsRunning);
    }

    [Fact]
    public async Task Disposing_releases_the_device()
    {
        var factory = new ScriptedVideoSourceFactory();
        var camera = Create(factory);
        await camera.StartPreviewAsync();

        await camera.DisposeAsync();

        Assert.True(factory.Opened[0].IsDisposed);
    }

    [Fact]
    public void Invalid_options_are_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            new WebcamCameraProvider(new ScriptedVideoSourceFactory(), new WebcamOptions { PreviewFps = 0 }, NullLogger<WebcamCameraProvider>.Instance));
    }

    // ------------------------------------------------------------------ with the controller

    [Fact]
    public async Task Controller_runs_a_full_capture_and_retake_on_the_webcam_provider()
    {
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);
        using var controller = CreateController(camera);

        Assert.True(await controller.StartSessionAsync());
        await controller.ConfirmPaymentAsync(null);

        Assert.Equal(SessionState.Review, controller.State);
        Assert.All(controller.Shots, s => Assert.NotNull(s));
        var ids = controller.Shots.Select(s => TestFrames.IdOf(s!)).ToArray();
        Assert.Equal(ids.OrderBy(i => i), ids);
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.False(camera.IsRunning, "the camera is released after the shots are taken");

        var shotsBefore = controller.Shots.ToArray();
        Assert.True(await controller.RetakeAsync([1]));

        Assert.Equal(SessionState.Review, controller.State);
        Assert.Equal(2, factory.Opened.Count);
        Assert.Equal(ids[0], TestFrames.IdOf(controller.Shots[0]!));
        Assert.NotSame(shotsBefore[1], controller.Shots[1]);
        Assert.Same(shotsBefore[0], controller.Shots[0]);
        Assert.Same(shotsBefore[2], controller.Shots[2]);
    }

    [Fact]
    public async Task Controller_returns_to_idle_when_the_webcam_cannot_be_opened()
    {
        var factory = new ScriptedVideoSourceFactory { FailToOpen = true };
        await using var camera = Create(factory);
        using var controller = CreateController(camera);

        await controller.StartSessionAsync();
        await controller.ConfirmPaymentAsync(null);

        Assert.Equal(SessionState.Idle, controller.State);
        Assert.Equal(SessionOutcome.CameraDisconnected, controller.LastOutcome);
    }

    [Fact]
    public async Task Controller_returns_to_idle_when_the_webcam_is_unplugged_during_capture()
    {
        // Frames flow, then the device dies while the countdown is running.
        var factory = new ScriptedVideoSourceFactory();
        await using var camera = Create(factory);
        var settings = new BoothSettings { ShotCount = 3, CountdownSeconds = 1, CaptureTimeoutSeconds = 5 };
        using var controller = CreateController(camera, settings, TimeProvider.System);

        await controller.StartSessionAsync();
        var capture = controller.ConfirmPaymentAsync(null);
        await TestWait.UntilAsync(() => camera.IsRunning, "preview to start");
        factory.Opened[0].Unplug();
        await capture.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SessionState.Idle, controller.State);
        Assert.Equal(SessionOutcome.CameraDisconnected, controller.LastOutcome);
        await TestWait.UntilAsync(() => factory.Opened[0].IsDisposed, "the device to be released");
    }

    private static SessionController CreateController(ICameraProvider camera, BoothSettings? settings = null, TimeProvider? time = null) =>
        new(
            camera,
            new FakePrinterService(),
            new MockPaymentProvider(),
            new FakeStripRenderer(),
            settings ?? new BoothSettings { ShotCount = 3, CountdownSeconds = 0 },
            time ?? TimeProvider.System,
            NullLogger<SessionController>.Instance);

    private sealed class ThrowingFactory : IVideoSourceFactory
    {
        public IVideoSource Open(WebcamOptions options) => throw new DllNotFoundException("OpenCvSharpExtern.dll");
    }
}
