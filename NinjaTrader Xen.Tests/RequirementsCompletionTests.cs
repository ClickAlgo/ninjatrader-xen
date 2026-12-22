using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using NinjaTrader_Xen.Models;
using NinjaTrader_Xen.Services;

namespace NinjaTrader_Xen.Tests;

public sealed class RequirementsCompletionTests
{
    [Theory]
    [InlineData("max_tokens")]
    [InlineData("model_context_window_exceeded")]
    [InlineData("refusal")]
    [InlineData("stream_ended")]
    public async Task PartialReportCannotBeReturnedAsCompleted(string reason)
    {
        var service = CreateService(reason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ValidateAsync(Request, default));
    }

    [Fact]
    public async Task CompleteReportRetainsReportedUsage()
    {
        var report = await CreateService(null).ValidateAsync(Request, default);
        Assert.Equal("Requirements report", report.Message);
        Assert.Equal(123, report.InputTokens);
        Assert.Equal(45, report.OutputTokens);
        Assert.Equal(100, report.CachedInputTokens);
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
    public async Task ExistingModels_RetainRequirementsReportsWithoutCachedInput(string model)
    {
        var report = await CreateService(null, 0).ValidateAsync(Request with { Model = model }, default);
        Assert.Equal("Requirements report", report.Message);
        Assert.Equal(model, report.Model);
        Assert.Equal(123, report.InputTokens);
        Assert.Equal(45, report.OutputTokens);
        Assert.Equal(0, report.CachedInputTokens);
    }

    private static readonly RequirementsValidationRequest Request =
        new("SMA crossover", "source", "build-strategy", "claude-sonnet-5-5", null);

    private static RequirementsValidationService CreateService(string? reason, int cachedInputTokens = 100,
        [CallerFilePath] string source = "") => new(
            new AiStreamingClient([new ReportProvider(reason, cachedInputTokens)]),
            new TestEnvironment { ContentRootPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..")) });

    private sealed class ReportProvider(string? reason, int cachedInputTokens) : IAiStreamingProvider
    {
        public string DisplayName => "Test";
        public bool IsConfigured => true;
        public bool Supports(string model) => true;
        public bool SupportsImages(string model) => false;
        public async IAsyncEnumerable<AiStreamEvent> StreamAsync(string model, string systemPrompt,
            IReadOnlyList<ChatTurn> history, string prompt, AiImage? image, int maximumOutputTokens,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield return new AiStreamEvent("Requirements report", 0, 0, false);
            if (reason != "stream_ended")
                yield return new AiStreamEvent(null, 123, 45, true, reason, reason is not null, cachedInputTokens);
        }
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Test";
        public string EnvironmentName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
