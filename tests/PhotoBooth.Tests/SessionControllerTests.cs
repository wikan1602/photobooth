using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Session;
using PhotoBooth.Tests.Helpers;
using Microsoft.Extensions.Logging.Abstractions;

namespace PhotoBooth.Tests;

public class SessionControllerTests
{
    // ------------------------------------------------------------------ happy path

    [Fact]
    public async Task Full_happy_path_prints_one_strip_and_returns_to_idle_as_completed()
    {
        using var h = new BoothHarness();

        await h.ToPreviewAsync(new StripSelection("classic", FilterType.Sepia));
        Assert.True(await h.Controller.PrintAsync());
        Assert.Equal(SessionState.ThankYou, h.State);

        h.Time.Advance(TimeSpan.FromSeconds(8));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.Completed, h.Controller.LastOutcome);

        var job = Assert.Single(h.Printer.Jobs);
        Assert.Equal(2.0, job.WidthInches);
        Assert.Equal(6.0, job.HeightInches);
        Assert.Equal(300, job.Dpi);
        Assert.Equal(600, job.Strip.Width);
        Assert.Equal(1800, job.Strip.Height);

        var summary = Assert.Single(h.Summaries);
        Assert.True(summary.Paid);
        Assert.Equal(SessionOutcome.Completed, summary.Outcome);
        Assert.Equal(h.Settings.PriceMinor, summary.AmountMinor);
        Assert.Equal(3, summary.ShotsTaken);
        Assert.Equal(new StripSelection("classic", FilterType.Sepia), summary.Selection);
    }

    [Fact]
    public async Task Capturing_takes_the_configured_number_of_distinct_shots()
    {
        using var h = new BoothHarness(new BoothSettings { ShotCount = 4, CountdownSeconds = 0 });
        var captured = new List<int>();
        h.Controller.ShotCaptured += (_, e) => captured.Add(e.Index);

        await h.ToReviewAsync();

        Assert.Equal([0, 1, 2, 3], captured);
        Assert.Equal(4, h.Controller.Shots.Count);
        Assert.All(h.Controller.Shots, s => Assert.NotNull(s));
        Assert.Equal(4, h.Controller.Shots.Select(s => s!.Bytes[0]).Distinct().Count());
    }

    [Fact]
    public async Task Countdown_ticks_down_before_every_shot()
    {
        using var h = new BoothHarness(new BoothSettings { ShotCount = 3, CountdownSeconds = 3 });
        var ticks = new List<int>();
        h.Controller.CountdownTick += (_, s) => ticks.Add(s);

        await h.ToAwaitingPaymentAsync();
        var capture = h.Controller.ConfirmPaymentAsync(null);
        await TestWait.PumpAsync(h.Time, capture, TimeSpan.FromSeconds(1));

        Assert.Equal(SessionState.Review, h.State);
        Assert.Equal([3, 2, 1, 0, 3, 2, 1, 0, 3, 2, 1, 0], ticks);
    }

    [Fact]
    public async Task Starting_twice_is_rejected()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();

        Assert.False(await h.Controller.StartSessionAsync());
        Assert.Equal(SessionState.AwaitingPayment, h.State);
    }

    // ------------------------------------------------------------------ payment

    [Fact]
    public async Task Declined_payment_keeps_the_session_waiting_and_can_be_retried()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Payments.Decline = true;

        var declined = await h.Controller.ConfirmPaymentAsync("0000");

        Assert.Equal(PaymentStatus.Declined, declined.Status);
        Assert.Equal(SessionState.AwaitingPayment, h.State);
        Assert.Equal(0, h.Camera.CaptureCount);

        h.Payments.Decline = false;
        var confirmed = await h.Controller.ConfirmPaymentAsync("1234");

        Assert.Equal(PaymentStatus.Confirmed, confirmed.Status);
        Assert.Equal(SessionState.Review, h.State);
    }

    [Fact]
    public async Task Capture_never_starts_without_a_confirmed_payment()
    {
        using var h = new BoothHarness();

        var result = await h.Controller.ConfirmPaymentAsync("1234");

        Assert.Equal(PaymentStatus.Declined, result.Status);
        Assert.Equal(SessionState.Idle, h.State);
        Assert.False(h.Camera.IsPreviewing);
    }

    [Fact]
    public async Task Payment_request_failure_returns_to_idle()
    {
        using var h = new BoothHarness();
        h.Payments.ThrowOnRequest = true;

        Assert.False(await h.Controller.StartSessionAsync());

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.UnhandledError, h.Controller.LastOutcome);
    }

    [Fact]
    public async Task Payment_confirmation_failure_returns_to_idle_unpaid()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Payments.ThrowOnConfirm = true;

        var result = await h.Controller.ConfirmPaymentAsync("1234");

        Assert.Equal(PaymentStatus.Declined, result.Status);
        Assert.Equal(SessionState.Idle, h.State);
        Assert.False(Assert.Single(h.Summaries).Paid);
    }

    // ------------------------------------------------------------------ camera failures

    [Fact]
    public async Task Capture_failure_returns_to_idle_with_camera_outcome()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Camera.FailOnCapture = true;

        await h.Controller.ConfirmPaymentAsync(null);

        Assert.Equal(SessionState.Idle, h.State);
        var summary = Assert.Single(h.Summaries);
        Assert.Equal(SessionOutcome.CameraDisconnected, summary.Outcome);
        Assert.True(summary.Paid);
        Assert.False(h.Camera.IsPreviewing);
    }

    [Fact]
    public async Task Camera_that_cannot_start_returns_to_idle()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Camera.FailOnStart = true;

        await h.Controller.ConfirmPaymentAsync(null);

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.CameraDisconnected, h.Controller.LastOutcome);
    }

    [Fact]
    public async Task Camera_unplugged_mid_capture_returns_to_idle_and_does_not_hang()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Camera.HangOnCapture = true;

        var capture = h.Controller.ConfirmPaymentAsync(null);
        await TestWait.UntilAsync(() => h.Camera.IsPreviewing, "preview to start");
        h.Camera.SimulateDisconnect();
        await capture.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.CameraDisconnected, h.Controller.LastOutcome);
    }

    [Fact]
    public async Task Camera_that_stops_answering_is_abandoned_after_the_capture_timeout()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Camera.HangOnCapture = true;

        var capture = h.Controller.ConfirmPaymentAsync(null);
        await TestWait.PumpAsync(h.Time, capture, TimeSpan.FromSeconds(16));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.CameraDisconnected, h.Controller.LastOutcome);
    }

    [Fact]
    public async Task Camera_fault_outside_capturing_does_not_end_the_session()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();

        h.Camera.SimulateDisconnect();

        Assert.Equal(SessionState.Review, h.State);
    }

    // ------------------------------------------------------------------ review and retake

    [Fact]
    public async Task Retaking_one_shot_replaces_only_that_shot()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();
        var before = h.Controller.Shots.ToArray();

        Assert.True(await h.Controller.RetakeAsync([1]));

        var after = h.Controller.Shots;
        Assert.Equal(SessionState.Review, h.State);
        Assert.Same(before[0], after[0]);
        Assert.NotSame(before[1], after[1]);
        Assert.Same(before[2], after[2]);
    }

    [Fact]
    public async Task Retaking_all_replaces_every_shot()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();
        var before = h.Controller.Shots.ToArray();

        Assert.True(await h.Controller.RetakeAsync());

        var after = h.Controller.Shots;
        for (var i = 0; i < before.Length; i++)
        {
            Assert.NotSame(before[i], after[i]);
        }

        Assert.Equal(SessionState.Review, h.State);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public async Task Retaking_a_shot_that_does_not_exist_is_rejected(int index)
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();

        Assert.False(await h.Controller.RetakeAsync([index]));
        Assert.Equal(SessionState.Review, h.State);
    }

    [Fact]
    public async Task Retake_failure_returns_to_idle()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();
        h.Camera.FailOnCapture = true;

        await h.Controller.RetakeAsync([0]);

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.CameraDisconnected, h.Controller.LastOutcome);
    }

    // ------------------------------------------------------------------ selection and preview

    [Fact]
    public async Task Selecting_renders_a_preview_with_all_shots()
    {
        using var h = new BoothHarness();

        await h.ToPreviewAsync(new StripSelection("polaroid", FilterType.Vintage));

        Assert.Equal(1, h.Renderer.RenderCount);
        Assert.Equal(3, h.Renderer.LastShotCount);
        Assert.Equal(new StripSelection("polaroid", FilterType.Vintage), h.Renderer.LastSelection);
        Assert.NotNull(h.Controller.PreviewStrip);
    }

    [Fact]
    public async Task Guest_can_go_back_and_choose_a_different_filter()
    {
        using var h = new BoothHarness();
        await h.ToPreviewAsync(new StripSelection("classic", FilterType.None));

        Assert.True(h.Controller.BackToSelection());
        Assert.True(await h.Controller.SelectAsync(new StripSelection("classic", FilterType.BlackAndWhite)));

        Assert.Equal(SessionState.Preview, h.State);
        Assert.Equal(FilterType.BlackAndWhite, h.Renderer.LastSelection!.Filter);
    }

    [Fact]
    public async Task Renderer_failure_returns_to_idle()
    {
        using var h = new BoothHarness();
        await h.ToChooseAsync();
        h.Renderer.FailNext(1);

        Assert.False(await h.Controller.SelectAsync(new StripSelection("classic", FilterType.None)));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.UnhandledError, h.Controller.LastOutcome);
    }

    [Fact]
    public async Task Printing_is_rejected_unless_a_preview_is_showing()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();

        Assert.False(await h.Controller.PrintAsync());
        Assert.Equal(SessionState.Review, h.State);
        Assert.Equal(0, h.Printer.Attempts);
    }

    // ------------------------------------------------------------------ printer failures

    [Fact]
    public async Task Print_is_retried_and_succeeds_after_transient_failures()
    {
        using var h = new BoothHarness();
        await h.ToPreviewAsync();
        h.Printer.FailNext(2);

        Assert.True(await h.Controller.PrintAsync());

        Assert.Equal(SessionState.ThankYou, h.State);
        Assert.Equal(3, h.Printer.Attempts);
        Assert.Single(h.Printer.Jobs);
    }

    [Fact]
    public async Task Print_that_keeps_failing_returns_to_idle_and_flags_a_paid_session()
    {
        using var h = new BoothHarness();
        await h.ToPreviewAsync();
        h.Printer.FailAlways = true;

        Assert.False(await h.Controller.PrintAsync());

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(3, h.Printer.Attempts);
        var summary = Assert.Single(h.Summaries);
        Assert.Equal(SessionOutcome.PrinterError, summary.Outcome);
        Assert.True(summary.Paid);
    }

    [Fact]
    public async Task Printer_that_never_answers_is_abandoned_after_timeouts()
    {
        using var h = new BoothHarness();
        await h.ToPreviewAsync();
        h.Printer.Hang = true;

        var print = h.Controller.PrintAsync();
        await TestWait.PumpAsync(h.Time, print, TimeSpan.FromSeconds(31));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.PrinterError, h.Controller.LastOutcome);
    }

    [Fact]
    public async Task Guest_cannot_cancel_while_printing()
    {
        using var h = new BoothHarness();
        await h.ToPreviewAsync();
        h.Printer.Hang = true;

        var print = h.Controller.PrintAsync();
        await TestWait.UntilAsync(() => h.State == SessionState.Printing && h.Printer.Attempts == 1, "print to start");

        Assert.False(h.Controller.Cancel());
        Assert.Equal(SessionState.Printing, h.State);

        h.Printer.Hang = false;
        await TestWait.PumpAsync(h.Time, print, TimeSpan.FromSeconds(31));
    }

    // ------------------------------------------------------------------ timeouts

    [Theory]
    [InlineData(SessionState.AwaitingPayment)]
    [InlineData(SessionState.Review)]
    [InlineData(SessionState.ChooseTemplateAndFilter)]
    [InlineData(SessionState.Preview)]
    public async Task Inactivity_on_a_guest_screen_returns_to_idle(SessionState screen)
    {
        using var h = new BoothHarness();
        await GoToAsync(h, screen);

        h.Time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(screen, h.State);

        h.Time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.InactivityTimeout, h.Controller.LastOutcome);
    }

    [Fact]
    public async Task Guest_activity_restarts_the_inactivity_timer()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();

        h.Time.Advance(TimeSpan.FromSeconds(59));
        h.Controller.NotifyActivity();
        h.Time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(SessionState.Review, h.State);

        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(SessionState.Idle, h.State);
    }

    [Fact]
    public async Task Inactivity_after_payment_is_logged_as_a_paid_session()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();

        h.Time.Advance(TimeSpan.FromSeconds(61));

        var summary = Assert.Single(h.Summaries);
        Assert.Equal(SessionOutcome.InactivityTimeout, summary.Outcome);
        Assert.True(summary.Paid);
    }

    [Fact]
    public async Task Thank_you_screen_returns_to_idle_by_itself()
    {
        using var h = new BoothHarness();
        await h.ToPreviewAsync();
        await h.Controller.PrintAsync();

        h.Time.Advance(TimeSpan.FromSeconds(7));
        Assert.Equal(SessionState.ThankYou, h.State);

        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(SessionState.Idle, h.State);
    }

    [Fact]
    public async Task Idle_and_active_work_keep_no_timers_running()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();
        Assert.Equal(1, h.Time.ActiveTimerCount);

        Assert.True(h.Controller.Cancel());

        Assert.Equal(0, h.Time.ActiveTimerCount);
    }

    // ------------------------------------------------------------------ cancel and recovery

    [Fact]
    public async Task Cancelling_during_capture_stops_the_capture_and_returns_to_idle()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Camera.HangOnCapture = true;

        var capture = h.Controller.ConfirmPaymentAsync(null);
        await TestWait.UntilAsync(() => h.Camera.IsPreviewing, "preview to start");
        Assert.True(h.Controller.Cancel());
        await capture.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.Cancelled, h.Controller.LastOutcome);
    }

    [Theory]
    [InlineData(SessionState.AwaitingPayment)]
    [InlineData(SessionState.Review)]
    [InlineData(SessionState.ChooseTemplateAndFilter)]
    [InlineData(SessionState.Preview)]
    public async Task Cancelling_on_a_guest_screen_returns_to_idle(SessionState screen)
    {
        using var h = new BoothHarness();
        await GoToAsync(h, screen);

        Assert.True(h.Controller.Cancel());

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.Cancelled, h.Controller.LastOutcome);
    }

    [Theory]
    [InlineData(SessionState.AwaitingPayment)]
    [InlineData(SessionState.Review)]
    [InlineData(SessionState.Preview)]
    public async Task Unhandled_exception_from_anywhere_recovers_to_idle(SessionState screen)
    {
        using var h = new BoothHarness();
        await GoToAsync(h, screen);

        h.Controller.ReportUnhandledError(new InvalidOperationException("boom"));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(SessionOutcome.UnhandledError, h.Controller.LastOutcome);
        Assert.Equal(0, h.Time.ActiveTimerCount);
    }

    [Fact]
    public async Task Unhandled_exception_while_idle_changes_nothing()
    {
        using var h = new BoothHarness();

        h.Controller.ReportUnhandledError(new InvalidOperationException("boom"));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Empty(h.Summaries);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Kiosk_is_usable_again_after_a_failed_session()
    {
        using var h = new BoothHarness();
        await h.ToAwaitingPaymentAsync();
        h.Camera.FailOnCapture = true;
        await h.Controller.ConfirmPaymentAsync(null);
        Assert.Equal(SessionState.Idle, h.State);

        h.Camera.FailOnCapture = false;
        await h.ToPreviewAsync();
        Assert.True(await h.Controller.PrintAsync());
        h.Time.Advance(TimeSpan.FromSeconds(9));

        Assert.Equal(SessionState.Idle, h.State);
        Assert.Equal(2, h.Summaries.Count);
        Assert.Equal(SessionOutcome.CameraDisconnected, h.Summaries[0].Outcome);
        Assert.Equal(SessionOutcome.Completed, h.Summaries[1].Outcome);
        Assert.NotEqual(h.Summaries[0].SessionId, h.Summaries[1].SessionId);
    }

    [Fact]
    public async Task A_throwing_event_handler_does_not_break_the_session()
    {
        using var h = new BoothHarness();
        h.Controller.StateChanged += (_, _) => throw new InvalidOperationException("UI bug");
        h.Controller.ShotCaptured += (_, _) => throw new InvalidOperationException("UI bug");

        await h.ToPreviewAsync();

        Assert.Equal(SessionState.Preview, h.State);
    }

    [Fact]
    public async Task Every_session_ends_with_exactly_one_summary()
    {
        using var h = new BoothHarness();
        await h.ToReviewAsync();
        h.Controller.Cancel();
        h.Controller.Cancel();
        h.Controller.ReportUnhandledError(new InvalidOperationException("late"));

        var summary = Assert.Single(h.Summaries);
        Assert.Equal(SessionOutcome.Cancelled, summary.Outcome);
    }

    // ------------------------------------------------------------------ settings

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Shot_count_outside_three_or_four_is_rejected(int shots)
    {
        var settings = new BoothSettings { ShotCount = shots };

        Assert.Throws<ArgumentException>(() => new BoothHarness(settings));
    }

    [Fact]
    public void Default_settings_are_valid()
    {
        new BoothSettings().Validate();
        using var controller = new SessionController(
            new Infrastructure.Fakes.FakeCameraProvider(), new Infrastructure.Fakes.FakePrinterService(),
            new Infrastructure.Fakes.MockPaymentProvider(), new Infrastructure.Fakes.FakeStripRenderer(),
            new BoothSettings(), TimeProvider.System, NullLogger<SessionController>.Instance);
        Assert.Equal(SessionState.Idle, controller.State);
    }

    private static async Task GoToAsync(BoothHarness h, SessionState screen)
    {
        switch (screen)
        {
            case SessionState.AwaitingPayment: await h.ToAwaitingPaymentAsync(); break;
            case SessionState.Review: await h.ToReviewAsync(); break;
            case SessionState.ChooseTemplateAndFilter: await h.ToChooseAsync(); break;
            case SessionState.Preview: await h.ToPreviewAsync(); break;
            default: throw new ArgumentOutOfRangeException(nameof(screen));
        }
    }
}
