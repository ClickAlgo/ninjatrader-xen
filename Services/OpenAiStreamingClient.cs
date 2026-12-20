using NinjaTrader_Xen.Models;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace NinjaTrader_Xen.Services;

public sealed class OpenAiStreamingClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : IAiStreamingProvider
{
    public string DisplayName => "OpenAI";
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(configuration["OpenAI:ApiKey"]);

    public bool Supports(string model) =>
        model.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase) &&
        !model.Equals("gpt-5.3-codex", StringComparison.OrdinalIgnoreCase);

    public bool SupportsImages(string model) =>
        model.Equals("gpt-5.6-sol", StringComparison.OrdinalIgnoreCase) ||
        model.Equals("gpt-5.6-luna", StringComparison.OrdinalIgnoreCase) ||
        model.Equals("gpt-6-sol", StringComparison.OrdinalIgnoreCase) ||
        model.Equals("gpt-6.1-sol", StringComparison.OrdinalIgnoreCase) ||
        model.Equals("gpt-6.2-sol", StringComparison.OrdinalIgnoreCase) ||
        model.Equals("gpt-6-luna", StringComparison.OrdinalIgnoreCase);

    public IAsyncEnumerable<AiStreamEvent> StreamAsync(
        string model, string systemPrompt, IReadOnlyList<ChatTurn> history,
        string prompt, AiImage? image, int maximumOutputTokens,
        CancellationToken cancellationToken) =>
        StreamCoreAsync(model, systemPrompt, history, prompt, image,
            maximumOutputTokens, cancellationToken, false);

    public IAsyncEnumerable<AiStreamEvent> StreamWithoutReasoningAsync(
        string model, string systemPrompt, IReadOnlyList<ChatTurn> history,
        string prompt, AiImage? image, int maximumOutputTokens,
        CancellationToken cancellationToken) =>
        StreamCoreAsync(model, systemPrompt, history, prompt, image,
            maximumOutputTokens, cancellationToken, true);

    private async IAsyncEnumerable<AiStreamEvent> StreamCoreAsync(
        string model,
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        string prompt,
        AiImage? image,
        int maximumOutputTokens,
        [EnumeratorCancellation] CancellationToken cancellationToken, bool disableReasoning)
    {
        var input = new List<object>
        {
            new
            {
                role = "developer",
                content = new[] { new { type = "input_text", text = systemPrompt } }
            }
        };

        foreach (var turn in history)
        {
            input.Add(new
            {
                role = turn.Role.ToLowerInvariant(),
                content = new[]
                {
                    new
                    {
                        type = turn.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)
                            ? "output_text"
                            : "input_text",
                        text = turn.Content
                    }
                }
            });
        }

        var userContent = new List<object>
        {
            new { type = "input_text", text = prompt }
        };
        if (image is not null)
        {
            if (!SupportsImages(model))
                throw new InvalidOperationException(
                    "The selected OpenAI model does not support image uploads.");

            userContent.Add(new
            {
                type = "input_image",
                image_url =
                    $"data:{image.MediaType};base64,{image.Base64Data}"
            });
        }
        input.Add(new { role = "user", content = userContent });

        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["stream"] = true,
            ["max_output_tokens"] = Math.Min(maximumOutputTokens, ResponseLimits.ForModel(configuration, model)),
            ["input"] = input
        };

        if (disableReasoning) body["reasoning"] = new { effort = "none" };

        using var response = await SendAsync(body, cancellationToken);
        var terminalReceived = false;
        var refused = false;
        await foreach (var payload in StreamingJson.ReadSse(
            response,
            cancellationToken))
        {
            if (!payload.TryGetProperty("type", out var typeProperty))
                continue;

            var type = typeProperty.GetString();
            if (type is "response.refusal.delta" or "response.refusal.done")
                refused = true;
            if (type == "response.output_text.delta" &&
                payload.TryGetProperty("delta", out var deltaProperty))
            {
                var delta = deltaProperty.GetString();
                if (!string.IsNullOrEmpty(delta))
                    yield return new AiStreamEvent(delta, 0, 0, false);
            }
            else if (type is "response.completed" or "response.incomplete" or "response.failed" &&
                     payload.TryGetProperty("response", out var completed))
            {
                var inputTokens = 0;
                var outputTokens = 0;
                if (completed.TryGetProperty("usage", out var usage))
                {
                    inputTokens = StreamingJson.ReadInt(usage, "input_tokens");
                    outputTokens = StreamingJson.ReadInt(usage, "output_tokens");
                }

                terminalReceived = true;
                if (completed.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
                    refused |= output.EnumerateArray().Any(item =>
                        item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array &&
                        content.EnumerateArray().Any(block => block.TryGetProperty("type", out var blockType) &&
                            blockType.GetString() == "refusal"));
                var incomplete = type != "response.completed" || refused;
                string? stopReason = refused ? "refusal" : type == "response.failed" ? "provider_failed" : null;
                if (incomplete &&
                    completed.TryGetProperty("incomplete_details", out var details) &&
                    details.ValueKind == JsonValueKind.Object &&
                    details.TryGetProperty("reason", out var reason))
                {
                    stopReason = reason.GetString();
                }

                yield return new AiStreamEvent(
                    null,
                    inputTokens,
                    outputTokens,
                    true,
                    stopReason,
                    incomplete);
            }
        }
        if (!terminalReceived)
            yield return new AiStreamEvent(null, 0, 0, true, "stream_ended", true);
    }

    private async Task<HttpResponseMessage> SendAsync(
        object body,
        CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient("openai");
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/responses")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body),
                Encoding.UTF8,
                "application/json")
        };

        var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (response.IsSuccessStatusCode)
            return response;

        response.Dispose();
        throw new InvalidOperationException(
            $"OpenAI request failed with status {(int)response.StatusCode}.");
    }
}
