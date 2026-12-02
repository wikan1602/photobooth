using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Session;

public readonly record struct TransitionResult(
    bool IsAccepted,
    SessionState From,
    SessionState To,
    SessionTrigger Trigger,
    SessionOutcome? Outcome);

/// <summary>
/// Pure, synchronous transition table for one kiosk session. It performs no I/O and never throws:
/// a trigger that is not valid in the current state is rejected and the state is left unchanged.
/// Every state except Idle has at least one exit back to Idle, so the kiosk cannot get stuck.
/// </summary>
public sealed class SessionStateMachine
{
    private static readonly IReadOnlyDictionary<(SessionState From, SessionTrigger Trigger), SessionState> Table = BuildTable();

    private readonly object _lock = new();
    private SessionState _state = SessionState.Idle;

    public SessionState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    public static IReadOnlyDictionary<(SessionState From, SessionTrigger Trigger), SessionState> Transitions => Table;

    public static bool CanFire(SessionState state, SessionTrigger trigger) => Table.ContainsKey((state, trigger));

    /// <summary>The outcome recorded when this trigger returns the kiosk to Idle; null for triggers that never do.</summary>
    public static SessionOutcome? OutcomeFor(SessionTrigger trigger) => trigger switch
    {
        SessionTrigger.ThankYouElapsed => SessionOutcome.Completed,
        SessionTrigger.Cancel => SessionOutcome.Cancelled,
        SessionTrigger.InactivityTimeout => SessionOutcome.InactivityTimeout,
        SessionTrigger.CameraDisconnected => SessionOutcome.CameraDisconnected,
        SessionTrigger.PrinterError => SessionOutcome.PrinterError,
        SessionTrigger.UnhandledError => SessionOutcome.UnhandledError,
        _ => null,
    };

    public TransitionResult Fire(SessionTrigger trigger)
    {
        lock (_lock)
        {
            var from = _state;
            if (!Table.TryGetValue((from, trigger), out var to))
            {
                return new TransitionResult(false, from, from, trigger, null);
            }

            _state = to;
            var outcome = to == SessionState.Idle ? OutcomeFor(trigger) : null;
            return new TransitionResult(true, from, to, trigger, outcome);
        }
    }

    private static IReadOnlyDictionary<(SessionState, SessionTrigger), SessionState> BuildTable()
    {
        var t = new Dictionary<(SessionState, SessionTrigger), SessionState>();

        void Add(SessionState from, SessionTrigger trigger, SessionState to) => t.Add((from, trigger), to);

        // Happy path
        Add(SessionState.Idle, SessionTrigger.StartRequested, SessionState.AwaitingPayment);
        Add(SessionState.AwaitingPayment, SessionTrigger.PaymentConfirmed, SessionState.Capturing);
        Add(SessionState.Capturing, SessionTrigger.CaptureCompleted, SessionState.Review);
        Add(SessionState.Review, SessionTrigger.RetakeRequested, SessionState.Capturing);
        Add(SessionState.Review, SessionTrigger.ReviewAccepted, SessionState.ChooseTemplateAndFilter);
        Add(SessionState.ChooseTemplateAndFilter, SessionTrigger.SelectionConfirmed, SessionState.Preview);
        Add(SessionState.Preview, SessionTrigger.BackToSelection, SessionState.ChooseTemplateAndFilter);
        Add(SessionState.Preview, SessionTrigger.PrintRequested, SessionState.Printing);
        Add(SessionState.Printing, SessionTrigger.PrintSucceeded, SessionState.ThankYou);
        Add(SessionState.ThankYou, SessionTrigger.ThankYouElapsed, SessionState.Idle);

        // Guest-driven exits (not while a print is in progress)
        foreach (var s in new[]
        {
            SessionState.AwaitingPayment, SessionState.Capturing, SessionState.Review,
            SessionState.ChooseTemplateAndFilter, SessionState.Preview,
        })
        {
            Add(s, SessionTrigger.Cancel, SessionState.Idle);
        }

        // Guest-facing screens that wait for input time out. Capturing and Printing are bounded by
        // operation timeouts in the controller instead, which raise CameraDisconnected / PrinterError.
        foreach (var s in new[]
        {
            SessionState.AwaitingPayment, SessionState.Review,
            SessionState.ChooseTemplateAndFilter, SessionState.Preview,
        })
        {
            Add(s, SessionTrigger.InactivityTimeout, SessionState.Idle);
        }

        // Device failures
        Add(SessionState.Capturing, SessionTrigger.CameraDisconnected, SessionState.Idle);
        Add(SessionState.Printing, SessionTrigger.PrinterError, SessionState.Idle);

        // Safety net: anything unexpected, from any non-Idle state, recovers to Idle.
        foreach (var s in Enum.GetValues<SessionState>())
        {
            if (s != SessionState.Idle)
            {
                Add(s, SessionTrigger.UnhandledError, SessionState.Idle);
            }
        }

        return t;
    }
}
