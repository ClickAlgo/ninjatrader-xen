using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using NinjaTrader_Xen.Services;
using NinjaTrader_Xen.Models;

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
    [InlineData("claude-opus-5-6")]
    [InlineData("claude-sonnet-5-6")]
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
    [InlineData("gemini", 100000, 32000)]
    [InlineData("gemini", 4000, 4000)]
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
    [InlineData("gemini")]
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
            "gemini" => new GeminiStreamingClient(factory, config),
            _ => new MoonshotStreamingClient(factory, config)
        };
        await foreach (var item in client.StreamAsync("test", "system", [], "repair source", null, requested, default)) { }
        using var payload = JsonDocument.Parse(factory.LastRequestBody!);
        Assert.Equal(expected, provider == "gemini"
            ? payload.RootElement.GetProperty("generationConfig").GetProperty("maxOutputTokens").GetInt32()
            : payload.RootElement.GetProperty(provider == "openai" ? "max_output_tokens" : "max_tokens").GetInt32());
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

    [Theory]
    [InlineData(true, "image/png")]
    [InlineData(true, "image/jpeg")]
    [InlineData(true, "image/webp")]
    [InlineData(false, "image/png")]
    public async Task Gemini_RoutesNativePayloadWithContextAndOnlyCurrentUserImage(bool withImage, string mediaType)
    {
        var factory = new StubFactory("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"code\"}]},\"finishReason\":\"STOP\"}]}\n");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Gemini:ApiKey"] = "test"
        }).Build();
        var provider = new GeminiStreamingClient(factory, config);
        var router = new AiStreamingClient([provider]);
        Assert.True(router.IsConfigured("gemini-4-hydrogen"));
        Assert.True(router.SupportsImages("gemini-4-hydrogen"));
        Assert.False(provider.Supports("gpt-6.2-sol"));
        await foreach (var _ in router.StreamAsync("gemini-4-hydrogen", "system instructions",
            [new ChatTurn("user", "old question"), new ChatTurn("assistant", "old answer")],
            "current question", withImage ? new AiImage("screen", mediaType, "YWJj") : null, 3000, default)) { }
        Assert.Equal("/v1beta/models/gemini-4-hydrogen:streamGenerateContent?alt=sse", factory.LastRequestUri!.PathAndQuery);
        using var payload = JsonDocument.Parse(factory.LastRequestBody!);
        var root = payload.RootElement;
        Assert.Equal("system instructions", root.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("LOW", root.GetProperty("generationConfig").GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString());
        var contents = root.GetProperty("contents");
        Assert.Equal(3, contents.GetArrayLength());
        Assert.Equal("old question", contents[0].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("old answer", contents[1].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("model", contents[1].GetProperty("role").GetString());
        Assert.Equal("user", contents[2].GetProperty("role").GetString());
        Assert.Single(contents[0].GetProperty("parts").EnumerateArray());
        Assert.Single(contents[1].GetProperty("parts").EnumerateArray());
        var parts = contents[2].GetProperty("parts");
        Assert.Equal(withImage ? 2 : 1, parts.GetArrayLength());
        Assert.Equal("current question", parts[0].GetProperty("text").GetString());
        if (withImage)
        {
            Assert.Equal(mediaType, parts[1].GetProperty("inlineData").GetProperty("mimeType").GetString());
            Assert.Equal("YWJj", parts[1].GetProperty("inlineData").GetProperty("data").GetString());
        }
    }

    [Theory]
    [InlineData("STOP", false)]
    [InlineData("MAX_TOKENS", true)]
    [InlineData("SAFETY", true)]
    [InlineData("RECITATION", true)]
    [InlineData("OTHER", true)]
    [InlineData(null, true)]
    public async Task Gemini_AccountsForThinkingAndCachedTokensAndRejectsIncompleteCode(string? reason, bool incomplete)
    {
        var candidate = new Dictionary<string, object?>
        {
            ["content"] = new { parts = new object[] { new { text = "private reasoning", thought = true }, new { text = "source code" } } }
        };
        if (reason is not null) candidate["finishReason"] = reason;
        var stream = "data: " + JsonSerializer.Serialize(new { candidates = new[] { candidate } }) + "\n" +
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"thoughtSignature\":\"opaque-provider-metadata\"}]}}]}\n" +
            "data: {\"usageMetadata\":{\"promptTokenCount\":120,\"cachedContentTokenCount\":100,\"candidatesTokenCount\":25,\"thoughtsTokenCount\":30}}\n";
        var events = new List<AiStreamEvent>();
        await foreach (var item in new GeminiStreamingClient(new StubFactory(stream), new ConfigurationBuilder().Build())
            .StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default)) events.Add(item);
        Assert.Equal("source code", events[0].Delta);
        Assert.Equal(2, events.Count);
        AssertTerminal(events[^1], reason ?? "stream_ended", incomplete, 120, 55);
        Assert.Equal(100, events[^1].CachedInputTokens);
    }

    [Theory]
    [InlineData("data: {\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}\n")]
    [InlineData("data: {\"error\":{\"code\":500}}\n")]
    [InlineData("data: {\"candidates\":[{\"finishReason\":\"STOP\"}]}\n")]
    public async Task Gemini_BlockedFailedOrEmptyResponsesAreIncomplete(string stream)
    {
        var client = new GeminiStreamingClient(new StubFactory(stream), new ConfigurationBuilder().Build());
        await foreach (var item in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default))
            Assert.True(item.Incomplete);
    }

    [Fact]
    public async Task Gemini_CancellationCannotProduceCompletion()
    {
        using var cancellation = new CancellationTokenSource();
        var client = new GeminiStreamingClient(new StubFactory("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"partial\"}]}}]}\n"), new ConfigurationBuilder().Build());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var item in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, cancellation.Token))
            {
                Assert.False(item.Completed);
                cancellation.Cancel();
            }
        });
    }

    [Theory]
    [InlineData(typeof(NinjaTrader_Xen.Endpoints.ChatEndpoints))]
    [InlineData(typeof(NinjaTrader_Xen.Endpoints.RequirementsEndpoints))]
    public void Gemini_BillingUsesCachedRateAndThinkingOutput(Type endpoint)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Pricing:Models:gemini-4-hydrogen:InputPer1M"] = "1.50",
            ["Pricing:Models:gemini-4-hydrogen:CachedInputPer1M"] = "0.075",
            ["Pricing:Models:gemini-4-hydrogen:OutputPer1M"] = "7.50",
            ["Currency:UsdToGbp"] = "1", ["Pricing:RetailMargin"] = "0.8"
        }).Build();
        var method = endpoint.GetMethod("CalculateRetailCostGbp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Assert.Equal(25.5375m, method.Invoke(null, [config, "gemini-4-hydrogen", 1000000, 500000, 100000]));
        Assert.InRange(NinjaTrader_Xen.Endpoints.ChatEndpoints.CalculateAffordableOutputTokens(
            config, "gemini-4-hydrogen", "prompt", [], "system", 0.1m, true), 1, 32000);
    }

    [Fact]
    public async Task Gemini_MalformedStreamCannotBecomeCompleteCode()
    {
        var client = new GeminiStreamingClient(new StubFactory("data: {invalid}\n"), new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<JsonException>(async () =>
        {
            await foreach (var _ in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default)) { }
        });
    }

    [Fact]
    public async Task Gemini_SignatureAlongsideToolCallStillCannotCompleteSource()
    {
        var stream = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"partial source\"},{\"thoughtSignature\":\"opaque\",\"functionCall\":{\"name\":\"unexpected_tool\"}}]},\"finishReason\":\"STOP\"}]}\n";
        var client = new GeminiStreamingClient(new StubFactory(stream), new ConfigurationBuilder().Build());
        var events = new List<AiStreamEvent>();
        await foreach (var item in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default))
            events.Add(item);
        Assert.True(events[^1].Incomplete);
    }

    [Theory]
    [InlineData("", "", "STOP", false)]
    [InlineData("FINISH_REASON_UNSPECIFIED", "BLOCK_REASON_UNSPECIFIED", "STOP", false)]
    [InlineData("FINISH_REASON_UNSPECIFIED", "BLOCK_REASON_UNSPECIFIED", null, true)]
    [InlineData("", "SAFETY", "STOP", true)]
    [InlineData("MAX_TOKENS", "BLOCK_REASON_UNSPECIFIED", "STOP", true)]
    public async Task Gemini_DefaultStatusFieldsAreNotFailuresOrCompletion(
        string initialFinish, string blockReason, string? finalFinish, bool incomplete)
    {
        var stream = "data: " + JsonSerializer.Serialize(new
        {
            promptFeedback = new { blockReason },
            candidates = new[] { new { finishReason = initialFinish, content = new { parts = new[] { new { text = "source" } } } } }
        }) + "\n";
        if (finalFinish is not null)
            stream += "data: " + JsonSerializer.Serialize(new { candidates = new[] { new { finishReason = finalFinish } } }) + "\n";
        var client = new GeminiStreamingClient(new StubFactory(stream), new ConfigurationBuilder().Build());
        var events = new List<AiStreamEvent>();
        await foreach (var item in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default))
            events.Add(item);
        Assert.Equal(incomplete, events[^1].Incomplete);
        Assert.Equal(finalFinish ?? "stream_ended", events[^1].StopReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gemini_PartialUsageUpdatesPreserveReportedCountsWithoutDoubleCounting(bool finalFullUsage)
    {
        var stream = """
            data: {"usageMetadata":{"promptTokenCount":120,"cachedContentTokenCount":100,"thoughtsTokenCount":30},"candidates":[{"content":{"parts":[{"text":"source"}]}}]}
            data: {"usageMetadata":{"candidatesTokenCount":10}}
            data: {"usageMetadata":{"candidatesTokenCount":25},"candidates":[{"finishReason":"STOP"}]}
            """ + "\n";
        if (finalFullUsage)
            stream += "data: {\"usageMetadata\":{\"promptTokenCount\":120,\"cachedContentTokenCount\":100,\"thoughtsTokenCount\":30,\"candidatesTokenCount\":25}}\n";
        var events = new List<AiStreamEvent>();
        await foreach (var item in new GeminiStreamingClient(new StubFactory(stream), new ConfigurationBuilder().Build())
            .StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default)) events.Add(item);
        AssertTerminal(events[^1], "STOP", false, 120, 55);
        Assert.Equal(100, events[^1].CachedInputTokens);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Gemini_HttpFailureNeverEmitsCompletedSource(HttpStatusCode status)
    {
        var client = new GeminiStreamingClient(new StubFactory("provider error", status), new ConfigurationBuilder().Build());
        var events = new List<AiStreamEvent>();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default))
                events.Add(item);
        });
        Assert.Empty(events);
        Assert.Contains(((int)status).ToString(), error.Message);
    }

    [Theory]
    [InlineData("{\"error\":{\"code\":500}}")]
    [InlineData("{\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}")]
    public async Task Gemini_FailureAfterStopCannotCompleteSource(string finalPayload)
    {
        var stream = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"source\"}]},\"finishReason\":\"STOP\"}]}\n" +
            "data: " + finalPayload + "\n";
        var client = new GeminiStreamingClient(new StubFactory(stream), new ConfigurationBuilder().Build());
        var events = new List<AiStreamEvent>();
        await foreach (var item in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default))
            events.Add(item);
        Assert.True(events[^1].Incomplete);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"partMetadata\":{\"type\":\"signature\"}}")]
    [InlineData("{\"thoughtSignature\":null}")]
    [InlineData("{\"text\":\"\"}")]
    [InlineData("{\"thoughtSignature\":\"opaque\"}")]
    [InlineData("{\"text\":\"\",\"thoughtSignature\":\"opaque\"}")]
    public async Task Gemini_TradingViewMetadataCasesKeepNormalCompleteSource(string metadataPart)
    {
        const string code = "public class Example : Indicator { void OnStateChange() {} }";
        var answer = "### Overview\n\n```csharp\n" + code + "\n```";
        var stream = "data: " + JsonSerializer.Serialize(new
        {
            candidates = new[] { new { content = new { parts = new[] { new { text = answer } } } } }
        }) + "\n\n" +
            "data: {\"candidates\":[{\"content\":{\"parts\":[" + metadataPart + "]},\"finishReason\":\"STOP\"}],\"usageMetadata\":{\"promptTokenCount\":120,\"candidatesTokenCount\":25,\"thoughtsTokenCount\":30}}\n\n";
        var client = new GeminiStreamingClient(new StubFactory(stream), new ConfigurationBuilder().Build());
        var events = new List<AiStreamEvent>();
        await foreach (var item in client.StreamAsync("gemini-4-hydrogen", "", [], "", null, 3000, default))
            events.Add(item);
        var terminal = events[^1];
        Assert.False(terminal.Incomplete);
        Assert.Equal(code, NinjaTrader_Xen.Endpoints.ChatEndpoints.GetCompleteResponseCode(
            string.Concat(events.Select(item => item.Delta)), terminal.Incomplete));
    }

    [Theory]
    [InlineData("gpt-6.2-sol")]
    [InlineData("claude-opus-5-5")]
    [InlineData("gemini-4-hydrogen")]
    public async Task CurrentProviders_ReturnTheSameCompleteSourceContract(string model)
    {
        const string code = "public class Example : Indicator { void OnStateChange() {} }";
        var answer = "### Overview\n\n```csharp\n" + code + "\n```";
        static string Event(object payload) => "data: " + JsonSerializer.Serialize(payload) + "\n\n";
        var stream = model switch
        {
            "gpt-6.2-sol" => Event(new { type = "response.output_text.delta", delta = answer }) +
                Event(new { type = "response.completed", response = new { usage = new { input_tokens = 120, output_tokens = 55 } } }),
            "claude-opus-5-5" => Event(new { type = "message_start", message = new { usage = new { input_tokens = 120 } } }) +
                Event(new { type = "content_block_delta", delta = new { text = answer } }) +
                Event(new { type = "message_delta", delta = new { stop_reason = "end_turn" }, usage = new { output_tokens = 55 } }) +
                Event(new { type = "message_stop" }),
            _ => Event(new { candidates = new[] { new { content = new { parts = new[] { new { text = answer } } } } } }) +
                Event(new { candidates = new[] { new { content = new { parts = new[] { new { partMetadata = new { kind = "stream" } } } }, finishReason = "STOP" } },
                    usageMetadata = new { promptTokenCount = 120, candidatesTokenCount = 25, thoughtsTokenCount = 30 } })
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenAI:ApiKey"] = "test", ["Claude:ApiKey"] = "test", ["Gemini:ApiKey"] = "test"
        }).Build();
        var factory = new StubFactory(stream);
        var router = new AiStreamingClient([new OpenAiStreamingClient(factory, config),
            new ClaudeStreamingClient(factory, config), new GeminiStreamingClient(factory, config)]);
        var events = new List<AiStreamEvent>();
        await foreach (var item in router.StreamAsync(model, "NinjaTrader system", [], "build indicator", null, 3000, default))
            events.Add(item);
        var terminal = Assert.Single(events, item => item.Completed);
        Assert.False(terminal.Incomplete);
        Assert.Equal(120, terminal.InputTokens);
        Assert.Equal(55, terminal.OutputTokens);
        Assert.Equal(answer, string.Concat(events.Select(item => item.Delta)));
        Assert.Equal(code, NinjaTrader_Xen.Endpoints.ChatEndpoints.GetCompleteResponseCode(answer, terminal.Incomplete));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Gemini_NamespaceReferenceDoesNotRequestTheStockSourceScaffold(string newline)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var core = File.ReadAllText(Path.Combine(root, "SystemPrompts", "v1", "core-system.txt"))
            .Replace("\r\n", "\n").Replace("\n", newline);
        var task = File.ReadAllText(Path.Combine(root, "SystemPrompts", "v1", "build-strategy.txt"));
        const string reference = "NINJATRADER DATABASE EXAMPLES (API REFERENCE ONLY)\n[Reference: RSI]\nRSI(14, 3) and SetTrailStop usage.";
        var current = "CURRENT NINJASCRIPT IMPLEMENTATION START\n#region Using declarations\n" +
            "using System;\nusing System.Collections.Generic;\nusing System.ComponentModel;\n#endregion\n" +
            "public class Existing : Strategy { void OnStateChange() {} }\nCURRENT NINJASCRIPT IMPLEMENTATION END";
        var system = core + "\n\n" + task + "\n\n" + reference + "\n\n" + current;
        var factory = new StubFactory("data: [DONE]\n");
        var client = new GeminiStreamingClient(factory, new ConfigurationBuilder().Build());
        await foreach (var _ in client.StreamAsync("gemini-4-hydrogen", system,
            [new ChatTurn("user", "Keep my existing namespace declarations")], "Add RSI and a trailing stop", null, 3000, default)) { }
        using var request = JsonDocument.Parse(factory.LastRequestBody!);
        var prepared = request.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()!;
        var preparedCore = prepared[..prepared.IndexOf("CHANGE PRESERVATION", StringComparison.Ordinal)];
        Assert.DoesNotContain("using System;\nusing System.Collections.Generic;\nusing System.ComponentModel;",
            preparedCore.Replace("\r\n", "\n"));
        Assert.Contains("System.Collections.Generic", preparedCore);
        Assert.Contains("NinjaTrader.Core.FloatingPoint", preparedCore);
        Assert.Contains("only the using directives required", preparedCore);
        Assert.Contains("preserve their using directives", preparedCore);
        Assert.Contains(task, prepared);
        Assert.Contains(reference, prepared);
        Assert.Contains(current, prepared);
        Assert.Contains(core[core.IndexOf("CHANGE PRESERVATION", StringComparison.Ordinal)..], prepared);
        Assert.Equal("Keep my existing namespace declarations", request.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("gpt-6.2-sol")]
    [InlineData("gpt-6-luna")]
    [InlineData("gpt-6.1-sol")]
    [InlineData("claude-opus-5-5")]
    [InlineData("claude-opus-5-6")]
    [InlineData("claude-sonnet-5-6")]
    [InlineData("claude-sonnet-5-5")]
    [InlineData("claude-sonnet-4-6")]
    [InlineData("deepseek-v4-pro")]
    [InlineData("kimi-k2.7-code")]
    public async Task OtherProviders_RetainDefaultParsingCacheAndOriginalInstructions(string model)
    {
        static string Event(object payload) => "data: " + JsonSerializer.Serialize(payload) + "\n\n";
        const string malformed = "data: {invalid-json}\n\n";
        var openAi = model.StartsWith("gpt-", StringComparison.Ordinal);
        var claude = model.StartsWith("claude-", StringComparison.Ordinal);
        var stream = openAi
            ? Event(new { type = "response.output_text.delta", delta = "Requirements report" }) + malformed +
                Event(new { type = "response.completed", response = new { usage = new { input_tokens = 123, output_tokens = 45 } } })
            : claude
                ? Event(new { type = "message_start", message = new { usage = new { input_tokens = 123 } } }) +
                    Event(new { type = "content_block_delta", delta = new { text = "Requirements report" } }) + malformed +
                    Event(new { type = "message_delta", delta = new { stop_reason = "end_turn" }, usage = new { output_tokens = 45 } }) +
                    Event(new { type = "message_stop" })
                : Event(new { choices = new[] { new { delta = new { content = "Requirements report" } } } }) + malformed +
                    Event(new { usage = new { prompt_tokens = 123, completion_tokens = 45 } });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenAI:ApiKey"] = "test", ["Claude:ApiKey"] = "test", ["Gemini:ApiKey"] = "test",
            ["DeepSeek:ApiKey"] = "test", ["Moonshot:ApiKey"] = "test"
        }).Build();
        var factory = new StubFactory(stream);
        var router = new AiStreamingClient([new OpenAiStreamingClient(factory, config),
            new ClaudeStreamingClient(factory, config), new GeminiStreamingClient(factory, config),
            new DeepSeekStreamingClient(factory, config), new MoonshotStreamingClient(factory, config)]);
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var system = File.ReadAllText(Path.Combine(root, "SystemPrompts", "v1", "core-system.txt"));
        Assert.True(router.IsConfigured(model));
        Assert.Equal(openAi || claude, router.SupportsImages(model));
        var events = new List<AiStreamEvent>();
        await foreach (var item in router.StreamAsync(model, system, [], "verify requirements", null, 3000, default))
            events.Add(item);
        Assert.Equal("Requirements report", string.Concat(events.Select(item => item.Delta)));
        var terminal = Assert.Single(events, item => item.Completed);
        Assert.False(terminal.Incomplete);
        Assert.Equal(123, terminal.InputTokens);
        Assert.Equal(45, terminal.OutputTokens);
        Assert.All(events, item => Assert.Equal(0, item.CachedInputTokens));
        using var request = JsonDocument.Parse(factory.LastRequestBody!);
        Assert.Equal(model, request.RootElement.GetProperty("model").GetString());
        Assert.Equal(3000, request.RootElement.GetProperty(openAi ? "max_output_tokens" : "max_tokens").GetInt32());
        var sentSystem = openAi
            ? request.RootElement.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()
            : claude ? request.RootElement.GetProperty("system").GetString()
            : request.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Equal(system, sentSystem);
    }

    private sealed class StubFactory(string sse, HttpStatusCode status = HttpStatusCode.OK) : IHttpClientFactory
    {
        public string? LastRequestBody { get; private set; }
        public Uri? LastRequestUri { get; private set; }

        public HttpClient CreateClient(string name) =>
            new(new StubHandler(sse, body => LastRequestBody = body, uri => LastRequestUri = uri, status))
            { BaseAddress = new Uri("https://example.invalid/") };
    }

    private sealed class StubHandler(string sse, Action<string> capture, Action<Uri?> captureUri, HttpStatusCode status) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            captureUri(request.RequestUri);
            capture(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
            };
        }
    }
}
