using NinjaTrader_Xen.Models;

namespace NinjaTrader_Xen.Services;

public sealed class AiStreamingClient(
    IEnumerable<IAiStreamingProvider> providers)
{
    private readonly IReadOnlyList<IAiStreamingProvider> _providers =
        providers.ToList();

    public bool IsConfigured(string model) =>
        FindProvider(model)?.IsConfigured ?? false;

    public bool SupportsImages(string model) =>
        FindProvider(model)?.SupportsImages(ModelCompatibility.Resolve(model)) ?? false;

    public IAsyncEnumerable<AiStreamEvent> StreamAsync(
        string model,
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        string prompt,
        AiImage? image,
        int maximumOutputTokens,
        CancellationToken cancellationToken, bool disableReasoning = false)
    {
        model = ModelCompatibility.Resolve(model);
        var provider = FindProvider(model)
            ?? throw new InvalidOperationException(
                $"No AI provider supports model '{model}'.");

        if (!provider.IsConfigured)
        {
            throw new InvalidOperationException(
                $"{provider.DisplayName} is not configured.");
        }

        if (disableReasoning)
            return provider.StreamWithoutReasoningAsync(model, systemPrompt, history,
                prompt, image, maximumOutputTokens, cancellationToken);

        return provider.StreamAsync(
            model,
            systemPrompt,
            history,
            prompt,
            image,
            maximumOutputTokens,
            cancellationToken);
    }

    private IAiStreamingProvider? FindProvider(string model) =>
        _providers.FirstOrDefault(provider => provider.Supports(ModelCompatibility.Resolve(model)));
}

public interface IAiStreamingProvider
{
    string DisplayName { get; }
    bool IsConfigured { get; }
    bool Supports(string model);
    bool SupportsImages(string model);

    IAsyncEnumerable<AiStreamEvent> StreamAsync(
        string model,
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        string prompt,
        AiImage? image,
        int maximumOutputTokens,
        CancellationToken cancellationToken);

    // Providers must opt in explicitly so classifier calls cannot silently enable reasoning.
    IAsyncEnumerable<AiStreamEvent> StreamWithoutReasoningAsync(
        string model, string systemPrompt, IReadOnlyList<ChatTurn> history,
        string prompt, AiImage? image, int maximumOutputTokens,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("This provider does not support disabling reasoning.");
}

public sealed record AiStreamEvent(
    string? Delta,
    int InputTokens,
    int OutputTokens,
    bool Completed,
    string? StopReason = null,
    bool Incomplete = false,
    int CachedInputTokens = 0);
