namespace ECommerce.Payments;

/// <summary>The payment options the customer can choose.</summary>
public static class PaymentMethods
{
    public const string Cash = "Cash";
    public const string CreditCard = "CreditCard";
    public const string DebitCard = "DebitCard";
    public const string NetBanking = "NetBanking";
    public const string Upi = "UPI";

    public static readonly string[] All = [Cash, CreditCard, DebitCard, NetBanking, Upi];
}

public record PaymentRequest(string PaymentNumber, string Method, decimal Amount);

/// <summary>What the browser needs to open the payment page. It never contains a secret.</summary>
public record PaymentSession(string Provider, string? GatewayOrderRef, string? PublicKey);

/// <summary>What the browser sends back after the customer pays. We never trust it without checking.</summary>
public record PaymentProof(string? GatewayPaymentRef, string? Signature, string? TestOutcome);

public enum PaymentOutcome { Success, Failed, Pending }

/// <param name="ActualMethod">The customer can switch, for example from card to UPI, on the payment page.</param>
public record PaymentResult(PaymentOutcome Outcome, string? GatewayPaymentRef = null, string? ActualMethod = null, string? Message = null);

/// <summary>The gateway told us about a payment through a webhook.</summary>
public record WebhookNotice(string GatewayOrderRef, string GatewayPaymentRef);

/// <summary>
/// One class per payment company. To add PayU, Cashfree and so on,
/// write a new class with this interface. Nothing else has to change.
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    Task<PaymentSession> StartAsync(PaymentRequest request, CancellationToken ct);
    Task<PaymentResult> VerifyAsync(string gatewayOrderRef, decimal amount, PaymentProof proof, CancellationToken ct);
    Task<string> RefundAsync(string? gatewayPaymentRef, decimal amount, string refundNumber, CancellationToken ct);
}

/// <summary>
/// The ONLY door into this module. The rest of the app does not know about Razorpay.
/// If payments become a separate microservice later, only this interface is
/// rewritten to make HTTP calls.
/// </summary>
public interface IPaymentService
{
    Task<PaymentSession> StartAsync(PaymentRequest request, CancellationToken ct);
    Task<PaymentResult> VerifyAsync(string provider, string gatewayOrderRef, decimal amount, PaymentProof proof, CancellationToken ct);
    Task<PaymentResult> CheckAsync(string gatewayOrderRef, string gatewayPaymentRef, decimal amount, CancellationToken ct);
    Task<string> RefundAsync(string? provider, string? gatewayPaymentRef, decimal amount, string refundNumber, CancellationToken ct);
    WebhookNotice? ReadWebhook(byte[] body, string? signature);
}

public class PaymentOptions
{
    /// <summary>Simulator (development only) or Razorpay.</summary>
    public string OnlineProvider { get; set; } = "Razorpay";
    public string RazorpayKeyId { get; set; } = "";
    public string RazorpayKeySecret { get; set; } = "";
    public string RazorpayWebhookSecret { get; set; } = "";
}

public class PaymentException(string message) : Exception(message);
