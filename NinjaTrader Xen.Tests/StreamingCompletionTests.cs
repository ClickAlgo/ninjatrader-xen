using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using NinjaTrader_Xen.Services;

namespace NinjaTrader_Xen.Tests;

public sealed class StreamingCompletionTests
{
    [Theory]
    [InlineData("gpt-6-sol")]
    [InlineData("gpt-6.1-sol")]
    [InlineData("gpt-6.2-sol")]
    [InlineData("gpt-5.6-luna")]
    [InlineData("gpt-6-luna")]
    public async Task OpenAi_SelectedModelUsesResponsesPayloadAndReportedUsage(string model)
    {
        var factory = new StubFactory("data: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":12,\"output_tokens\":34}}}\n");
        var client = new OpenAiStreamingClient(factory, new ConfigurationBuilder().Build());
        var events = new List<AiStreamEvent>();
        await foreach (var item in client.StreamAsync(model, "system", [], "repair", null, 16000, default))
            events.Add(item);
        using var payload = JsonDocument.Parse(Assert.IsType<string>(factory.LastRequestBody));
        Assert.Equal(model, payload.RootElement.GetProperty("model").GetString());
        Assert.True(payload.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal(16000, payload.RootElement.GetProperty("max_output_tokens").GetInt32());
        Assert.False(payload.RootElement.TryGetProperty("temperature", out _));
        Assert.False(payload.RootElement.TryGetProperty("reasoning", out _)); // provider default medium
        Assert.True(client.SupportsImages(model));
        Assert.False(client.Supports("gpt-5.3-codex"));
        AssertTerminal(Assert.Single(events), null!, false, 12, 34);
    }

    [Theory]
    [InlineData("claude-opus-5-5")]
    [InlineData("claude-sonnet-5-5")]
    public async Task Claude_CurrentModelsUseAdaptiveThinkingAtLowEffort(string model)
    {
        var factory = new StubFactory("data: {\"type\":\"message_stop\"}\n");
        var client = new ClaudeStreamingClient(
            factory, new ConfigurationBuilder().Build());

        await foreach (var _ in client.StreamAsync(
            model, "system", [], "prompt", null, 16000, default))
        {
        }

        using var payload = JsonDocument.Parse(Assert.IsType<string>(factory.LastRequestBody));
        Assert.Equal("adaptive",
            payload.RootElement.GetProperty("thinking").GetProperty("type").GetString());
        Assert.Equal("low",
            payload.RootElement.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal(16000, payload.RootElement.GetProperty("max_tokens").GetInt32());
        foreach (var sampling in new[] { "temperature", "top_p", "top_k" })
            Assert.False(payload.RootElement.TryGetProperty(sampling, out _));
        Assert.True(client.SupportsImages(model));
    }

    [Fact]
    public async Task Claude_OtherModelsKeepThinkingDisabled()
    {
        var factory = new StubFactory("data: {\"type\":\"message_stop\"}\n");
        var client = new ClaudeStreamingClient(
            factory, new ConfigurationBuilder().Build());

        await foreach (var _ in client.StreamAsync(
            "claude-sonnet-4-6", "system", [], "prompt", null, 16000, default))
        {
        }

        using var payload = JsonDocument.Parse(Assert.IsType<string>(factory.LastRequestBody));
        Assert.Equal("disabled",
            payload.RootElement.GetProperty("thinking").GetProperty("type").GetString());
        Assert.False(payload.RootElement.TryGetProperty("output_config", out _));
    }

    [Theory]
    [InlineData("end_turn", false)]
    [InlineData("stop_sequence", false)]
    [InlineData("max_tokens", true)]
    [InlineData("refusal", true)]
    [InlineData("model_context_window_exceeded", true)]
    [InlineData("pause_turn", true)]
    [InlineData("tool_use", true)]
    public async Task Claude_PreservesUsageAndStopReason(string reason, bool incomplete)
    {
        var stream = """
            data: {"type":"message_start","message":{"usage":{"input_tokens":120}}}
            data: {"type":"content_block_delta","delta":{"text":"partial code"}}
            """ + "\n" +
            $$$"""data: {"type":"message_delta","delta":{"stop_reason":"{{{reason}}}"},"usage":{"output_tokens":45}}""" +
            "\ndata: {\"type\":\"message_stop\"}\n";
        var events = await Read("claude", stream);
        Assert.Equal("partial code", events[0].Delta);
        AssertTerminal(events[^1], reason, incomplete, 120, 45);
    }

    [Fact]
    public async Task Claude_EofWithoutTerminalIsIncomplete()
    {
        var events = await Read("claude", "data: {}\n");
        AssertTerminal(Assert.Single(events), "stream_ended", true, 0, 0);
    }

    [Fact]
    public async Task OpenAi_PreservesIncompleteReasonAndUsage()
    {
        var stream = """
            data: {"type":"response.output_text.delta","delta":"partial code"}
            data: {"type":"response.incomplete","response":{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},"usage":{"input_tokens":1234,"output_tokens":5678}}}
            """;
        var events = await Read("openai", stream);

        Assert.Equal("partial code", events[0].Delta);
        AssertTerminal(events[^1], "max_output_tokens", true, 1234, 5678);
    }

    [Fact]
    public async Task OpenAi_PreservesCompletedUsage()
    {
        var stream = """
            data: {"type":"response.completed","response":{"status":"completed","usage":{"input_tokens":12,"output_tokens":34}}}
            """;
        var events = await Read("openai", stream);

        AssertTerminal(Assert.Single(events), null!, false, 12, 34);
    }

    [Theory]
    [InlineData("data: {}\n", "stream_ended")]
    [InlineData("data: {\"type\":\"response.failed\",\"response\":{}}\n", "provider_failed")]
    [InlineData("data: {\"type\":\"response.refusal.done\"}\ndata: {\"type\":\"response.completed\",\"response\":{}}\n", "refusal")]
    [InlineData("data: {\"type\":\"response.completed\",\"response\":{\"output\":[{\"content\":[{\"type\":\"refusal\"}]}]}}\n", "refusal")]
    public async Task OpenAi_FailedRefusedOrMissingTerminalCannotSucceed(string stream, string reason)
    {
        var events = await Read("openai", stream);
        AssertTerminal(events[^1], reason, true, 0, 0);
    }

    [Theory]
    [InlineData("gpt-6-sol", "gpt-6.1-sol")]
    [InlineData("gpt-5.3-codex", "gpt-6.1-sol")]
    [InlineData("claude-opus-5", "claude-opus-5-5")]
    [InlineData("gpt-6.2-sol", "gpt-6.2-sol")]
    [InlineData("claude-sonnet-5-5", "claude-sonnet-5-5")]
    public async Task Router_UsesCanonicalModelInProviderPayload(string model, string expected)
    {
        var factory = new StubFactory("data: [DONE]\n");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenAI:ApiKey"] = "test", ["Claude:ApiKey"] = "test"
        }).Build();
        var client = new AiStreamingClient([new OpenAiStreamingClient(factory, config), new ClaudeStreamingClient(factory, config)]);
        Assert.True(client.IsConfigured(model));
        Assert.True(client.SupportsImages(model));
        await foreach (var _ in client.StreamAsync(model, "NinjaTrader prompt", [], "repair", null, 3000, default)) { }
        using var payload = JsonDocument.Parse(factory.LastRequestBody!);
        Assert.Equal(expected, payload.RootElement.GetProperty("model").GetString());
    }

    [Theory]
    [InlineData("openai", 32000, 32000)]
    [InlineData("claude", 32000, 32000)]
    [InlineData("deepseek", 32000, 32000)]
    [InlineData("moonshot", 32000, 32000)]
    [InlineData("openai", 100000, 32000)]
    [InlineData("claude", 4000, 4000)]
    [InlineData("deepseek", 4000, 4000)]
    [InlineData("moonshot", 4000, 4000)]
    public async Task ProviderPayload_RespectsApplicationAndCreditLimits(string provider, int requested, int expected)
    {
        await AssertProviderLimit(provider, requested, expected, new ConfigurationBuilder().Build());
    }

    [Theory]
    [InlineData("openai")]
    [InlineData("claude")]
    [InlineData("deepseek")]
    [InlineData("moonshot")]
    public async Task ProviderPayload_RespectsLowerModelLimit(string provider)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AI:Models:test:MaximumOutputTokens"] = "12000"
        }).Build();
        await AssertProviderLimit(provider, 32000, 12000, config);
    }

    private static async Task AssertProviderLimit(string provider, int requested, int expected, IConfiguration config)
    {
        var factory = new StubFactory("data: [DONE]\n");
        IAiStreamingProvider client = provider switch
        {
            "openai" => new OpenAiStreamingClient(factory, config),
            "claude" => new ClaudeStreamingClient(factory, config),
            "deepseek" => new DeepSeekStreamingClient(factory, config),
            _ => new MoonshotStreamingClient(factory, config)
        };
        await foreach (var item in client.StreamAsync("test", "system", [], "repair source", null, requested, default)) { }
        using var payload = JsonDocument.Parse(factory.LastRequestBody!);
        Assert.Equal(expected, payload.RootElement.GetProperty(provider == "openai" ? "max_output_tokens" : "max_tokens").GetInt32());
    }

    private static void AssertTerminal(AiStreamEvent item, string reason,
        bool incomplete, int input, int output)
    {
        Assert.True(item.Completed);
        Assert.Equal(reason, item.StopReason);
        Assert.Equal(incomplete, item.Incomplete);
        Assert.Equal(input, item.InputTokens);
        Assert.Equal(output, item.OutputTokens);
    }

    private static async Task<List<AiStreamEvent>> Read(string provider, string sse)
    {
        var factory = new StubFactory(sse);
        var config = new ConfigurationBuilder().Build();
        IAiStreamingProvider client = provider == "openai"
            ? new OpenAiStreamingClient(factory, config)
            : new ClaudeStreamingClient(factory, config);
        var result = new List<AiStreamEvent>();
        await foreach (var item in client.StreamAsync("test", "", [], "", null, 16000, default))
            result.Add(item);
        return result;
    }

    private sealed class StubFactory(string sse) : IHttpClientFactory
    {
        public string? LastRequestBody { get; private set; }

        public HttpClient CreateClient(string name) =>
            new(new StubHandler(sse, body => LastRequestBody = body))
            { BaseAddress = new Uri("https://example.invalid/") };
    }

    private sealed class StubHandler(string sse, Action<string> capture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            capture(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
            };
        }
    }
}
