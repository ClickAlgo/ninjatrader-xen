using NinjaTrader_Xen.Models;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace NinjaTrader_Xen.Services;

public sealed class ClaudeStreamingClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : IAiStreamingProvider
{
    public string DisplayName => "Claude";
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(configuration["Claude:ApiKey"]);

    public bool Supports(string model) =>
        model.StartsWith("claude-", StringComparison.OrdinalIgnoreCase);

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
        var messages = history
            .Select(turn => new
            {
                role = turn.Role.ToLowerInvariant(),
                content = turn.Content
            })
            .Cast<object>()
            .ToList();
        var userContent = new List<object>
        {
            new { type = "text", text = prompt }
        };
        if (image is not null)
        {
            userContent.Add(new
            {
                type = "image",
                source = new
                {
                    type = "base64",
                    media_type = image.MediaType,
                    data = image.Base64Data
                }
            });
        }
        messages.Add(new { role = "user", content = userContent });

        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["stream"] = true,
            ["max_tokens"] = Math.Min(maximumOutputTokens, ResponseLimits.ForModel(configuration, model)),
            ["system"] = systemPrompt,
            ["messages"] = messages
        };
        if (model.Equals("claude-opus-5-6", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("claude-sonnet-5-6", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("claude-opus-5-5", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("claude-sonnet-5-5", StringComparison.OrdinalIgnoreCase))
        {
            body["thinking"] = new { type = "adaptive" };
            body["output_config"] = new { effort = "low" };
        }
        else
        {
            body["thinking"] = new { type = "disabled" };
        }

        using var response = await SendAsync(body, cancellationToken);
        string? stopReason = null;
        var terminalReceived = false;
        var inputTokens = 0;
        var outputTokens = 0;

        await foreach (var payload in StreamingJson.ReadSse(
            response,
            cancellationToken))
        {
            if (!payload.TryGetProperty("type", out var typeProperty))
                continue;

            switch (typeProperty.GetString())
            {
                case "message_start"
                    when payload.TryGetProperty("message", out var message) &&
                         message.TryGetProperty("usage", out var startUsage):
                    inputTokens = StreamingJson.ReadInt(
                        startUsage,
                        "input_tokens");
                    break;

                case "content_block_delta"
                    when payload.TryGetProperty("delta", out var deltaObject) &&
                         deltaObject.TryGetProperty("text", out var textProperty):
                    var delta = textProperty.GetString();
                    if (!string.IsNullOrEmpty(delta))
                        yield return new AiStreamEvent(delta, 0, 0, false);
                    break;

                case "message_delta"
                    when payload.TryGetProperty("usage", out var deltaUsage):
                    if (payload.TryGetProperty("delta", out var messageDelta) &&
                        messageDelta.TryGetProperty("stop_reason", out var reason))
                        stopReason = reason.GetString();
                    outputTokens = StreamingJson.ReadInt(
                        deltaUsage,
                        "output_tokens");
                    break;

                case "message_stop":
                    terminalReceived = true;
                    yield return new AiStreamEvent(
                        null,
                        inputTokens,
                        outputTokens,
                        true, stopReason, stopReason is not ("end_turn" or "stop_sequence"));
                    break;
            }
        }
        if (!terminalReceived)
            yield return new AiStreamEvent(null, inputTokens, outputTokens, true, "stream_ended", true);
    }

    private async Task<HttpResponseMessage> SendAsync(
        object body,
        CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient("claude");
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/messages")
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

        var errorBody = await response.Content.ReadAsStringAsync(
            cancellationToken);
        response.Dispose();
        var errorDetail = string.IsNullOrWhiteSpace(errorBody)
            ? string.Empty
            : $" {errorBody.Trim()}";
        throw new InvalidOperationException(
            $"Claude request failed with status {(int)response.StatusCode}.{errorDetail}");
    }
}
