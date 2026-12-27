using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECommerce.Payments;

/// <summary>
/// Cards, net banking and UPI through Razorpay Standard Checkout.
/// The customer types card and UPI details on Razorpay's page, never on ours.
/// </summary>
public class RazorpayProvider : IPaymentProvider
{
    public const string ProviderName = "Razorpay";
    public string Name => ProviderName;

    private readonly HttpClient _http;
    private readonly PaymentOptions _options;
    private readonly ILogger<RazorpayProvider> _log;

    public RazorpayProvider(HttpClient http, IOptions<PaymentOptions> options, ILogger<RazorpayProvider> log)
    {
        (_http, _options, _log) = (http, options.Value, log);
        var login = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.RazorpayKeyId}:{_options.RazorpayKeySecret}"));
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", login);
    }

    public async Task<PaymentSession> StartAsync(PaymentRequest request, CancellationToken ct)
    {
        var order = await SendAsync(HttpMethod.Post, "orders",
            new { amount = ToPaise(request.Amount), currency = "INR", receipt = request.PaymentNumber }, ct);
        return new PaymentSession(Name, order.GetProperty("id").GetString(), _options.RazorpayKeyId);
    }

    public Task<PaymentResult> VerifyAsync(string gatewayOrderRef, decimal amount, PaymentProof proof, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(proof.GatewayPaymentRef) ||
            !SignatureMatches(Encoding.UTF8.GetBytes($"{gatewayOrderRef}|{proof.GatewayPaymentRef}"), _options.RazorpayKeySecret, proof.Signature))
            throw new PaymentException("Payment signature is wrong. The payment was not accepted.");

        return CheckAsync(gatewayOrderRef, proof.GatewayPaymentRef, amount, ct);
    }

    /// <summary>Asks Razorpay directly: is this payment real, for this order, and for the full amount?</summary>
    public async Task<PaymentResult> CheckAsync(string gatewayOrderRef, string gatewayPaymentRef, decimal amount, CancellationToken ct)
    {
        var path = "payments/" + Uri.EscapeDataString(gatewayPaymentRef);
        var payment = await SendAsync(HttpMethod.Get, path, null, ct);

        if (payment.GetProperty("order_id").GetString() != gatewayOrderRef ||
            payment.GetProperty("amount").GetInt64() != ToPaise(amount) ||
            payment.GetProperty("currency").GetString() != "INR")
            throw new PaymentException("The payment does not match this order.");

        if (payment.GetProperty("status").GetString() == "authorized")
            payment = await SendAsync(HttpMethod.Post, path + "/capture", new { amount = ToPaise(amount), currency = "INR" }, ct);

        return payment.GetProperty("status").GetString() switch
        {
            "captured" => new PaymentResult(PaymentOutcome.Success, gatewayPaymentRef, ReadMethod(payment)),
            "failed" => new PaymentResult(PaymentOutcome.Failed, gatewayPaymentRef, Message: "The bank declined the payment."),
            _ => new PaymentResult(PaymentOutcome.Pending, gatewayPaymentRef, Message: "The bank is still checking the payment.")
        };
    }

    public async Task<string> RefundAsync(string? gatewayPaymentRef, decimal amount, string refundNumber, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(gatewayPaymentRef)) throw new PaymentException("This payment has no Razorpay number to refund.");
        var refund = await SendAsync(HttpMethod.Post, $"payments/{Uri.EscapeDataString(gatewayPaymentRef)}/refund",
            new { amount = ToPaise(amount), receipt = refundNumber }, ct);
        return refund.GetProperty("id").GetString()!;
    }

    public bool IsWebhookGenuine(byte[] body, string? signature) =>
        _options.RazorpayWebhookSecret != "" && SignatureMatches(body, _options.RazorpayWebhookSecret, signature);

    public static bool SignatureMatches(byte[] data, string secret, string? signature)
    {
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), data)).ToLowerInvariant();
        return signature is not null &&
               CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature));
    }

    private static long ToPaise(decimal rupees) => (long)Math.Round(rupees * 100, MidpointRounding.AwayFromZero);

    private static string? ReadMethod(JsonElement payment) => payment.GetProperty("method").GetString() switch
    {
        "upi" => PaymentMethods.Upi,
        "netbanking" => PaymentMethods.NetBanking,
        "wallet" => "Wallet",
        "card" when payment.TryGetProperty("card", out var card) && card.ValueKind == JsonValueKind.Object
                    && card.TryGetProperty("type", out var type)
            => type.GetString() switch { "credit" => PaymentMethods.CreditCard, "debit" => PaymentMethods.DebitCard, _ => null },
        _ => null
    };

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        try
        {
            using var response = await _http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            _log.LogError("Razorpay {Method} {Path} returned {Status}: {Body}", method, path, (int)response.StatusCode,
                await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _log.LogError(ex, "Could not reach Razorpay");
        }
        throw new PaymentException("The payment company did not accept the request. Please try again.");
    }
}
