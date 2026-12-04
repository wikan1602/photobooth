using System.Globalization;
using System.Security.Cryptography;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Security;

namespace PhotoBooth.Infrastructure.Payments;

/// <summary>
/// "Payment" for a cash booth: the guest pays the attendant, who confirms by typing the operator PIN on the kiosk.
/// There is no payment gateway in this project.
/// </summary>
public sealed class ManualPinPaymentProvider : IPaymentProvider
{
    private readonly OperatorPinService _pins;
    private readonly TimeProvider _time;

    public ManualPinPaymentProvider(OperatorPinService pins, TimeProvider time)
    {
        _pins = pins;
        _time = time;
    }

    public Task<PaymentRequest> RequestPaymentAsync(long amountMinor, string currencyCode, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _time.GetUtcNow();
        var id = $"PAY-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(3))}";
        return Task.FromResult(new PaymentRequest(id, amountMinor, currencyCode, now));
    }

    public async Task<PaymentResult> ConfirmPaymentAsync(PaymentRequest request, string? confirmation, CancellationToken cancellationToken = default)
    {
        // An empty entry is not a guess, so it does not count towards the lockout.
        if (string.IsNullOrEmpty(confirmation))
        {
            return new PaymentResult(PaymentStatus.Declined, "Enter the operator PIN.");
        }

        var check = await _pins.VerifyAsync(confirmation, cancellationToken);
        return check.Status switch
        {
            PinCheckStatus.Accepted => new PaymentResult(PaymentStatus.Confirmed),
            PinCheckStatus.Rejected => new PaymentResult(
                PaymentStatus.Declined, $"Wrong PIN. {check.AttemptsLeft} {(check.AttemptsLeft == 1 ? "attempt" : "attempts")} left."),
            PinCheckStatus.LockedOut => new PaymentResult(
                PaymentStatus.Declined, $"Too many wrong PINs. Try again in {Math.Ceiling(check.RetryAfter.TotalSeconds):0} s."),
            _ => new PaymentResult(PaymentStatus.Declined, "No operator PIN is set yet."),
        };
    }
}
