using NinjaTrader_Xen.Endpoints;
using Microsoft.Extensions.Configuration;

namespace NinjaTrader_Xen.Tests;

public sealed class LargeResponsePreflightTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Theory]
    [InlineData("build", true)]
    [InlineData("modify", true)]
    [InlineData("convert", true)]
    [InlineData("repair", true)]
    [InlineData("question", false)]
    [InlineData("analysis", false)]
    public void CompleteSourceGuard_AppliesOnlyToFullFileIntents(
        string intent,
        bool expected)
    {
        Assert.Equal(expected,
            ChatEndpoints.RequiresCompleteSourceResponse(intent, "class Strategy {}"));
    }

    [Theory]
    [InlineData("convert-strategy", 62000, true)]
    [InlineData("convert-strategy", 62001, false)]
    [InlineData("convert-indicator", 62001, false)]
    [InlineData("existing-strategy", 62001, true)]
    public void ConversionSourceSize_IsEnforcedWhenSaving(string task, int length, bool allowed)
    {
        var source = new NinjaTrader_Xen.Models.ExistingCodeSource(
            "test", "Source.txt", "current-source", new string('x', length));
        var error = ExistingCodeEndpoints.ValidateSources(task, [source]);
        Assert.Equal(allowed, error is null);
        if (!allowed)
            Assert.Contains("Adding credit will not increase this limit", error);
    }

    [Fact]
    public void MissingPricing_IsDistinctFromInsufficientCredit()
    {
        var configuration = new ConfigurationBuilder().Build();
        Assert.Equal(-1, ChatEndpoints.CalculateAffordableOutputTokens(
            configuration, "missing", "prompt", [], "system", 110, false));
    }

    [Fact]
    public void CompleteSourceGuard_DoesNotApplyWithoutCurrentCode()
    {
        Assert.False(ChatEndpoints.RequiresCompleteSourceResponse("modify", ""));
    }

    [Theory]
    [InlineData(20_000, 10_000, false)]
    [InlineData(20_346, 16_000, true)]
    [InlineData(62_000, 32_000, true)]
    [InlineData(62_001, 32_000, false)]
    [InlineData(40_000, 10_000, false)]
    [InlineData(20_000, 5_000, false)]
    public void CompleteSourceFit_ReservesChangeAndFramingHeadroom(
        int sourceCharacters,
        int allowance,
        bool expected)
    {
        Assert.Equal(expected,
            ChatEndpoints.CanLikelyFitCompleteSource(
                new string('x', sourceCharacters), allowance));
    }

    [Fact]
    public void OutputCeiling_AllowsThirtyTwoThousandTokens()
    {
        Assert.Equal(32_000, ChatEndpoints.MaximumResponseTokens);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 13_166)]
    [InlineData(2, 27_333)]
    [InlineData(110, 32_000)]
    public void OutputAllowance_RemainsCreditBased(decimal balance, int expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Pricing:Models:test:InputPer1M"] = "15",
                ["Pricing:Models:test:OutputPer1M"] = "15",
                ["Currency:UsdToGbp"] = "0.8",
                ["Pricing:RetailMargin"] = "0.8"
            }).Build();
        Assert.Equal(expected, ChatEndpoints.CalculateAffordableOutputTokens(
            configuration, "test", "short prompt", [], "system", balance, false));
    }

    [Fact]
    public void ModelLimit_ConstrainsAffordabilityEvenWithAmpleCredit()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Pricing:Models:test:InputPer1M"] = "15",
            ["Pricing:Models:test:OutputPer1M"] = "15",
            ["AI:Models:test:MaximumOutputTokens"] = "12000"
        }).Build();
        Assert.Equal(12000, ChatEndpoints.CalculateAffordableOutputTokens(config, "test", "prompt", [], "system", 110, false));
        Assert.False(ChatEndpoints.CanLikelyFitCompleteSource(new string('x', 30000), 12000));
    }

    [Fact]
    public void LargerInputAndImagesStillReduceTheCreditAllowance()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Pricing:Models:test:InputPer1M"] = "15",
            ["Pricing:Models:test:OutputPer1M"] = "15"
        }).Build();
        var baseline = ChatEndpoints.CalculateAffordableOutputTokens(config, "test", "prompt", [], "system", 1, false);
        Assert.True(ChatEndpoints.CalculateAffordableOutputTokens(config, "test", "prompt", [], new string('x', 40000), 1, false) < baseline);
        Assert.True(ChatEndpoints.CalculateAffordableOutputTokens(config, "test", "prompt", [], "system", 1, true) < baseline);
    }

    [Fact]
    public void MemoryAndExistingWorkingCode_AcceptOnlyCompleteFinishedResponses()
    {
        const string code = "public class Example : Strategy { void OnStateChange() {} }";
        var response = "```csharp\n" + code + "\n```";
        Assert.Equal(code, ChatEndpoints.GetCompleteResponseCode(response, false));
        Assert.Empty(ChatEndpoints.GetCompleteResponseCode(response, true));
        Assert.Empty(ChatEndpoints.GetCompleteResponseCode("```csharp\n" + code[..^1] + "\n```", false));
        Assert.Empty(ChatEndpoints.GetCompleteResponseCode("```csharp\n" + code, false));
        Assert.Empty(ChatEndpoints.GetCompleteResponseCode("No complete source returned", false));
        Assert.Empty(ChatEndpoints.GetCompleteResponseCode(response + "\n```csharp\nunfinished", false));
        Assert.True(ProjectEndpoints.IsCompleteNinjaScript("public class Example : Strategy { void OnStateChange() { var text = @\"C:\\\"; /* } */ } }"));
    }

    [Theory]
    [InlineData("build-strategy")]
    [InlineData("existing-strategy")]
    [InlineData("convert-indicator")]
    public void EverySnapshot_RejectsStructurallyPartialSource(string task)
    {
        Assert.False(ProjectEndpoints.IsValidSourceForPersistence(task,
            "public class Example : Strategy { void OnStateChange() {}"));
    }

    [Fact]
    public void RewriteEstimate_IncludesMergeSourcesButExcludesReferenceExamples()
    {
        var state = new NinjaTrader_Xen.Models.ExistingCodeState([
            new("1", "Merge.cs", "additional-source", "merge"),
            new("2", "Example.cs", "reference-source", "example")], [], null);
        Assert.Equal("current\nmerge", ChatEndpoints.GetRewriteSource("current", state));
    }

    [Fact]
    public void AbsoluteSourceLimit_IsCheckedBeforeLowBalance()
    {
        var endpoint = File.ReadAllText(Path.Combine(
            Root, "Endpoints", "ChatEndpoints.cs"));
        var absoluteLimitCheck = endpoint.IndexOf(
            "!CanLikelyFitCompleteSource(rewriteSource, ResponseLimits.ForModel(configuration, request.Model))",
            StringComparison.Ordinal);
        var lowBalanceCheck = endpoint.IndexOf(
            "if (maximumOutputTokens < 800)",
            StringComparison.Ordinal);

        Assert.True(absoluteLimitCheck >= 0);
        Assert.True(lowBalanceCheck > absoluteLimitCheck);
        Assert.Contains("even with additional credit", endpoint);
        Assert.Contains("Ask Xen to analyse it without rewriting the full file", endpoint);
        Assert.Contains(
            "https://help.clickalgo.com/ninjatrader-xen/convert-strategies/#large-strategy-files",
            endpoint);
    }

    [Fact]
    public void AbsoluteSourceLimit_HelpLinkIsRenderedForTheCustomer()
    {
        var script = File.ReadAllText(Path.Combine(
            Root, "wwwroot", "js", "workspace.js"));

        Assert.Contains("requestError.helpUrl = eventData.helpUrl", script);
        Assert.Contains("help.href = error.helpUrl", script);
        Assert.Contains("help.target = \"_blank\"", script);
        Assert.Contains("help.rel = \"noopener\"", script);
        Assert.Contains("Learn why large strategy conversions are limited", script);
    }
}
