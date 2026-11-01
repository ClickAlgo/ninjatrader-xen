namespace NinjaTrader_Xen.Services;

public static class ResponseLimits
{
    public const int MaximumOutputTokens = 32_000;

    // Operators can lower the allowance for a provider/model with a smaller limit.
    // Configuration can never raise the application's absolute ceiling.
    public static int ForModel(IConfiguration configuration, string model) =>
        Math.Clamp(configuration.GetValue(
            $"AI:Models:{model}:MaximumOutputTokens", MaximumOutputTokens), 1, MaximumOutputTokens);
}
