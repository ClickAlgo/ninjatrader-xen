using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NinjaTrader_Xen.Endpoints;
using NinjaTrader_Xen.Options;

namespace NinjaTrader_Xen.Services.Payments;

public sealed record RevolutQuote(int AmountGbp, string Country, decimal VatRate, decimal VatGbp, decimal TotalGbp);
public sealed record RevolutCredit(int SubscriberId, int CreditGbp);

public static class RevolutPaymentRules
{
    private static readonly HashSet<string> Countries = new("AF AL DZ AS AD AO AI AQ AG AR AM AW AU AT AZ BS BH BD BB BY BE BZ BJ BM BT BO BQ BA BW BV BR IO BN BG BF BI CV KH CM CA KY CF TD CL CN CX CC CO KM CG CD CK CR CI HR CU CW CY CZ DK DJ DM DO EC EG SV GQ ER EE SZ ET FK FO FJ FI FR GF PF TF GA GM GE DE GH GI GR GL GD GP GU GT GG GN GW GY HT HM VA HN HK HU IS IN ID IR IQ IE IM IL IT JM JP JE JO KZ KE KI KP KR KW KG LA LV LB LS LR LY LI LT LU MO MG MW MY MV ML MT MH MQ MR MU YT MX FM MD MC MN ME MS MA MZ MM NA NR NP NL NC NZ NI NE NG NU NF MK MP NO OM PK PW PS PA PG PY PE PH PN PL PT PR QA RE RO RU RW BL SH KN LC MF PM VC WS SM ST SA SN RS SC SL SG SX SK SI SB SO ZA GS SS ES LK SD SR SJ SE CH SY TW TJ TZ TH TL TG TK TO TT TN TR TM TC TV UG UA AE GB US UM UY UZ VU VE VN VG VI WF EH YE ZM ZW AX".Split(' '), StringComparer.Ordinal);
    public static IReadOnlySet<string> EuCountries { get; } = new HashSet<string>(
        "AT BE BG HR CY CZ DK EE FI FR DE GR HU IE IT LV LT LU MT NL PL PT RO SK SI ES SE".Split(' '), StringComparer.Ordinal);

    public static RevolutQuote Quote(int amount, string? country, IConfiguration configuration)
    {
        if (!StripeEndpoints.AllowedTopUps.Contains(amount)) throw new ArgumentException("Choose a permitted top-up amount.");
        country = country?.Trim().ToUpperInvariant();
        if (country is null || !Countries.Contains(country)) throw new ArgumentException("Choose a valid billing country.");
        decimal rate = 0;
        if (EuCountries.Contains(country) && (!Number(configuration["Revolut:VatRates:" + country], out rate) || rate <= 0 || rate > 100))
            throw new InvalidOperationException($"Revolut:VatRates:{country} is missing or invalid. Please use Stripe.");
        var vat = decimal.Round(amount * rate / 100, 2, MidpointRounding.AwayFromZero);
        return new(amount, country, rate, vat, amount + vat);
    }

    public static string Product(bool sandbox) => sandbox ? "ninjatrader-xen-sandbox" : "ninjatrader-xen";
    public static string PurchaseId(string id, bool sandbox) =>
        (sandbox ? "nx_revolut_test_" : "nx_revolut_") + Guid.Parse(id).ToString("D");

    // Only call for independently retrieved Merchant API orders. Preserve historical VAT
    // metadata: changing today's configuration must not invalidate an earlier purchase.
    public static RevolutCredit? ValidateOrder(RevolutOrder order, bool sandbox)
    {
        var data = order.Metadata;
        if (data is null || data.GetValueOrDefault("product") != Product(sandbox)
            || data.GetValueOrDefault("platformId") != PlatformIds.NinjaTrader.ToString(CultureInfo.InvariantCulture)
            || data.GetValueOrDefault("environment") != (sandbox ? "sandbox" : "production")
            || !Guid.TryParse(order.Id, out var id) || id == Guid.Empty
            || !Guid.TryParse(order.MerchantOrderData?.Reference, out var reference) || reference == Guid.Empty
            || order.Currency != "GBP"
            || !int.TryParse(data.GetValueOrDefault("subscriberId"), NumberStyles.None, CultureInfo.InvariantCulture, out var subscriber) || subscriber <= 0
            || !int.TryParse(data.GetValueOrDefault("creditGbp"), NumberStyles.None, CultureInfo.InvariantCulture, out var credit)
            || !StripeEndpoints.AllowedTopUps.Contains(credit)
            || !Number(data.GetValueOrDefault("vatRate"), out var rate) || rate < 0 || rate > 100
            || !Number(data.GetValueOrDefault("vatGbp"), out var vat) || vat < 0 || decimal.Round(vat, 2) != vat
            || !Countries.Contains(data.GetValueOrDefault("billingCountry") ?? "")
            || (EuCountries.Contains(data["billingCountry"]) ? rate <= 0 : rate != 0)
            || vat != decimal.Round(credit * rate / 100, 2, MidpointRounding.AwayFromZero)
            || order.Amount != (credit + vat) * 100) return null;
        return new(subscriber, credit);
    }

    private static bool Number(string? text, out decimal value) => decimal.TryParse(
        text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    public static bool VerifyWebhook(string body, string timestamp, string signatures, string? secret, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(secret) || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var millis)
            || millis < now.AddMinutes(-5).ToUnixTimeMilliseconds() || millis > now.AddMinutes(5).ToUnixTimeMilliseconds()) return false;
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"v1.{timestamp}.{body}"));
        foreach (var signature in signatures.Split(','))
        {
            var candidate = signature.Trim();
            if (!candidate.StartsWith("v1=", StringComparison.Ordinal) || candidate.Length != 67) continue;
            try { if (CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(candidate[3..]))) return true; }
            catch (FormatException) { }
        }
        return false;
    }
}
