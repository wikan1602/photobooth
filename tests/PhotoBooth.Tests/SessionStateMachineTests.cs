using PhotoBooth.Core.Models;
using PhotoBooth.Core.Session;

namespace PhotoBooth.Tests;

public class SessionStateMachineTests
{
    [Fact]
    public void Starts_in_idle()
    {
        Assert.Equal(SessionState.Idle, new SessionStateMachine().State);
    }

    [Fact]
    public void Happy_path_walks_every_state_and_returns_to_idle_as_completed()
    {
        var m = new SessionStateMachine();

        SessionState[] expected =
        [
            SessionState.AwaitingPayment,
            SessionState.Capturing,
            SessionState.Review,
            SessionState.ChooseTemplateAndFilter,
            SessionState.Preview,
            SessionState.Printing,
            SessionState.ThankYou,
        ];
        SessionTrigger[] triggers =
        [
            SessionTrigger.StartRequested,
            SessionTrigger.PaymentConfirmed,
            SessionTrigger.CaptureCompleted,
            SessionTrigger.ReviewAccepted,
            SessionTrigger.SelectionConfirmed,
            SessionTrigger.PrintRequested,
            SessionTrigger.PrintSucceeded,
        ];

        for (var i = 0; i < triggers.Length; i++)
        {
            var r = m.Fire(triggers[i]);
            Assert.True(r.IsAccepted, $"{triggers[i]} should be accepted");
            Assert.Equal(expected[i], r.To);
            Assert.Null(r.Outcome);
        }

        var last = m.Fire(SessionTrigger.ThankYouElapsed);
        Assert.True(last.IsAccepted);
        Assert.Equal(SessionState.Idle, last.To);
        Assert.Equal(SessionOutcome.Completed, last.Outcome);
    }

    [Fact]
    public void Retake_returns_from_review_to_capturing_and_back()
    {
        var m = ReachState(SessionState.Review);

        Assert.Equal(SessionState.Capturing, m.Fire(SessionTrigger.RetakeRequested).To);
        Assert.Equal(SessionState.Review, m.Fire(SessionTrigger.CaptureCompleted).To);
    }

    [Fact]
    public void Preview_can_go_back_to_selection()
    {
        var m = ReachState(SessionState.Preview);

        Assert.Equal(SessionState.ChooseTemplateAndFilter, m.Fire(SessionTrigger.BackToSelection).To);
    }

    public static TheoryData<SessionState, SessionTrigger, SessionOutcome> FailurePaths()
    {
        var data = new TheoryData<SessionState, SessionTrigger, SessionOutcome>();
        foreach (var ((from, trigger), to) in SessionStateMachine.Transitions)
        {
            if (to == SessionState.Idle && from != SessionState.ThankYou)
            {
                data.Add(from, trigger, SessionStateMachine.OutcomeFor(trigger)!.Value);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(FailurePaths))]
    public void Every_exit_trigger_returns_to_idle_with_the_matching_outcome(
        SessionState from, SessionTrigger trigger, SessionOutcome expectedOutcome)
    {
        var m = ReachState(from);

        var r = m.Fire(trigger);

        Assert.True(r.IsAccepted);
        Assert.Equal(SessionState.Idle, m.State);
        Assert.Equal(expectedOutcome, r.Outcome);
    }

    [Theory]
    [InlineData(SessionState.Capturing, SessionTrigger.CameraDisconnected, SessionOutcome.CameraDisconnected)]
    [InlineData(SessionState.Printing, SessionTrigger.PrinterError, SessionOutcome.PrinterError)]
    [InlineData(SessionState.Review, SessionTrigger.InactivityTimeout, SessionOutcome.InactivityTimeout)]
    [InlineData(SessionState.AwaitingPayment, SessionTrigger.InactivityTimeout, SessionOutcome.InactivityTimeout)]
    public void Named_failure_scenarios(SessionState from, SessionTrigger trigger, SessionOutcome outcome)
    {
        var m = ReachState(from);

        var r = m.Fire(trigger);

        Assert.True(r.IsAccepted);
        Assert.Equal(SessionState.Idle, r.To);
        Assert.Equal(outcome, r.Outcome);
    }

    [Theory]
    [MemberData(nameof(NonIdleStates))]
    public void Unhandled_error_recovers_to_idle_from_every_non_idle_state(SessionState state)
    {
        var m = ReachState(state);

        var r = m.Fire(SessionTrigger.UnhandledError);

        Assert.True(r.IsAccepted);
        Assert.Equal(SessionState.Idle, m.State);
        Assert.Equal(SessionOutcome.UnhandledError, r.Outcome);
    }

    [Theory]
    [MemberData(nameof(NonIdleStates))]
    public void Every_non_idle_state_has_a_path_back_to_idle(SessionState state)
    {
        // Breadth-first search over the transition table: Idle must be reachable from every state.
        var seen = new HashSet<SessionState> { state };
        var queue = new Queue<SessionState>([state]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var ((from, _), to) in SessionStateMachine.Transitions)
            {
                if (from == current && seen.Add(to))
                {
                    queue.Enqueue(to);
                }
            }
        }

        Assert.Contains(SessionState.Idle, seen);
    }

    [Fact]
    public void Every_transition_into_idle_has_an_outcome()
    {
        foreach (var ((_, trigger), to) in SessionStateMachine.Transitions)
        {
            if (to == SessionState.Idle)
            {
                Assert.NotNull(SessionStateMachine.OutcomeFor(trigger));
            }
        }
    }

    [Fact]
    public void Invalid_trigger_is_rejected_and_state_is_unchanged()
    {
        var m = new SessionStateMachine();

        var r = m.Fire(SessionTrigger.PrintRequested);

        Assert.False(r.IsAccepted);
        Assert.Equal(SessionState.Idle, m.State);
        Assert.Equal(SessionState.Idle, r.To);
    }

    [Fact]
    public void Failure_triggers_in_idle_are_ignored()
    {
        var m = new SessionStateMachine();

        foreach (var trigger in new[]
        {
            SessionTrigger.Cancel, SessionTrigger.InactivityTimeout, SessionTrigger.CameraDisconnected,
            SessionTrigger.PrinterError, SessionTrigger.UnhandledError,
        })
        {
            Assert.False(m.Fire(trigger).IsAccepted);
            Assert.Equal(SessionState.Idle, m.State);
        }
    }

    [Fact]
    public void Guest_cannot_cancel_while_printing()
    {
        var m = ReachState(SessionState.Printing);

        Assert.False(m.Fire(SessionTrigger.Cancel).IsAccepted);
        Assert.Equal(SessionState.Printing, m.State);
    }

    [Fact]
    public void Camera_fault_outside_capturing_is_ignored()
    {
        var m = ReachState(SessionState.Review);

        Assert.False(m.Fire(SessionTrigger.CameraDisconnected).IsAccepted);
        Assert.Equal(SessionState.Review, m.State);
    }

    [Fact]
    public void A_new_session_can_start_after_a_failure()
    {
        var m = ReachState(SessionState.Capturing);
        m.Fire(SessionTrigger.CameraDisconnected);

        Assert.True(m.Fire(SessionTrigger.StartRequested).IsAccepted);
        Assert.Equal(SessionState.AwaitingPayment, m.State);
    }

    public static TheoryData<SessionState> NonIdleStates()
    {
        var data = new TheoryData<SessionState>();
        foreach (var s in Enum.GetValues<SessionState>().Where(s => s != SessionState.Idle))
        {
            data.Add(s);
        }

        return data;
    }

    private static SessionStateMachine ReachState(SessionState target)
    {
        SessionTrigger[] path =
        [
            SessionTrigger.StartRequested,        // AwaitingPayment
            SessionTrigger.PaymentConfirmed,      // Capturing
            SessionTrigger.CaptureCompleted,      // Review
            SessionTrigger.ReviewAccepted,        // ChooseTemplateAndFilter
            SessionTrigger.SelectionConfirmed,    // Preview
            SessionTrigger.PrintRequested,        // Printing
            SessionTrigger.PrintSucceeded,        // ThankYou
        ];

        var m = new SessionStateMachine();
        foreach (var trigger in path)
        {
            if (m.State == target)
            {
                break;
            }

            Assert.True(m.Fire(trigger).IsAccepted);
        }

        Assert.Equal(target, m.State);
        return m;
    }
}
