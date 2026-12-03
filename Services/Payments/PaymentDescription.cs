namespace NinjaTrader_Xen.Services.Payments;

public static class PaymentDescription
{
    public static string Required(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["Payments:Description"])
            ? throw new InvalidOperationException("Payments:Description is missing or blank. Configure a customer-facing payment description before accepting payments.")
            : configuration["Payments:Description"]!.Trim();
}
