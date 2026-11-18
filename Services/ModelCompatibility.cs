namespace NinjaTrader_Xen.Services;

// Resolve only active selections/requests. Historical model and billing records stay intact.
internal static class ModelCompatibility
{
    public static string Resolve(string model) => model.ToLowerInvariant() switch
    {
        "gpt-6-sol" or "gpt-5.3-codex" => "gpt-6.1-sol",
        "claude-opus-5" => "claude-opus-5-5",
        _ => model
    };
}
