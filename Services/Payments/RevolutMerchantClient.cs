using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using NinjaTrader_Xen.Options;

namespace NinjaTrader_Xen.Services.Payments;

public sealed record RevolutReference(string Reference);
public sealed record RevolutOrder(string Id, string State, long Amount, string Currency,
    [property: JsonPropertyName("merchant_order_data")] RevolutReference? MerchantOrderData,
    Dictionary<string, string>? Metadata = null, string? Token = null);

public sealed class RevolutMerchantClient(HttpClient client, IConfiguration configuration)
{
    public bool IsSandbox => configuration["Revolut:Environment"]?.Trim().ToUpperInvariant() switch
    {
        "SANDBOX" => true,
        "PRODUCTION" => false,
        _ => throw new InvalidOperationException("Revolut:Environment must be Sandbox or Production.")
    };
    public string? PublicKey => configuration["Revolut:PublicKey"]?.Trim();
    public string? ConfigurationIssue(bool checkout = true)
    {
        if (checkout && (!bool.TryParse(configuration["Revolut:Enabled"], out var enabled) || !enabled)) return "Revolut payments are disabled. Please use Stripe.";
        try { _ = IsSandbox; } catch (InvalidOperationException ex) { return ex.Message; }
        var keys = checkout ? new[] { "SecretKey", "PublicKey", "WebhookSecret" } : new[] { "SecretKey" };
        foreach (var key in keys)
            if (string.IsNullOrWhiteSpace(configuration["Revolut:" + key])) return $"Revolut:{key} is not configured. Please use Stripe.";
        if (!checkout) return null; // Disabled checkout must not disable verification of existing orders.
        try { _ = PaymentDescription.Required(configuration); } catch (InvalidOperationException ex) { return ex.Message; }
        return ValidReturnBase(configuration["Revolut:ReturnBaseUrl"]) ? null
            : "Revolut:ReturnBaseUrl must be this NinjaTrader application's public HTTPS address. Localhost is not a valid return URL.";
    }
    public static bool ValidReturnBase(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == "https" && !uri.IsLoopback && uri.Host.Contains('.') && !IPAddress.TryParse(uri.Host, out _)
        && !uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) && !uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    public Task<RevolutOrder> CreateAsync(Guid reference, int subscriber, RevolutQuote quote, CancellationToken ct)
    {
        if (ConfigurationIssue() is { } issue) throw new InvalidOperationException(issue);
        var sandbox = IsSandbox;
        var metadata = new Dictionary<string, string>
        {
            ["product"] = RevolutPaymentRules.Product(sandbox), ["platformId"] = PlatformIds.NinjaTrader.ToString(CultureInfo.InvariantCulture),
            ["environment"] = sandbox ? "sandbox" : "production", ["subscriberId"] = subscriber.ToString(CultureInfo.InvariantCulture),
            ["creditGbp"] = quote.AmountGbp.ToString(CultureInfo.InvariantCulture), ["vatGbp"] = quote.VatGbp.ToString(CultureInfo.InvariantCulture),
            ["vatRate"] = quote.VatRate.ToString(CultureInfo.InvariantCulture), ["billingCountry"] = quote.Country
        };
        return SendAsync<RevolutOrder>(HttpMethod.Post, "orders", new
        {
            amount = checked((long)(quote.TotalGbp * 100)), currency = "GBP", capture_mode = "automatic",
            description = PaymentDescription.Required(configuration), metadata,
            merchant_order_data = new { reference = reference.ToString("D") },
            redirect_url = configuration["Revolut:ReturnBaseUrl"]!.Trim().TrimEnd('/') + $"/revolut-complete.html?topup={reference:D}"
        }, ct);
    }
    public async Task<RevolutOrder> GetAsync(Guid id, CancellationToken ct)
    {
        var order = await SendAsync<RevolutOrder>(HttpMethod.Get, $"orders/{id:D}", null, ct);
        if (!Guid.TryParse(order.Id, out var returned) || returned != id) throw new InvalidOperationException("Unexpected Revolut order identity.");
        return order;
    }
    private sealed record OrderList(RevolutOrder[]? Orders);
    public async Task<RevolutOrder?> GetByReferenceAsync(Guid reference, CancellationToken ct)
    {
        var list = await SendAsync<OrderList>(HttpMethod.Get, $"orders?merchant_order_data_reference={reference:D}&limit=2", null, ct);
        if (list.Orders is null) throw new JsonException("Missing order list.");
        if (list.Orders.Length == 0) return null;
        if (list.Orders.Length != 1 || !Guid.TryParse(list.Orders[0].Id, out var id)) throw new InvalidOperationException("Ambiguous payment reference.");
        var order = await GetAsync(id, ct);
        if (order.MerchantOrderData?.Reference != reference.ToString("D")) throw new InvalidOperationException("Unexpected payment reference.");
        return order;
    }
    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (ConfigurationIssue(checkout: false) is { } issue) throw new InvalidOperationException(issue);
        var host = IsSandbox ? "sandbox-merchant.revolut.com" : "merchant.revolut.com";
        using var request = new HttpRequestMessage(method, $"https://{host}/api/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", configuration["Revolut:SecretKey"]!.Trim());
        request.Headers.Add("Revolut-Api-Version", "2026-10-06");
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode(); // Never return or log provider response bodies.
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct) ?? throw new JsonException("Empty Revolut response.");
    }
}
