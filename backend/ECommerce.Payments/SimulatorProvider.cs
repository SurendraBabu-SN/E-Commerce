namespace ECommerce.Payments;

/// <summary>
/// A pretend payment company for development. No real money moves.
/// The app refuses to start with this provider outside Development.
/// </summary>
public class SimulatorProvider : IPaymentProvider
{
    public const string ProviderName = "Simulator";
    public string Name => ProviderName;

    public Task<PaymentSession> StartAsync(PaymentRequest request, CancellationToken ct) =>
        Task.FromResult(new PaymentSession(Name, "sim_" + Guid.NewGuid().ToString("N"), null));

    public Task<PaymentResult> VerifyAsync(string gatewayOrderRef, decimal amount, PaymentProof proof, CancellationToken ct) =>
        Task.FromResult(proof.TestOutcome == "success"
            ? new PaymentResult(PaymentOutcome.Success, "simpay_" + Guid.NewGuid().ToString("N"))
            : new PaymentResult(PaymentOutcome.Failed, Message: "The test payment was declined."));

    public Task<string> RefundAsync(string? gatewayPaymentRef, decimal amount, string refundNumber, CancellationToken ct) =>
        Task.FromResult("simrefund_" + refundNumber);
}
