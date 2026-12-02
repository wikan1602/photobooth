namespace PhotoBooth.Core.Models;

public enum SessionOutcome
{
    Completed,
    Cancelled,
    InactivityTimeout,
    CameraDisconnected,
    PrinterError,
    UnhandledError,
}

/// <summary>
/// Facts about one finished session, raised when the kiosk returns to Idle.
/// A paid session that ends in <see cref="SessionOutcome.PrinterError"/> needs operator attention.
/// </summary>
public sealed record SessionSummary(
    Guid SessionId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    SessionOutcome Outcome,
    bool Paid,
    string? PaymentId,
    long AmountMinor,
    string CurrencyCode,
    int ShotsTaken,
    StripSelection? Selection);
