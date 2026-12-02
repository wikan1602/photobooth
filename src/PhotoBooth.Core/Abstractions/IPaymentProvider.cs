namespace PhotoBooth.Core.Abstractions;

public sealed record PaymentRequest(string PaymentId, long AmountMinor, string CurrencyCode, DateTimeOffset RequestedAt);

public enum PaymentStatus
{
    Confirmed,
    Declined,
}

public sealed record PaymentResult(PaymentStatus Status, string? Message = null);

/// <summary>No real gateway in the MVP: implementations are a manual PIN check and a mock.</summary>
public interface IPaymentProvider
{
    Task<PaymentRequest> RequestPaymentAsync(long amountMinor, string currencyCode, CancellationToken cancellationToken = default);

    /// <param name="confirmation">Provider-specific proof, for example the operator PIN.</param>
    Task<PaymentResult> ConfirmPaymentAsync(PaymentRequest request, string? confirmation, CancellationToken cancellationToken = default);
}
