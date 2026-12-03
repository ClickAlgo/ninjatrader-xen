using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using NinjaTrader_Xen.Options;
using NinjaTrader_Xen.Services.Payments;

namespace NinjaTrader_Xen.Endpoints;

public static class RevolutEndpoints
{
    public sealed record QuoteRequest(int AmountGbp, string? Country);
    public sealed record CheckoutRequest(int AmountGbp, string? Country, decimal ExpectedTotalGbp, Guid QuoteId);
    public static IEndpointRouteBuilder MapRevolutEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/revolut/quote", Quote).RequireAuthorization();
        app.MapPost("/api/revolut/checkout", Checkout).RequireAuthorization();
        app.MapPost("/api/revolut/topups/{id:guid}/confirm", Confirm).RequireAuthorization();
        app.MapPost("/api/revolut/webhook", Webhook);
        return app;
    }
    internal static bool Subscriber(HttpContext context, out int subscriber)
    {
        subscriber = 0;
        context.Response.Headers.CacheControl = "no-store";
        return context.User.Identity?.IsAuthenticated == true && context.User.FindFirstValue("platform_id") == PlatformIds.NinjaTrader.ToString(System.Globalization.CultureInfo.InvariantCulture)
            && int.TryParse(context.User.FindFirstValue("sid"), out subscriber) && subscriber > 0;
    }
    private static IResult Error(string message, int status = 503) => Results.Json(new { message }, statusCode: status);
    private static bool Recoverable(Exception error) => error is HttpRequestException or JsonException or SqlException or OperationCanceledException or InvalidOperationException;
    private static void Log(ILogger logger, string operation, Exception error) => logger.LogWarning(
        "NinjaTrader Revolut {Operation} failed ({ErrorType}, HTTP {Status}).", operation, error.GetType().Name, (error as HttpRequestException)?.StatusCode);

    internal static async Task<IResult> Quote(HttpContext context, QuoteRequest request, IConfiguration configuration,
        RevolutMerchantClient merchant, IRevolutCreditStore store, RevolutCheckoutSessions sessions, ILogger<RevolutMerchantClient> logger)
    {
        if (!Subscriber(context, out var subscriber)) return Results.Unauthorized();
        try
        {
            var quote = RevolutPaymentRules.Quote(request.AmountGbp, request.Country, configuration);
            if (!await store.IsEligibleAsync(subscriber, context.RequestAborted)) return Results.Forbid();
            var issue = merchant.ConfigurationIssue();
            if (issue is not null) return Results.Ok(new { quote, available = false, message = issue });
            var sandbox = merchant.IsSandbox;
            return Results.Ok(new { quote, available = true, sandbox, publicKey = merchant.PublicKey,
                quoteId = sessions.Add(subscriber, sandbox, quote) });
        }
        catch (ArgumentException error) { return Error(error.Message, 400); }
        catch (InvalidOperationException error) when (error.Message.StartsWith("Revolut:VatRates:", StringComparison.Ordinal)) { return Error(error.Message); }
        catch (Exception error) when (Recoverable(error)) { Log(logger, "quote", error); return Error("Unable to prepare your top-up. Please try again or use Stripe."); }
    }
    internal static async Task<IResult> Checkout(HttpContext context, CheckoutRequest request, IConfiguration configuration,
        RevolutMerchantClient merchant, IRevolutCreditStore store, RevolutCheckoutSessions sessions, ILogger<RevolutMerchantClient> logger)
    {
        if (!Subscriber(context, out var subscriber)) return Results.Unauthorized();
        try
        {
            if (merchant.ConfigurationIssue() is { } issue) return Error(issue);
            var quote = RevolutPaymentRules.Quote(request.AmountGbp, request.Country, configuration);
            var session = sessions.Find(request.QuoteId, subscriber, merchant.IsSandbox, quote);
            if (session is null || request.ExpectedTotalGbp != quote.TotalGbp)
                return Error("Your quote has changed or expired. Change your billing country to request a fresh quote.", 409);
            if (!await store.IsEligibleAsync(subscriber, context.RequestAborted)) return Results.Forbid();
            var order = await sessions.GetOrCreateAsync(session, merchant, context.RequestAborted);
            var credit = RevolutPaymentRules.ValidateOrder(order, session.Sandbox);
            if (credit?.SubscriberId != subscriber || credit.CreditGbp != quote.AmountGbp
                || order.Amount != quote.TotalGbp * 100 || order.Metadata!["billingCountry"] != quote.Country
                || order.Metadata["vatRate"] != quote.VatRate.ToString(System.Globalization.CultureInfo.InvariantCulture)
                || order.MerchantOrderData?.Reference != session.Reference.ToString("D") || string.IsNullOrWhiteSpace(order.Token))
                throw new InvalidOperationException("Order does not match server quote.");
            if (order.State is not ("pending" or "processing" or "authorised"))
                return Error("This checkout already has a payment result. Check your account before starting another checkout.", 409);
            return Results.Ok(new { token = order.Token, reference = session.Reference, sandbox = session.Sandbox });
        }
        catch (ArgumentException error) { return Error(error.Message, 400); }
        catch (Exception error) when (Recoverable(error))
        {
            Log(logger, "checkout", error);
            return Error("Unable to prepare Revolut checkout. Retry this checkout or use Stripe. If you already attempted payment, check your account before starting another checkout.");
        }
    }
    internal static async Task<IResult> Confirm(HttpContext context, Guid id, RevolutMerchantClient merchant,
        IRevolutCreditStore store, ILogger<RevolutMerchantClient> logger)
    {
        if (!Subscriber(context, out var subscriber)) return Results.Unauthorized();
        try
        {
            if (merchant.ConfigurationIssue(checkout: false) is { } issue) return Error(issue);
            if (!await store.IsEligibleAsync(subscriber, context.RequestAborted)) return Results.Forbid();
            var sandbox = merchant.IsSandbox;
            var order = await merchant.GetByReferenceAsync(id, context.RequestAborted);
            var credit = order is null ? null : RevolutPaymentRules.ValidateOrder(order, sandbox);
            if (credit is null || order is null || credit.SubscriberId != subscriber) return Results.NotFound();
            var confirmed = false;
            if (order.State == "completed")
            {
                var result = await store.AddOnceAsync(order, sandbox, context.RequestAborted);
                if (result == RevolutPurchaseResult.Ineligible) return Results.Forbid();
                confirmed = true;
            }
            return Results.Ok(new { state = order.State, confirmed, amountGbp = credit.CreditGbp, sandbox });
        }
        catch (Exception error) when (Recoverable(error)) { Log(logger, "confirmation", error); return Error("Unable to verify your payment yet. Please check again shortly."); }
    }
    internal static async Task<IResult> Webhook(HttpContext context, IConfiguration configuration, RevolutMerchantClient merchant,
        IRevolutCreditStore store, ILogger<RevolutMerchantClient> logger)
    {
        try
        {
            if (merchant.ConfigurationIssue(checkout: false) is not null || string.IsNullOrWhiteSpace(configuration["Revolut:WebhookSecret"]))
                return Results.StatusCode(503);
            using var buffer = new MemoryStream();
            var bytes = new byte[4096];
            int count;
            while ((count = await context.Request.Body.ReadAsync(bytes, context.RequestAborted)) > 0)
            {
                if (buffer.Length + count > 65536) return Results.StatusCode(413);
                buffer.Write(bytes, 0, count);
            }
            string body;
            try { body = new UTF8Encoding(false, true).GetString(buffer.ToArray()); }
            catch (DecoderFallbackException) { return Results.BadRequest(); }
            if (!RevolutPaymentRules.VerifyWebhook(body, context.Request.Headers["Revolut-Request-Timestamp"].ToString(),
                context.Request.Headers["Revolut-Signature"].ToString(), configuration["Revolut:WebhookSecret"], DateTimeOffset.UtcNow)) return Results.Unauthorized();
            JsonDocument json;
            try { json = JsonDocument.Parse(body); } catch (JsonException) { return Results.BadRequest(); }
            using (json)
            {
                var data = json.RootElement;
                if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("event", out var type) || type.ValueKind != JsonValueKind.String)
                    return Results.BadRequest();
                if (type.GetString() != "ORDER_COMPLETED") return Results.NoContent();
                if (!data.TryGetProperty("order_id", out var value) || value.ValueKind != JsonValueKind.String
                    || !Guid.TryParse(value.GetString(), out var id) || id == Guid.Empty) return Results.BadRequest();
                var sandbox = merchant.IsSandbox;
                var order = await merchant.GetAsync(id, context.RequestAborted);
                if (order.Metadata?.GetValueOrDefault("product") != RevolutPaymentRules.Product(sandbox)
                    || order.Metadata.GetValueOrDefault("platformId") != PlatformIds.NinjaTrader.ToString()
                    || order.Metadata.GetValueOrDefault("environment") != (sandbox ? "sandbox" : "production")) return Results.NoContent();
                if (order.State != "completed" || RevolutPaymentRules.ValidateOrder(order, sandbox) is null) return Results.StatusCode(503);
                return await store.AddOnceAsync(order, sandbox, context.RequestAborted) == RevolutPurchaseResult.Ineligible
                    ? Results.StatusCode(503) : Results.NoContent();
            }
        }
        catch (Exception error) when (Recoverable(error)) { Log(logger, "webhook", error); return Results.StatusCode(503); }
    }
}
