namespace PhotoBooth.Core.Models;

/// <summary>Operator-configurable booth settings. Persistence is added in a later milestone.</summary>
public sealed record BoothSettings
{
    public string CurrencyCode { get; init; } = "IDR";

    /// <summary>Price per session in the currency's smallest unit (integer so SQL aggregation stays exact).</summary>
    public long PriceMinor { get; init; } = 25_000;

    /// <summary>Photos per session (3 or 4).</summary>
    public int ShotCount { get; init; } = 4;

    public int CountdownSeconds { get; init; } = 3;

    /// <summary>Idle time on a guest-facing screen before the session is abandoned.</summary>
    public int InactivityTimeoutSeconds { get; init; } = 60;

    public int ThankYouSeconds { get; init; } = 8;

    /// <summary>Max time to wait for a single still to be captured.</summary>
    public int CaptureTimeoutSeconds { get; init; } = 15;

    /// <summary>Max time to wait for the printer to accept one print attempt.</summary>
    public int PrintTimeoutSeconds { get; init; } = 60;

    /// <summary>Extra print attempts after the first failure.</summary>
    public int PrintRetries { get; init; } = 2;

    public int PrintRetryDelaySeconds { get; init; } = 2;

    public void Validate()
    {
        Require(PriceMinor >= 0, nameof(PriceMinor));
        Require(ShotCount is >= 3 and <= 4, nameof(ShotCount));
        Require(CountdownSeconds is >= 0 and <= 10, nameof(CountdownSeconds));
        Require(InactivityTimeoutSeconds > 0, nameof(InactivityTimeoutSeconds));
        Require(ThankYouSeconds > 0, nameof(ThankYouSeconds));
        Require(CaptureTimeoutSeconds > 0, nameof(CaptureTimeoutSeconds));
        Require(PrintTimeoutSeconds > 0, nameof(PrintTimeoutSeconds));
        Require(PrintRetries >= 0, nameof(PrintRetries));
        Require(PrintRetryDelaySeconds >= 0, nameof(PrintRetryDelaySeconds));
        Require(!string.IsNullOrWhiteSpace(CurrencyCode), nameof(CurrencyCode));
    }

    private static void Require(bool condition, string setting)
    {
        if (!condition)
        {
            throw new ArgumentException($"Invalid booth setting: {setting}.", setting);
        }
    }
}
