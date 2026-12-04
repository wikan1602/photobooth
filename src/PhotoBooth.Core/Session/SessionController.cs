using Microsoft.Extensions.Logging;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Session;

public sealed record StateChangedEventArgs(SessionState From, SessionState To, SessionTrigger Trigger, SessionOutcome? Outcome);

public sealed record ShotCapturedEventArgs(int Index, ImageData Image);

/// <summary>
/// Runs one kiosk session: drives the devices, enforces timeouts and keeps the state machine honest.
/// Guarantee: whatever fails (camera, printer, renderer, payment, a UI handler, a timeout), the
/// controller ends up back in Idle with a recorded <see cref="SessionOutcome"/>.
/// </summary>
public sealed class SessionController : IDisposable
{
    private static readonly SessionState[] InteractiveStates =
    [
        SessionState.AwaitingPayment,
        SessionState.Review,
        SessionState.ChooseTemplateAndFilter,
        SessionState.Preview,
    ];

    private readonly ICameraProvider _camera;
    private readonly IPrinterService _printer;
    private readonly IPaymentProvider _payments;
    private readonly IStripRenderer _renderer;
    private readonly TimeProvider _time;
    private readonly ILogger<SessionController> _logger;
    private readonly SessionStateMachine _machine = new();
    private readonly object _gate = new();

    // Settings of the running session, and the ones the next session will use (changed from the admin dashboard).
    private BoothSettings _settings;
    private BoothSettings _nextSettings;

    // Per-session data, guarded by _gate.
    private Guid _sessionId = Guid.Empty;
    private CancellationTokenSource? _sessionCts;
    private DateTimeOffset _startedAt;
    private PaymentRequest? _payment;
    private bool _paid;
    private ImageData?[] _shots = [];
    private StripSelection? _selection;
    private ImageData? _previewStrip;
    private ITimer? _inactivityTimer;
    private ITimer? _thankYouTimer;
    private bool _disposed;

    public SessionController(
        ICameraProvider camera,
        IPrinterService printer,
        IPaymentProvider payments,
        IStripRenderer renderer,
        BoothSettings settings,
        TimeProvider time,
        ILogger<SessionController> logger)
    {
        settings.Validate();
        _camera = camera;
        _printer = printer;
        _payments = payments;
        _renderer = renderer;
        _settings = settings;
        _nextSettings = settings;
        _time = time;
        _logger = logger;
        _camera.Faulted += OnCameraFaulted;
    }

    public event EventHandler<StateChangedEventArgs>? StateChanged;

    /// <summary>Seconds left before the next shot; 0 means "shoot now".</summary>
    public event EventHandler<int>? CountdownTick;

    public event EventHandler<ShotCapturedEventArgs>? ShotCaptured;

    /// <summary>Raised every time the kiosk returns to Idle, whatever the reason.</summary>
    public event EventHandler<SessionSummary>? SessionEnded;

    public SessionState State => _machine.State;

    /// <summary>Settings of the current session (or of the next one while Idle).</summary>
    public BoothSettings Settings
    {
        get { lock (_gate) { return _sessionId == Guid.Empty ? _nextSettings : _settings; } }
    }

    /// <summary>Validates new settings and uses them from the next session on; a running session is not affected.</summary>
    /// <exception cref="ArgumentException">A setting is out of range.</exception>
    public void ApplySettings(BoothSettings settings)
    {
        settings.Validate();
        lock (_gate)
        {
            _nextSettings = settings;
        }

        _logger.LogInformation("Booth settings changed; they apply from the next session");
    }

    public SessionOutcome? LastOutcome { get; private set; }

    public SessionSummary? LastSummary { get; private set; }

    public PaymentRequest? CurrentPayment
    {
        get { lock (_gate) { return _payment; } }
    }

    public ImageData? PreviewStrip
    {
        get { lock (_gate) { return _previewStrip; } }
    }

    /// <summary>Snapshot of the shots taken so far (null entries are not captured yet).</summary>
    public IReadOnlyList<ImageData?> Shots
    {
        get { lock (_gate) { return _shots.ToArray(); } }
    }

    // ---------------------------------------------------------------- guest actions

    public async Task<bool> StartSessionAsync()
    {
        if (!Transition(SessionTrigger.StartRequested).IsAccepted)
        {
            return false;
        }

        Guid sid;
        CancellationToken token;
        lock (_gate)
        {
            if (_sessionCts is null)
            {
                return false;
            }

            sid = _sessionId;
            token = _sessionCts.Token;
        }

        try
        {
            var request = await _payments.RequestPaymentAsync(_settings.PriceMinor, _settings.CurrencyCode, token);
            lock (_gate)
            {
                if (_sessionId == sid)
                {
                    _payment = request;
                }
            }

            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Payment request failed");
            Transition(SessionTrigger.UnhandledError, sid);
            return false;
        }
    }

    /// <summary>
    /// Confirms payment and, when accepted, runs the whole capture sequence. A declined payment leaves the
    /// session in AwaitingPayment so the guest or operator can try again.
    /// </summary>
    public async Task<PaymentResult> ConfirmPaymentAsync(string? confirmation)
    {
        NotifyActivity();
        PaymentRequest request;
        Guid sid;
        CancellationToken token;
        lock (_gate)
        {
            if (_machine.State != SessionState.AwaitingPayment || _payment is null || _sessionCts is null)
            {
                return new PaymentResult(PaymentStatus.Declined, "No payment is pending.");
            }

            request = _payment;
            sid = _sessionId;
            token = _sessionCts.Token;
        }

        PaymentResult result;
        try
        {
            result = await _payments.ConfirmPaymentAsync(request, confirmation, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new PaymentResult(PaymentStatus.Declined, "Session ended.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Payment confirmation failed for {PaymentId}", request.PaymentId);
            Transition(SessionTrigger.UnhandledError, sid);
            return new PaymentResult(PaymentStatus.Declined, "Payment error.");
        }

        if (result.Status != PaymentStatus.Confirmed)
        {
            _logger.LogInformation("Payment {PaymentId} declined: {Message}", request.PaymentId, result.Message);
            return result;
        }

        lock (_gate)
        {
            if (_sessionId != sid)
            {
                _logger.LogWarning("Payment {PaymentId} was confirmed after the session ended", request.PaymentId);
                return new PaymentResult(PaymentStatus.Declined, "Session ended.");
            }

            _paid = true;
            _shots = new ImageData?[_settings.ShotCount];
        }

        if (!Transition(SessionTrigger.PaymentConfirmed, sid).IsAccepted)
        {
            _logger.LogWarning("Payment {PaymentId} was confirmed but the session could not continue", request.PaymentId);
            return new PaymentResult(PaymentStatus.Declined, "Session ended.");
        }

        await CaptureAsync(Enumerable.Range(0, _settings.ShotCount).ToArray(), sid, token);
        return result;
    }

    /// <summary>Retakes the given shots, or every shot when <paramref name="indices"/> is null.</summary>
    public async Task<bool> RetakeAsync(IReadOnlyList<int>? indices = null)
    {
        NotifyActivity();
        Guid sid;
        CancellationToken token;
        int[] toTake;
        lock (_gate)
        {
            if (_machine.State != SessionState.Review || _sessionCts is null)
            {
                return false;
            }

            toTake = indices?.Distinct().Order().ToArray() ?? Enumerable.Range(0, _shots.Length).ToArray();
            if (toTake.Length == 0 || toTake.Any(i => i < 0 || i >= _shots.Length))
            {
                return false;
            }

            sid = _sessionId;
            token = _sessionCts.Token;
        }

        if (!Transition(SessionTrigger.RetakeRequested, sid).IsAccepted)
        {
            return false;
        }

        await CaptureAsync(toTake, sid, token);
        return true;
    }

    public bool AcceptReview()
    {
        NotifyActivity();
        return Transition(SessionTrigger.ReviewAccepted).IsAccepted;
    }

    /// <summary>Renders the preview for the chosen template and filter, then moves to Preview.</summary>
    public async Task<bool> SelectAsync(StripSelection selection)
    {
        NotifyActivity();
        Guid sid;
        CancellationToken token;
        ImageData[] shots;
        lock (_gate)
        {
            if (_machine.State != SessionState.ChooseTemplateAndFilter || _sessionCts is null)
            {
                return false;
            }

            sid = _sessionId;
            token = _sessionCts.Token;
            shots = _shots.Select(s => s ?? throw new InvalidOperationException("A shot is missing.")).ToArray();
        }

        try
        {
            var strip = await _renderer.RenderAsync(shots, selection, token);
            lock (_gate)
            {
                if (_sessionId != sid)
                {
                    return false;
                }

                _selection = selection;
                _previewStrip = strip;
            }

            return Transition(SessionTrigger.SelectionConfirmed, sid).IsAccepted;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rendering the strip failed");
            Transition(SessionTrigger.UnhandledError, sid);
            return false;
        }
    }

    public bool BackToSelection()
    {
        NotifyActivity();
        return Transition(SessionTrigger.BackToSelection).IsAccepted;
    }

    /// <summary>Prints the previewed strip, retrying on printer errors, then shows the thank-you screen.</summary>
    public async Task<bool> PrintAsync()
    {
        NotifyActivity();
        Guid sid;
        CancellationToken token;
        ImageData? strip;
        lock (_gate)
        {
            if (_machine.State != SessionState.Preview || _sessionCts is null)
            {
                return false;
            }

            sid = _sessionId;
            token = _sessionCts.Token;
            strip = _previewStrip;
        }

        if (strip is null)
        {
            _logger.LogError("Print requested without a rendered strip");
            Transition(SessionTrigger.UnhandledError, sid);
            return false;
        }

        if (!Transition(SessionTrigger.PrintRequested, sid).IsAccepted)
        {
            return false;
        }

        var job = new PrintJob(sid, strip, StripSpec.WidthInches, StripSpec.HeightInches, StripSpec.Dpi);
        var attempts = 1 + _settings.PrintRetries;
        Exception? lastError = null;

        try
        {
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    await PrintOnceAsync(job, token);
                    return Transition(SessionTrigger.PrintSucceeded, sid).IsAccepted;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    _logger.LogWarning(ex, "Print attempt {Attempt}/{Attempts} failed", attempt, attempts);
                }

                if (attempt < attempts && _settings.PrintRetryDelaySeconds > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(_settings.PrintRetryDelaySeconds), _time, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected failure while printing");
            Transition(SessionTrigger.UnhandledError, sid);
            return false;
        }

        _logger.LogError(lastError, "Printing failed after {Attempts} attempts", attempts);
        Transition(SessionTrigger.PrinterError, sid);
        return false;
    }

    public bool Cancel()
    {
        return Transition(SessionTrigger.Cancel).IsAccepted;
    }

    // ---------------------------------------------------------------- lifecycle hooks

    /// <summary>Call on every guest touch so the inactivity timer restarts.</summary>
    public void NotifyActivity()
    {
        lock (_gate)
        {
            if (_disposed || _sessionId == Guid.Empty || !InteractiveStates.Contains(_machine.State))
            {
                return;
            }

            ArmInactivity(_sessionId);
        }
    }

    /// <summary>Entry point for global exception handlers: abandon the session and return to Idle.</summary>
    public void ReportUnhandledError(Exception exception)
    {
        _logger.LogCritical(exception, "Unhandled exception reported; returning to Idle");
        Transition(SessionTrigger.UnhandledError);
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisarmTimers();
            cts = _sessionCts;
            _sessionCts = null;
        }

        _camera.Faulted -= OnCameraFaulted;
        cts?.Cancel();
    }

    // ---------------------------------------------------------------- capture and print steps

    private async Task CaptureAsync(IReadOnlyList<int> indices, Guid sid, CancellationToken token)
    {
        try
        {
            await CameraActionAsync(() => _camera.StartPreviewAsync(token));
            foreach (var index in indices)
            {
                token.ThrowIfCancellationRequested();
                await CountdownAsync(token);
                var image = await CaptureOneAsync(token);
                lock (_gate)
                {
                    if (_sessionId != sid)
                    {
                        return;
                    }

                    _shots[index] = image;
                }

                Raise(ShotCaptured, new ShotCapturedEventArgs(index, image));
            }

            await StopPreviewQuietlyAsync();
            Transition(SessionTrigger.CaptureCompleted, sid);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The session ended while capturing (cancel, timeout, fault). Transition() already handled it.
        }
        catch (CameraException ex)
        {
            _logger.LogError(ex, "Camera failure while capturing");
            Transition(SessionTrigger.CameraDisconnected, sid);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected failure while capturing");
            Transition(SessionTrigger.UnhandledError, sid);
        }
    }

    private async Task CountdownAsync(CancellationToken token)
    {
        for (var remaining = _settings.CountdownSeconds; remaining > 0; remaining--)
        {
            Raise(CountdownTick, remaining);
            await Task.Delay(TimeSpan.FromSeconds(1), _time, token);
        }

        Raise(CountdownTick, 0);
    }

    private async Task<ImageData> CaptureOneAsync(CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_settings.CaptureTimeoutSeconds), _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            return await CameraCallAsync(() => _camera.CaptureStillAsync(linked.Token));
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !token.IsCancellationRequested)
        {
            throw new CameraException("Timed out waiting for the camera to capture a still.");
        }
    }

    private async Task PrintOnceAsync(PrintJob job, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_settings.PrintTimeoutSeconds), _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            await _printer.PrintAsync(job, linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !token.IsCancellationRequested)
        {
            throw new PrinterException("Timed out waiting for the printer.");
        }
    }

    private static async Task<T> CameraCallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not CameraException)
        {
            throw new CameraException("The camera call failed.", ex);
        }
    }

    private static async Task CameraActionAsync(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not CameraException)
        {
            throw new CameraException("The camera call failed.", ex);
        }
    }

    private async Task StopPreviewQuietlyAsync()
    {
        try
        {
            await _camera.StopPreviewAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Stopping the camera preview failed");
        }
    }

    private void OnCameraFaulted(object? sender, CameraFaultedEventArgs e)
    {
        _logger.LogError(e.Exception, "Camera faulted: {Reason}", e.Reason);
        Transition(SessionTrigger.CameraDisconnected);
    }

    // ---------------------------------------------------------------- transitions and timers

    private TransitionResult Transition(SessionTrigger trigger, Guid? expectedSession = null)
    {
        TransitionResult result;
        SessionSummary? summary = null;
        CancellationTokenSource? endedCts = null;
        Guid sid;

        lock (_gate)
        {
            if (_disposed || (expectedSession is { } expected && expected != _sessionId))
            {
                var current = _machine.State;
                return new TransitionResult(false, current, current, trigger, null);
            }

            result = _machine.Fire(trigger);
            if (!result.IsAccepted)
            {
                _logger.LogDebug("Trigger {Trigger} ignored in state {State}", trigger, result.From);
                return result;
            }

            DisarmTimers();

            if (result.From == SessionState.Idle)
            {
                _sessionId = Guid.NewGuid();
                _settings = _nextSettings;
                _sessionCts = new CancellationTokenSource();
                _startedAt = _time.GetUtcNow();
                _payment = null;
                _paid = false;
                _shots = [];
                _selection = null;
                _previewStrip = null;
            }

            sid = _sessionId;

            if (result.To == SessionState.Idle)
            {
                summary = BuildSummary(result.Outcome ?? SessionOutcome.UnhandledError);
                endedCts = _sessionCts;
                _sessionCts = null;
                _sessionId = Guid.Empty;
                LastOutcome = summary.Outcome;
                LastSummary = summary;
            }
            else if (result.To == SessionState.ThankYou)
            {
                _thankYouTimer = _time.CreateTimer(
                    OnThankYouElapsed, sid, TimeSpan.FromSeconds(_settings.ThankYouSeconds), Timeout.InfiniteTimeSpan);
            }
            else if (InteractiveStates.Contains(result.To))
            {
                ArmInactivity(sid);
            }
        }

        endedCts?.Cancel();

        _logger.LogInformation(
            "Session {SessionId}: {From} -> {To} on {Trigger}{Outcome}",
            sid, result.From, result.To, trigger, result.Outcome is { } o ? $" ({o})" : string.Empty);

        Raise(StateChanged, new StateChangedEventArgs(result.From, result.To, trigger, result.Outcome));

        if (summary is not null)
        {
            Raise(SessionEnded, summary);
            _ = StopPreviewQuietlyAsync();
        }

        return result;
    }

    private SessionSummary BuildSummary(SessionOutcome outcome) => new(
        _sessionId,
        _startedAt,
        _time.GetUtcNow(),
        outcome,
        _paid,
        _payment?.PaymentId,
        _payment?.AmountMinor ?? 0,
        _payment?.CurrencyCode ?? _settings.CurrencyCode,
        _shots.Count(s => s is not null),
        _selection);

    // Caller holds _gate.
    private void ArmInactivity(Guid sid)
    {
        _inactivityTimer?.Dispose();
        _inactivityTimer = _time.CreateTimer(
            OnInactivityElapsed, sid, TimeSpan.FromSeconds(_settings.InactivityTimeoutSeconds), Timeout.InfiniteTimeSpan);
    }

    // Caller holds _gate.
    private void DisarmTimers()
    {
        _inactivityTimer?.Dispose();
        _inactivityTimer = null;
        _thankYouTimer?.Dispose();
        _thankYouTimer = null;
    }

    private void OnInactivityElapsed(object? state)
    {
        if (state is Guid sid)
        {
            Transition(SessionTrigger.InactivityTimeout, sid);
        }
    }

    private void OnThankYouElapsed(object? state)
    {
        if (state is Guid sid)
        {
            Transition(SessionTrigger.ThankYouElapsed, sid);
        }
    }

    /// <summary>Invokes each subscriber separately so one faulty UI handler cannot break the session.</summary>
    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList().Cast<EventHandler<T>>())
        {
            try
            {
                subscriber(this, args);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An event handler threw an exception");
            }
        }
    }
}
