namespace ECommerce.Payments;

/// <summary>Cash on delivery. Staff mark the cash as received when the order is delivered.</summary>
public class CashProvider : IPaymentProvider
{
    public const string ProviderName = "Cash";
    public string Name => ProviderName;

    public Task<PaymentSession> StartAsync(PaymentRequest request, CancellationToken ct) =>
        Task.FromResult(new PaymentSession(Name, null, null));

    public Task<PaymentResult> VerifyAsync(string gatewayOrderRef, decimal amount, PaymentProof proof, CancellationToken ct) =>
        throw new PaymentException("Cash is confirmed by staff at delivery.");

    // Staff hand the money back themselves. We only keep the record.
    public Task<string> RefundAsync(string? gatewayPaymentRef, decimal amount, string refundNumber, CancellationToken ct) =>
        Task.FromResult("MANUAL-" + refundNumber);
}
