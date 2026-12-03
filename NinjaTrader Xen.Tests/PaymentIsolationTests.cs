using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Configuration;
using NinjaTrader_Xen.Options;
using NinjaTrader_Xen.Security;
using Xunit;

namespace NinjaTrader_Xen.Tests;

public sealed class PaymentIsolationTests
{
    [Fact]
    public void NinjaTraderJwtUsesItsOwnPlatformIdentity()
    {
        Assert.Equal(2, PlatformIds.NinjaTrader);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Auth:JwtSecret"]="mock-ninjatrader-secret-012345678901234567890123456789",
            ["Auth:JwtIssuer"]="NinjaTrader Xen", ["Auth:JwtAudience"]="NinjaTrader Xen Web"
        }).Build();
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(JwtTokenService.Create(42,"person@example.com",config));
        Assert.Equal("2",jwt.Claims.Single(c=>c.Type=="platform_id").Value);
    }
    [Fact]
    public void LoginAndPaymentPagesShareTheExistingNinjaTraderSessionKey()
    {
        foreach(var file in new[]{"login.js","topup.js","revolut-checkout.js","revolut-complete.js"})
        {
            var source=Read("wwwroot","js",file);
            Assert.Contains("nx_access_token",source);
            Assert.DoesNotContain("tvx_access_token",source); Assert.DoesNotContain("mtx_access_token",source);
        }
        var login=Read("wwwroot","js","login.js");
        Assert.Contains("location.replace(\"/workspace.html\")",login);
        Assert.DoesNotContain("returnUrl",Read("wwwroot","js","revolut-checkout.js"));
        Assert.DoesNotContain("returnUrl",Read("wwwroot","js","revolut-complete.js"));
    }
    [Fact]
    public void TopUpAndStripeKeepThePermittedAmountsDefaultTaxCancellationAndWebhook()
    {
        var html=Read("wwwroot","topup.html"); var stripe=Read("Endpoints","StripeEndpoints.cs");
        foreach(var amount in new[]{1,5,10,15,25}) Assert.Contains($"data-amount=\"{amount}\"",html);
        Assert.Contains("data-amount=\"5\"",html); Assert.Contains("Pay with Stripe",html); Assert.Contains("Pay with Revolut",html);
        Assert.Contains("No Stripe or Revolut account required.",html);
        Assert.Contains("[1, 5, 10, 15, 25]",stripe);
        foreach(var contract in new[]{"SessionAutomaticTaxOptions","checkout.session.async_payment_succeeded","EventUtility.ConstructEvent","PlatformIds.NinjaTrader","WITH (UPDLOCK, HOLDLOCK)","cancelled=1","[\"product\"] = \"NinjaTrader Xen AI Credit\""}) Assert.Contains(contract,stripe);
        Assert.DoesNotContain("Stripe",Read("wwwroot","revolut-complete.html"));
    }
    [Fact]
    public void OwnerConfigurationContainsPaymentFieldsWithoutRequiringEmptyTestKeys()
    {
        using var config=System.Text.Json.JsonDocument.Parse(Read("appsettings.json"));
        var revolut=config.RootElement.GetProperty("Revolut");
        Assert.Contains(revolut.GetProperty("Enabled").ValueKind, new[]{System.Text.Json.JsonValueKind.True,System.Text.Json.JsonValueKind.False});
        Assert.Contains(revolut.GetProperty("Environment").GetString(),new[]{"Sandbox","Production"});
        foreach(var field in new[]{"PublicKey","SecretKey","WebhookSecret","ReturnBaseUrl"})
            Assert.Equal(System.Text.Json.JsonValueKind.String,revolut.GetProperty(field).ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(config.RootElement.GetProperty("Payments").GetProperty("Description").GetString()));
    }
    private static string Read(params string[] parts)
    {
        var directory=new DirectoryInfo(AppContext.BaseDirectory);
        while(directory is not null && !File.Exists(Path.Combine(directory.FullName,"NinjaTrader Xen.csproj"))) directory=directory.Parent;
        return File.ReadAllText(Path.Combine(directory!.FullName,Path.Combine(parts)));
    }
}
