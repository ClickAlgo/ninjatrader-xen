using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NinjaTrader_Xen.Endpoints;
using NinjaTrader_Xen.Services.Payments;
using Xunit;

namespace NinjaTrader_Xen.Tests;

public sealed class RevolutPaymentTests
{
    private static readonly NullLogger<RevolutMerchantClient> Log = NullLogger<RevolutMerchantClient>.Instance;
    private static IConfiguration Config(Dictionary<string, string?>? changes = null) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Revolut:Enabled"] = "true", ["Revolut:Environment"] = "Sandbox", ["Revolut:ReturnBaseUrl"] = "https://ninja.example.com",
            ["Revolut:PublicKey"] = "mock-public", ["Revolut:SecretKey"] = "mock-secret", ["Revolut:WebhookSecret"] = "mock-hook",
            ["Revolut:VatRates:RO"] = "21", ["Revolut:VatRates:FI"] = "25.5", ["Revolut:VatRates:DE"] = "19",
            ["Payments:Description"] = "Configured Xen credit"
        }).AddInMemoryCollection(changes ?? new()).Build();
    private static HttpContext Customer(string platform = "2", int subscriber = 42) => new DefaultHttpContext
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("platform_id", platform), new Claim("sid", subscriber.ToString()) }, "mock"))
    };
    private static int Status(IResult result) => result is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult ? 403 : (result as IStatusCodeHttpResult)?.StatusCode ?? 200;
    private static JsonElement Body(IResult result) => JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private static RevolutOrder Order(string state = "completed", bool sandbox = true, Guid? reference = null) => new(
        Guid.NewGuid().ToString("D"), state, 605, "GBP", new((reference ?? Guid.NewGuid()).ToString("D")), new()
        {
            ["product"] = RevolutPaymentRules.Product(sandbox), ["platformId"] = "2", ["environment"] = sandbox ? "sandbox" : "production",
            ["subscriberId"] = "42", ["creditGbp"] = "5", ["vatGbp"] = "1.05", ["vatRate"] = "21", ["billingCountry"] = "RO"
        }, "mock-order-token");
    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
    { Content = new StringContent(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json") };
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request); }
    private static RevolutMerchantClient Merchant(IConfiguration config, Func<HttpRequestMessage, Task<HttpResponseMessage>>? send = null) =>
        new(new HttpClient(new Handler(send ?? (_ => throw new Exception("Unexpected provider request")))), config);
    private static RevolutMerchantClient ForOrder(IConfiguration config, RevolutOrder order) => Merchant(config,
        request => Task.FromResult(request.RequestUri!.Query.Length > 0 ? Json(new { orders = new[] { new { order.Id } } }) : Json(order)));
    private sealed class Clock : TimeProvider
    { public DateTimeOffset Now = DateTimeOffset.UtcNow; public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class Store : IRevolutCreditStore
    {
        public bool Verified = true, Active = true, Fail = false, TransactionEligible = true;
        public int Writes;
        public readonly ConcurrentDictionary<string, (int Subscriber, int Credit)> Purchases = new();
        public Task<bool> IsEligibleAsync(int subscriberId, CancellationToken ct) => Task.FromResult(Verified && Active && subscriberId == 42);
        public Task<RevolutPurchaseResult> AddOnceAsync(RevolutOrder verifiedOrder, bool sandbox, CancellationToken ct)
        {
            if (Fail) throw new InvalidOperationException("private SQL connection details");
            if (!TransactionEligible) return Task.FromResult(RevolutPurchaseResult.Ineligible);
            var credit = RevolutPaymentRules.ValidateOrder(verifiedOrder, sandbox)!;
            var key = RevolutPaymentRules.PurchaseId(verifiedOrder.Id, sandbox);
            if (Purchases.TryAdd(key, (credit.SubscriberId, credit.CreditGbp)))
            { Interlocked.Increment(ref Writes); return Task.FromResult(RevolutPurchaseResult.Credited); }
            if (Purchases[key] != (credit.SubscriberId, credit.CreditGbp)) throw new InvalidOperationException("Conflicting duplicate");
            return Task.FromResult(RevolutPurchaseResult.AlreadyCredited);
        }
    }
    [Theory]
    [InlineData("RO", 5, 21, 1.05, 6.05)] [InlineData("FI", 1, 25.5, .26, 1.26)]
    [InlineData("DE", 10, 19, 1.9, 11.9)] [InlineData("GB", 25, 0, 0, 25)] [InlineData("US", 1, 0, 0, 1)]
    public void QuotesUseConfiguredEuRatesAndRoundHalfPenceUp(string country, int amount, decimal rate, decimal vat, decimal total) =>
        Assert.Equal(new RevolutQuote(amount, country, rate, vat, total), RevolutPaymentRules.Quote(amount, country, Config()));
    [Theory]
    [InlineData(0, "GB")] [InlineData(20, "RO")] [InlineData(999, "US")] [InlineData(5, "ZZ")] [InlineData(5, "")] [InlineData(5, null)]
    public void InvalidAmountOrCountryFails(int amount, string? country) => Assert.Throws<ArgumentException>(() => RevolutPaymentRules.Quote(amount, country, Config()));
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("0")] [InlineData("-1")] [InlineData("101")] [InlineData("bad")]
    public void MissingOrInvalidEuRateFailsClosed(string? rate) => Assert.Throws<InvalidOperationException>(() =>
        RevolutPaymentRules.Quote(5, "RO", Config(new() { ["Revolut:VatRates:RO"] = rate })));
    [Fact]
    public void ConfigContainsAllEuRatesWithoutReadingAnyCredentials()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(ProjectFile("appsettings.json")));
        var rates = doc.RootElement.GetProperty("Revolut").GetProperty("VatRates");
        Assert.Equal(27, RevolutPaymentRules.EuCountries.Count);
        foreach (var country in RevolutPaymentRules.EuCountries) Assert.InRange(rates.GetProperty(country).GetDecimal(), 1, 100);
        var config = Config(new() { ["Revolut:VatRates:RO"] = "22", ["Revolut:VatRates:GB"] = "20" });
        Assert.Equal(22, RevolutPaymentRules.Quote(5, "ro", config).VatRate);
        Assert.Equal(0, RevolutPaymentRules.Quote(5, "GB", config).VatRate);
    }
    [Fact]
    public void MetadataMustMatchNinjaTraderEnvironmentCreditAndVat()
    {
        var order = Order(); Assert.Equal(new RevolutCredit(42, 5), RevolutPaymentRules.ValidateOrder(order, true));
        Assert.Null(RevolutPaymentRules.ValidateOrder(order, false));
        foreach (var (key, value) in new[] { ("platformId", "4"), ("product", "metatrader-xen-sandbox"), ("product", "clickalgo-store"),
            ("environment", "production"), ("subscriberId", "0"), ("creditGbp", "20"), ("vatGbp", "0"), ("vatRate", "0"), ("billingCountry", "GB") })
            Assert.Null(RevolutPaymentRules.ValidateOrder(order with { Metadata = new(order.Metadata!) { [key] = value } }, true));
        Assert.Null(RevolutPaymentRules.ValidateOrder(order with { Currency = "EUR" }, true));
        Assert.Null(RevolutPaymentRules.ValidateOrder(order with { Amount = 500 }, true));
        Assert.Null(RevolutPaymentRules.ValidateOrder(order with { MerchantOrderData = new(Guid.Empty.ToString()) }, true));
        Assert.StartsWith("nx_revolut_test_", RevolutPaymentRules.PurchaseId(order.Id, true));
        Assert.StartsWith("nx_revolut_", RevolutPaymentRules.PurchaseId(order.Id, false));
    }
    [Theory]
    [InlineData("pending")] [InlineData("processing")] [InlineData("authorised")] [InlineData("failed")] [InlineData("cancelled")]
    public async Task OnlyCompletedPaymentsCanReachCreditAllocation(string state)
    {
        var config = Config(); var order = Order(state); var store = new Store();
        var result = await RevolutEndpoints.Confirm(Customer(), Guid.Parse(order.MerchantOrderData!.Reference), ForOrder(config, order), store, Log);
        Assert.Equal(200, Status(result)); Assert.False(Body(result).GetProperty("confirmed").GetBoolean()); Assert.Equal(0, store.Writes);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new RevolutCreditStore(config).AddOnceAsync(order, true, default));
    }
    [Theory]
    [InlineData("1")] [InlineData("3")] [InlineData("4")] [InlineData("")]
    public async Task CrossPlatformTokensCannotReachProviders(string platform)
    {
        var config = Config(); using var cache = new MemoryCache(new MemoryCacheOptions());
        Assert.Equal(401, Status(await RevolutEndpoints.Quote(Customer(platform), new(5, "RO"), config, Merchant(config), new Store(), new(cache, TimeProvider.System), Log)));
    }
    [Fact]
    public async Task UnverifiedInactiveAndOtherAccountCustomersAreRejected()
    {
        var config = Config(); using var cache = new MemoryCache(new MemoryCacheOptions()); var sessions = new RevolutCheckoutSessions(cache, TimeProvider.System);
        foreach (var store in new[] { new Store { Verified = false }, new Store { Active = false } })
        {
            Assert.Equal(403, Status(await RevolutEndpoints.Quote(Customer(), new(5, "RO"), config, Merchant(config), store, sessions, Log)));
            var id = sessions.Add(42, true, RevolutPaymentRules.Quote(5, "RO", config));
            Assert.Equal(403, Status(await RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, id), config, Merchant(config), store, sessions, Log)));
            Assert.Equal(403, Status(await RevolutEndpoints.Confirm(Customer(), Guid.NewGuid(), Merchant(config), store, Log)));
        }
        var alien = Order() with { Metadata = new(Order().Metadata!) { ["subscriberId"] = "43" } };
        Assert.Equal(404, Status(await RevolutEndpoints.Confirm(Customer(), Guid.Parse(alien.MerchantOrderData!.Reference), ForOrder(config, alien), new Store(), Log)));
        var order = Order(); var recheck = new Store { TransactionEligible = false };
        Assert.Equal(403, Status(await RevolutEndpoints.Confirm(Customer(), Guid.Parse(order.MerchantOrderData!.Reference), ForOrder(config, order), recheck, Log)));
        Assert.Equal(0, recheck.Writes);
    }
    [Fact]
    public async Task QuotesBindSubscriberEnvironmentAmountCountryTotalAndExpiry()
    {
        var config = Config(); using var cache = new MemoryCache(new MemoryCacheOptions()); var clock = new Clock(); var sessions = new RevolutCheckoutSessions(cache, clock);
        var quote = RevolutPaymentRules.Quote(5, "RO", config); var id = sessions.Add(42, true, quote);
        Assert.NotNull(sessions.Find(id, 42, true, quote)); Assert.Null(sessions.Find(id, 43, true, quote)); Assert.Null(sessions.Find(id, 42, false, quote));
        foreach (var request in new RevolutEndpoints.CheckoutRequest[] { new(5, "RO", 5, id), new(10, "RO", 12.1m, id), new(5, "GB", 5, id), new(5, "RO", 6.05m, Guid.NewGuid()) })
            Assert.Equal(409, Status(await RevolutEndpoints.Checkout(Customer(), request, config, Merchant(config), new Store(), sessions, Log)));
        clock.Now = clock.Now.AddMinutes(21); Assert.Null(sessions.Find(id, 42, true, quote));
        Assert.Equal(409, Status(await RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, id), config, Merchant(config), new Store(), sessions, Log)));
        using var empty = new MemoryCache(new MemoryCacheOptions()); Assert.Null(new RevolutCheckoutSessions(empty, clock).Find(id, 42, true, quote));
    }
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task OrdersUseConfiguredDescriptionMatchingHostAndPublicOnlyResponse(bool sandbox)
    {
        var config = Config(new() { ["Revolut:Environment"] = sandbox ? "Sandbox" : "Production" });
        using var cache = new MemoryCache(new MemoryCacheOptions()); var sessions = new RevolutCheckoutSessions(cache, TimeProvider.System);
        var id = sessions.Add(42, sandbox, RevolutPaymentRules.Quote(5, "RO", config));
        var merchant = Merchant(config, async request =>
        {
            Assert.Equal(sandbox ? "sandbox-merchant.revolut.com" : "merchant.revolut.com", request.RequestUri!.Host);
            Assert.Equal("Bearer mock-secret", request.Headers.Authorization!.ToString());
            Assert.False(request.Headers.Contains("Revolut-Api-Signature"));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()); var data = body.RootElement;
            Assert.Equal("Configured Xen credit", data.GetProperty("description").GetString()); Assert.Equal(605, data.GetProperty("amount").GetInt64());
            Assert.Equal("automatic", data.GetProperty("capture_mode").GetString());
            Assert.StartsWith("https://ninja.example.com/revolut-complete.html?topup=", data.GetProperty("redirect_url").GetString());
            Assert.Equal("2", data.GetProperty("metadata").GetProperty("platformId").GetString());
            return Json(Order("pending", sandbox, id));
        });
        var result = await RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, id), config, merchant, new Store(), sessions, Log);
        Assert.Equal(200, Status(result)); var response = Body(result);
        Assert.Equal(new[] { "reference", "sandbox", "token" }, response.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());
        Assert.DoesNotContain("mock-secret", response.ToString());
    }
    [Fact]
    public async Task ConcurrentCreatesCoalesceAndLostResponsesRecoverOriginalReference()
    {
        var config = Config(); using var cache = new MemoryCache(new MemoryCacheOptions()); var sessions = new RevolutCheckoutSessions(cache, TimeProvider.System);
        var quote = RevolutPaymentRules.Quote(5, "RO", config); var id = sessions.Add(42, true, quote); var posts = 0;
        var order = Order("pending", true, id);
        var merchant = Merchant(config, async request => { Interlocked.Increment(ref posts); await Task.Delay(20); return Json(order); });
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, id), config, merchant, new Store(), sessions, Log)));
        Assert.All(results, result => Assert.Equal(200, Status(result))); Assert.Equal(1, posts);
        id = sessions.Add(42, true, quote); order = Order("pending", true, id); posts = 0;
        merchant = Merchant(config, request =>
        {
            if (request.Method == HttpMethod.Post) { posts++; throw new TaskCanceledException("Mock lost response"); }
            return Task.FromResult(request.RequestUri!.Query.Length > 0 ? Json(new { orders = new[] { new { order.Id } } }) : Json(order));
        });
        Assert.Equal(503, Status(await RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, id), config, merchant, new Store(), sessions, Log)));
        Assert.Equal(200, Status(await RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, id), config, merchant, new Store(), sessions, Log))); Assert.Equal(1, posts);
    }
    [Fact]
    public async Task UnrecoverableCreateNeverPostsAgainAndNeverLeaksProviderErrors()
    {
        var config = Config(); using var cache = new MemoryCache(new MemoryCacheOptions()); var sessions = new RevolutCheckoutSessions(cache, TimeProvider.System);
        var id = sessions.Add(42, true, RevolutPaymentRules.Quote(5, "RO", config)); var posts = 0;
        var merchant = Merchant(config, request => { if (request.Method == HttpMethod.Post) { posts++; throw new HttpRequestException("private provider body"); }
            return Task.FromResult(Json(new { orders = Array.Empty<object>() })); });
        for (var i = 0; i < 3; i++)
        {
            var result = await RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, id), config, merchant, new Store(), sessions, Log);
            Assert.Equal(503, Status(result)); Assert.DoesNotContain("private", Body(result).ToString());
        }
        Assert.Equal(1, posts);
    }
    [Theory]
    [InlineData("Revolut:PublicKey")] [InlineData("Revolut:SecretKey")] [InlineData("Revolut:WebhookSecret")]
    [InlineData("Revolut:ReturnBaseUrl")] [InlineData("Payments:Description")]
    public void CheckoutRequiresCompleteConfiguration(string field) => Assert.Contains(field, Merchant(Config(new() { [field] = " " })).ConfigurationIssue());
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData(" ")]
    public void DescriptionFailsClosed(string? value) => Assert.Throws<InvalidOperationException>(() => PaymentDescription.Required(Config(new() { ["Payments:Description"] = value })));
    [Theory]
    [InlineData("http://tv.example.com")] [InlineData("https://localhost")] [InlineData("https://127.0.0.1")]
    [InlineData("https://192.168.1.1")] [InlineData("https://host.local")] [InlineData("https://a@tv.example.com")]
    [InlineData("https://ninja.example.com?key=1")] [InlineData("https://ninja.example.com/#fragment")]
    public void ReturnAddressMustBePublicHttps(string value) => Assert.False(RevolutMerchantClient.ValidReturnBase(value));
    [Fact]
    public async Task DisabledOrdersRemainVerifiableAndUnavailableQuotesExposeNoSecrets()
    {
        var config = Config(new() { ["Revolut:Enabled"] = "false" }); var order = Order(); var store = new Store();
        var merchant = ForOrder(config, order); Assert.Contains("disabled", merchant.ConfigurationIssue()); Assert.Null(merchant.ConfigurationIssue(false));
        using var cache = new MemoryCache(new MemoryCacheOptions()); var sessions = new RevolutCheckoutSessions(cache, TimeProvider.System);
        var result = await RevolutEndpoints.Quote(Customer(), new(5, "RO"), config, merchant, store, sessions, Log);
        Assert.False(Body(result).GetProperty("available").GetBoolean()); Assert.False(Body(result).TryGetProperty("publicKey", out _));
        Assert.Equal(503, Status(await RevolutEndpoints.Checkout(Customer(), new(5, "RO", 6.05m, Guid.NewGuid()), config, Merchant(config), store, sessions, Log)));
        Assert.True(Body(await RevolutEndpoints.Confirm(Customer(), Guid.Parse(order.MerchantOrderData!.Reference), merchant, store, Log)).GetProperty("confirmed").GetBoolean());
        Assert.Equal(204, Status(await RevolutEndpoints.Webhook(Hook(order), config, merchant, store, Log))); Assert.Equal(1, store.Writes);
    }
    private static string Sign(string body, string timestamp) => "v1=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("mock-hook"), Encoding.UTF8.GetBytes($"v1.{timestamp}.{body}"))).ToLowerInvariant();
    private static HttpContext Hook(RevolutOrder order, string type = "ORDER_COMPLETED", string? customBody = null, int minutes = 0, bool signed = true)
    {
        var context = new DefaultHttpContext(); var body = customBody ?? JsonSerializer.Serialize(new { @event = type, order_id = order.Id });
        var timestamp = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeMilliseconds().ToString();
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body)); context.Request.Headers["Revolut-Request-Timestamp"] = timestamp;
        context.Request.Headers["Revolut-Signature"] = signed ? Sign(body, timestamp) : "v1=invalid";
        return context;
    }
    [Fact]
    public void SignatureBindsExactRawBodyTimestampAndSecret()
    {
        const string body = "{ \"event\": \"ORDER_COMPLETED\" }";
        var now = DateTimeOffset.UtcNow; var timestamp = now.ToUnixTimeMilliseconds().ToString();
        Assert.True(RevolutPaymentRules.VerifyWebhook(body, timestamp, "v1=" + new string('0',64) + "," + Sign(body,timestamp), "mock-hook", now));
        Assert.False(RevolutPaymentRules.VerifyWebhook(body+" ", timestamp, Sign(body,timestamp), "mock-hook", now));
        Assert.False(RevolutPaymentRules.VerifyWebhook(body, timestamp, Sign(body,timestamp), "wrong", now));
        Assert.False(RevolutPaymentRules.VerifyWebhook(body, "invalid", Sign(body,timestamp), "mock-hook", now));
    }
    [Fact]
    public async Task WebhooksRejectBadSignaturesStaleAndMalformedBodiesAndIgnoreUnsupportedEvents()
    {
        var config = Config(); var order = Order(); var store = new Store(); var merchant = Merchant(config);
        foreach (var context in new[] { Hook(order,signed:false), Hook(order,minutes:-6), Hook(order,minutes:6) })
            Assert.Equal(401, Status(await RevolutEndpoints.Webhook(context,config,merchant,store,Log)));
        foreach (var body in new[] { "not json", "[]", "{}", "{\"event\":42}", "{\"event\":\"ORDER_COMPLETED\",\"order_id\":false}" })
            Assert.Equal(400, Status(await RevolutEndpoints.Webhook(Hook(order,customBody:body),config,merchant,store,Log)));
        Assert.Equal(413, Status(await RevolutEndpoints.Webhook(Hook(order,customBody:new string('a',65537)),config,merchant,store,Log)));
        foreach (var type in new[] { "ORDER_AUTHORISED", "ORDER_FAILED", "anything" })
            Assert.Equal(204, Status(await RevolutEndpoints.Webhook(Hook(order,type),config,merchant,store,Log)));
    }
    [Fact]
    public async Task ForeignPaymentsAreIgnoredButOwnVerificationAndStorageFailuresAreRetryable()
    {
        var config = Config(); var order = Order(); var store = new Store();
        foreach (var product in new[] { "metatrader-xen-sandbox", "tradingview-xen", "ctrader-xen", "clickalgo-store", "ninjatrader-xen" })
        {
            var alien = order with { Metadata = new(order.Metadata!) { ["product"] = product } };
            Assert.Equal(204,Status(await RevolutEndpoints.Webhook(Hook(alien),config,ForOrder(config,alien),store,Log)));
        }
        var authorised = order with { State = "authorised" };
        Assert.Equal(503,Status(await RevolutEndpoints.Webhook(Hook(authorised),config,ForOrder(config,authorised),store,Log)));
        store.Fail = true;
        Assert.Equal(503,Status(await RevolutEndpoints.Webhook(Hook(order),config,ForOrder(config,order),store,Log)));
        var unavailable = Merchant(config,_ => throw new HttpRequestException("private provider details"));
        Assert.Equal(503,Status(await RevolutEndpoints.Webhook(Hook(order),config,unavailable,store,Log)));
        store.Fail = false; store.TransactionEligible = false;
        Assert.Equal(503,Status(await RevolutEndpoints.Webhook(Hook(order),config,ForOrder(config,order),store,Log))); Assert.Equal(0,store.Writes);
    }
    [Fact]
    public async Task MockedWebhookConfirmationRaceAndRedeliveryWriteOneNetPurchase()
    {
        var config=Config(); var order=Order(); var store=new Store(); var merchant=ForOrder(config,order);
        var results=await Task.WhenAll(Enumerable.Range(0,20).Select(i => i%2==0
            ? RevolutEndpoints.Webhook(Hook(order),config,merchant,store,Log)
            : RevolutEndpoints.Confirm(Customer(),Guid.Parse(order.MerchantOrderData!.Reference),merchant,store,Log)));
        Assert.All(results,result => Assert.Contains(Status(result),new[]{200,204})); Assert.Equal(1,store.Writes);
        Assert.Equal((42,5),store.Purchases.Single().Value);
        var conflict=order with { Amount=1210, Metadata=new(order.Metadata!){["subscriberId"]="43",["creditGbp"]="10",["vatGbp"]="2.10"} };
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AddOnceAsync(conflict,true,default));
    }
    [Fact]
    public void SqlAndStripeContractsRetainEligibilityTaxAndAtomicDuplicateProtection()
    {
        var store=File.ReadAllText(ProjectFile("Services","Payments","RevolutCreditStore.cs"));
        foreach(var value in new[]{"IsolationLevel.Serializable","WITH (UPDLOCK, HOLDLOCK)","EmailVerified = 1 AND Status = 1","PlatformIds.NinjaTrader","reader.GetInt32(0) != credit.SubscriberId","reader.GetDecimal(1) != credit.CreditGbp","amount.Value = credit.CreditGbp"}) Assert.Contains(value,store);
        Assert.DoesNotContain("CREATE TABLE",store);
        var stripe=File.ReadAllText(ProjectFile("Endpoints","StripeEndpoints.cs"));
        foreach(var value in new[]{"SessionAutomaticTaxOptions","checkout.session.async_payment_succeeded","[\"product\"] = \"NinjaTrader Xen AI Credit\"","PaymentDescription.Required(configuration)","PaymentIntentData","CancelUrl"}) Assert.Contains(value,stripe);
    }
    private static string ProjectFile(params string[] parts)
    {
        var folder=new DirectoryInfo(AppContext.BaseDirectory);
        while(folder is not null && !File.Exists(Path.Combine(folder.FullName,"NinjaTrader Xen.csproj"))) folder=folder.Parent;
        return Path.Combine(folder!.FullName,Path.Combine(parts));
    }
}
