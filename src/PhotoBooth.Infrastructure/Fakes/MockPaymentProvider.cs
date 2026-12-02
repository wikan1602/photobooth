using PhotoBooth.Core.Abstractions;

namespace PhotoBooth.Infrastructure.Fakes;

/// <summary>Payment stand-in: confirms immediately unless told to decline or throw.</summary>
public sealed class MockPaymentProvider : IPaymentProvider
{
    private int _counter;

    public bool Decline { get; set; }

    public bool ThrowOnRequest { get; set; }

    public bool ThrowOnConfirm { get; set; }

    public int ConfirmCalls { get; private set; }

    public Task<PaymentRequest> RequestPaymentAsync(long amountMinor, string currencyCode, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ThrowOnRequest)
        {
            throw new InvalidOperationException("Simulated: payment backend unavailable.");
        }

        var id = $"MOCK-{Interlocked.Increment(ref _counter):D4}";
        return Task.FromResult(new PaymentRequest(id, amountMinor, currencyCode, DateTimeOffset.UtcNow));
    }

    public Task<PaymentResult> ConfirmPaymentAsync(PaymentRequest request, string? confirmation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ConfirmCalls++;
        if (ThrowOnConfirm)
        {
            throw new InvalidOperationException("Simulated: payment backend unavailable.");
        }

        var result = Decline
            ? new PaymentResult(PaymentStatus.Declined, "Simulated: payment declined.")
            : new PaymentResult(PaymentStatus.Confirmed);
        return Task.FromResult(result);
    }
}
