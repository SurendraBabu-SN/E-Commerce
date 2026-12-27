using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ECommerce.Payments;

public class PaymentService(IEnumerable<IPaymentProvider> providers, RazorpayProvider razorpay, IOptions<PaymentOptions> options) : IPaymentService
{
    public Task<PaymentSession> StartAsync(PaymentRequest request, CancellationToken ct) =>
        Find(request.Method == PaymentMethods.Cash ? CashProvider.ProviderName : options.Value.OnlineProvider)
            .StartAsync(request, ct);

    public Task<PaymentResult> VerifyAsync(string provider, string gatewayOrderRef, decimal amount, PaymentProof proof, CancellationToken ct) =>
        Find(provider).VerifyAsync(gatewayOrderRef, amount, proof, ct);

    public Task<PaymentResult> CheckAsync(string gatewayOrderRef, string gatewayPaymentRef, decimal amount, CancellationToken ct) =>
        razorpay.CheckAsync(gatewayOrderRef, gatewayPaymentRef, amount, ct);

    // Old sample rows have no provider. Their refunds are recorded by hand, like cash.
    public Task<string> RefundAsync(string? provider, string? gatewayPaymentRef, decimal amount, string refundNumber, CancellationToken ct) =>
        Find(provider ?? CashProvider.ProviderName).RefundAsync(gatewayPaymentRef, amount, refundNumber, ct);

    public WebhookNotice? ReadWebhook(byte[] body, string? signature)
    {
        if (!razorpay.IsWebhookGenuine(body, signature))
            throw new PaymentException("Webhook signature is wrong.");

        using var json = JsonDocument.Parse(body);
        if (json.RootElement.GetProperty("event").GetString() != "payment.captured") return null;

        var payment = json.RootElement.GetProperty("payload").GetProperty("payment").GetProperty("entity");
        var orderRef = payment.GetProperty("order_id").GetString();
        return orderRef is null ? null : new WebhookNotice(orderRef, payment.GetProperty("id").GetString()!);
    }

    private IPaymentProvider Find(string name) =>
        providers.FirstOrDefault(p => p.Name == name)
        ?? throw new PaymentException($"Payment provider '{name}' is not available.");
}

public static class PaymentsSetup
{
    public static IServiceCollection AddPayments(this IServiceCollection services, IConfiguration config, bool isDevelopment)
    {
        var section = config.GetSection("Payments");
        var options = section.Get<PaymentOptions>() ?? new PaymentOptions();

        // Safety: nobody should get free goods from the test payment page on a live site
        if (options.OnlineProvider == SimulatorProvider.ProviderName && !isDevelopment)
            throw new InvalidOperationException("The payment simulator works only in Development. Set Payments:OnlineProvider to Razorpay.");
        if (options.OnlineProvider == RazorpayProvider.ProviderName
            && (options.RazorpayKeyId == "" || options.RazorpayKeySecret == ""))
            throw new InvalidOperationException("Set Payments:RazorpayKeyId and Payments:RazorpayKeySecret.");

        services.Configure<PaymentOptions>(section);
        services.AddHttpClient<RazorpayProvider>(c =>
        {
            c.BaseAddress = new Uri("https://api.razorpay.com/v1/");
            c.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddScoped<IPaymentProvider, CashProvider>();
        services.AddScoped<IPaymentProvider>(sp => sp.GetRequiredService<RazorpayProvider>());
        if (isDevelopment) services.AddScoped<IPaymentProvider, SimulatorProvider>();
        services.AddScoped<IPaymentService, PaymentService>();
        return services;
    }
}
