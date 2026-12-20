using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NinjaTrader_Xen.Services;
using Xunit;

namespace NinjaTrader_Xen.Tests;

public sealed class ClassifierReasoningTests
{
    [Fact]
    public async Task ClassifierDisablesReasoningWithoutChangingNormalRequests()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["OpenAI:ApiKey"] = "test-key" }).Build();
        var handler = new RecordingHandler();
        var client = new AiStreamingClient([
            new OpenAiStreamingClient(new TestFactory(handler), configuration)]);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var router = new RequestRouterService(client, configuration, cache, new Environment(), NullLogger<RequestRouterService>.Instance);

        var decision = await router.RouteAsync("build-indicator", "Create an RSI indicator",
            false, null, CancellationToken.None);

        Assert.False(decision.UsedFallback);
        Assert.Equal("build", decision.Intent);
        using (var classifier = JsonDocument.Parse(handler.RequestBody))
        {
            Assert.Equal("none", classifier.RootElement.GetProperty("reasoning").GetProperty("effort").GetString());
            Assert.Equal(220, classifier.RootElement.GetProperty("max_output_tokens").GetInt32());
        }

        await foreach (var _ in client.StreamAsync("gpt-5.6-luna", "system", [],
            "Build RSI", null, 2000, CancellationToken.None)) { }
        using var normal = JsonDocument.Parse(handler.RequestBody);
        Assert.False(normal.RootElement.TryGetProperty("reasoning", out _));
    }

    private sealed class Environment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "ClassifierReasoningTests";
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", ".."));
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("https://api.openai.test/") };
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string RequestBody { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            var delta = JsonSerializer.Serialize(new {
                type = "response.output_text.delta",
                delta = "{\"intent\":\"build\",\"recommendPromptBuilder\":false,\"reason\":\"Simple indicator\"}"
            });
            var terminal = JsonSerializer.Serialize(new {
                type = "response.completed",
                response = new { usage = new { input_tokens = 20, output_tokens = 25 } }
            });
            return new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent($"data: {delta}\n\ndata: {terminal}\n\n",
                    Encoding.UTF8, "text/event-stream")
            };
        }
    }
}
