using NinjaTrader_Xen.Models;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace NinjaTrader_Xen.Services;

public sealed class GeminiStreamingClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : IAiStreamingProvider
{
    public string DisplayName => "Gemini";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration["Gemini:ApiKey"]);
    public bool Supports(string model) =>
        model.Equals("gemini-4-hydrogen", StringComparison.OrdinalIgnoreCase);
    public bool SupportsImages(string model) => Supports(model);

    public async IAsyncEnumerable<AiStreamEvent> StreamAsync(
        string model,
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        string prompt,
        AiImage? image,
        int maximumOutputTokens,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var contents = history.Select(turn => new
        {
            role = turn.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
            parts = new object[] { new { text = turn.Content } }
        }).ToList();
        var parts = new List<object> { new { text = prompt } };
        if (image is not null)
            parts.Add(new { inlineData = new { mimeType = image.MediaType, data = image.Base64Data } });
        contents.Add(new { role = "user", parts = parts.ToArray() });
        var body = new
        {
            systemInstruction = new { parts = new[] { new { text = PrepareSystemPrompt(systemPrompt) } } },
            contents,
            generationConfig = new
            {
                maxOutputTokens = Math.Min(maximumOutputTokens, ResponseLimits.ForModel(configuration, model)),
                thinkingConfig = new { thinkingLevel = "LOW" }
            }
        };
        var client = httpClientFactory.CreateClient("gemini");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"v1beta/models/{Uri.EscapeDataString(model)}:streamGenerateContent?alt=sse")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        using var response = await client.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Gemini request failed with status {(int)response.StatusCode}.");

        var inputTokens = 0;
        var candidateTokens = 0;
        var thinkingTokens = 0;
        var cachedInputTokens = 0;
        string? finishReason = null;
        var failed = false;
        var hasText = false;
        await foreach (var payload in StreamingJson.ReadSse(response, cancellationToken, strictJson: true))
        {
            if (payload.TryGetProperty("usageMetadata", out var usage))
            {
                // Streamed counts are cumulative; omitted fields must not erase earlier usage.
                if (usage.TryGetProperty("promptTokenCount", out _))
                    inputTokens = StreamingJson.ReadInt(usage, "promptTokenCount");
                if (usage.TryGetProperty("cachedContentTokenCount", out _))
                    cachedInputTokens = StreamingJson.ReadInt(usage, "cachedContentTokenCount");
                if (usage.TryGetProperty("candidatesTokenCount", out _))
                    candidateTokens = StreamingJson.ReadInt(usage, "candidatesTokenCount");
                if (usage.TryGetProperty("thoughtsTokenCount", out _))
                    thinkingTokens = StreamingJson.ReadInt(usage, "thoughtsTokenCount");
            }
            if (payload.TryGetProperty("error", out _) ||
                (payload.TryGetProperty("promptFeedback", out var feedback) &&
                 feedback.TryGetProperty("blockReason", out var blockReason) &&
                 blockReason.GetString() is not (null or "" or "BLOCK_REASON_UNSPECIFIED")))
                failed = true;
            if (!payload.TryGetProperty("candidates", out var candidates))
                continue;
            foreach (var candidate in candidates.EnumerateArray())
            {
                if (candidate.TryGetProperty("finishReason", out var reason) &&
                    reason.GetString() is not (null or "" or "FINISH_REASON_UNSPECIFIED"))
                {
                    finishReason = reason.GetString();
                    failed |= finishReason != "STOP";
                }
                if (!candidate.TryGetProperty("content", out var content) ||
                    !content.TryGetProperty("parts", out var responseParts))
                    continue;
                foreach (var part in responseParts.EnumerateArray())
                {
                    if (part.TryGetProperty("thought", out var thought) && thought.GetBoolean())
                        continue;
                    if (part.TryGetProperty("text", out var text))
                    {
                        var delta = text.GetString();
                        if (!string.IsNullOrEmpty(delta))
                        {
                            hasText = true;
                            yield return new AiStreamEvent(delta, 0, 0, false);
                        }
                    }
                    // Match TradingView: empty and metadata-only parts are not answer failures.
                    else if (part.EnumerateObject().Any(property =>
                        property.Name is not ("text" or "thought" or "thoughtSignature" or "partMetadata")))
                    {
                        failed = true; // Tool calls or other non-text output cannot be complete source.
                    }
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        yield return new AiStreamEvent(null, inputTokens, candidateTokens + thinkingTokens, true,
            finishReason ?? "stream_ended", failed || finishReason != "STOP" || !hasText,
            Math.Clamp(cachedInputTokens, 0, inputTokens));
    }

    private static string PrepareSystemPrompt(string systemPrompt)
    {
        // Keep namespace guidance without presenting the stock NinjaTrader scaffold as output.
        // Change only the known core-prompt catalog, never customer source or retrieved examples.
        if (!systemPrompt.StartsWith("CORE ROLE", StringComparison.Ordinal))
            return systemPrompt;
        const string introduction = "For standard Indicators and Strategies, use the standard NinjaTrader namespace declarations where applicable, including:";
        const string preservation = "Do not remove a standard namespace merely because it is not currently referenced when doing so provides no benefit.";
        var ruleStart = systemPrompt.IndexOf("NINJATRADER NAMESPACE RULE", StringComparison.Ordinal);
        if (ruleStart < 0) return systemPrompt;
        var ruleEnd = systemPrompt.IndexOf("CHANGE PRESERVATION", ruleStart, StringComparison.Ordinal);
        var start = systemPrompt.IndexOf(introduction, ruleStart, StringComparison.Ordinal);
        if (start < 0 || ruleEnd < 0 || start >= ruleEnd) return systemPrompt;
        var end = systemPrompt.IndexOf(preservation, start, StringComparison.Ordinal);
        if (end < 0 || end >= ruleEnd) return systemPrompt;
        var declarations = systemPrompt[(start + introduction.Length)..end]
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (declarations.Length == 0 || declarations.Any(line =>
            !line.StartsWith("using ", StringComparison.Ordinal) || !line.EndsWith(';')))
            return systemPrompt;
        var catalog = string.Join(", ", declarations.Select(line => line[6..^1]));
        var guidance = "Namespace reference for standard Indicators and Strategies: " + catalog + ".\n\n" +
            "For new source files, generate only the using directives required by the types actually referenced. " +
            "Do not reproduce the complete stock NinjaTrader Using declarations scaffold. " +
            "For existing sources, preserve their using directives and unrelated code.\n\n";
        return systemPrompt[..start] + guidance + systemPrompt[end..];
    }

}
