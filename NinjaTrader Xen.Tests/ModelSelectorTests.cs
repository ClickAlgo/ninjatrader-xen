using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace NinjaTrader_Xen.Tests;

public sealed class ModelSelectorTests
{
    [Fact]
    public void Homepage_ListsOnlyCurrentModelsInOrder()
    {
        var html = File.ReadAllText(Path.Combine(GetProjectRoot(), "wwwroot", "index.html"));
        var previous = -1;
        foreach (var label in new[] { "GPT Sol 6.2", "Claude Opus 5.6", "Gemini 4 Hydrogen", "Claude Sonnet 5.6", "GPT Luna 6" })
        {
            var position = html.IndexOf("<h3>" + label + "</h3>", StringComparison.Ordinal);
            Assert.True(position > previous);
            previous = position;
        }
        Assert.Contains("Which AI models can I choose?", html);
        Assert.Contains("GPT Luna 6 (low cost)", html);
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(GetProjectRoot(), "chatsettings.json")));
        var pricing = settings.RootElement.GetProperty("Pricing").GetProperty("Models").GetProperty("gemini-4-hydrogen");
        Assert.Equal(1.50m, pricing.GetProperty("InputPer1M").GetDecimal());
        Assert.Equal(0.075m, pricing.GetProperty("CachedInputPer1M").GetDecimal());
        Assert.Equal(7.50m, pricing.GetProperty("OutputPer1M").GetDecimal());
    }

    [Fact]
    public void ModelDropdown_UsesGenerationSettingsWithoutExtraVisibleOptions()
    {
        var root = GetProjectRoot();
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "workspace.html")).Replace("\r\n", "\n");
        var script = File.ReadAllText(Path.Combine(root, "wwwroot", "js", "workspace.js"));

        Assert.DoesNotContain("<optgroup", html);
        Assert.DoesNotContain("latestModelsToggle", html);
        Assert.Contains("id=\"settingsButton\"", html);
        Assert.Contains("value=\"latest\" checked", html);
        Assert.Contains("value=\"established\"", html);
        Assert.Contains("data-model-family=\"openai-sol\" selected>\n                            GPT Sol 6.2", html);
        Assert.Contains("data-model-family=\"openai-luna\">\n                            GPT Luna 6", html);
        Assert.Contains("<legend class=\"settings-accessible-label\">AI model selector</legend>", html);
        Assert.Contains("Latest models", html);
        Assert.Contains("<strong>Previous models</strong>", html);
        Assert.DoesNotContain("value=\"gpt-6-sol\"", html);
        Assert.DoesNotContain("value=\"gpt-5.6-sol\"", html);
        Assert.DoesNotContain("value=\"gpt-5.6-luna\"", html);
        Assert.Contains("Current models include Claude Opus 5.6 and Claude Sonnet 5.6.", html);
        Assert.Contains("Update model selector", html);
        Assert.Contains("const modelGenerationStorageKey = \"nx_model_generation\";", script);
        Assert.Contains(
            "localStorage.getItem(modelGenerationStorageKey) === \"established\"",
            script);
        Assert.Contains(
            "modelForGeneration(\n        defaultModel,",
            script.Replace("\r\n", "\n"));
        Assert.Contains("option.dataset.modelFamily === family", script);
    }

    [Fact]
    public void ModelDropdown_ShowsLunaAndKeepsKimiHidden()
    {
        var root = GetProjectRoot();
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "workspace.html")).Replace("\r\n", "\n");

        Assert.Contains("value=\"gpt-6-luna\"", html);
        Assert.DoesNotContain("value=\"kimi-k2.7-code\"", html);
    }

    [Fact]
    public void ModelDropdown_HidesSonnetButPreservesSavedProjectCompatibility()
    {
        var root = GetProjectRoot();
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "workspace.html")).Replace("\r\n", "\n");
        var script = File.ReadAllText(Path.Combine(root, "wwwroot", "js", "workspace.js"));
        var chatEndpoint = File.ReadAllText(Path.Combine(root, "Endpoints", "ChatEndpoints.cs"));

        Assert.Contains("value=\"claude-sonnet-4-6\" data-project-only-model", html);
        Assert.Contains("hidden disabled>\n                            Claude Sonnet 4.6", html);
        Assert.Contains("makeProjectModelAvailable(projectModel);", script);
        Assert.Contains("resetProjectOnlyModels();", script);
        Assert.Contains("\"claude-sonnet-4-6\"", chatEndpoint);
    }

    [Fact]
    public void ModelDropdown_ReplacesOpus5WithOpus55()
    {
        var root = GetProjectRoot();
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "workspace.html")).Replace("\r\n", "\n");
        var settings = File.ReadAllText(Path.Combine(root, "chatsettings.json"));
        var script = File.ReadAllText(Path.Combine(root, "wwwroot", "js", "workspace.js"));

        Assert.Contains("data-model-family=\"claude-opus\">Claude Opus 5.6", html);
        Assert.DoesNotContain("value=\"claude-opus-5\"", html);
        Assert.Contains("\"claude-opus-5-5\"", settings);
        Assert.DoesNotContain("\"claude-opus-5\":", settings);
        Assert.Contains("[\"claude-opus-5\", \"claude-opus-5-5\"]", script);

        using var config = JsonDocument.Parse(settings);
        var pricing = config.RootElement
            .GetProperty("Pricing")
            .GetProperty("Models")
            .GetProperty("claude-opus-5-5");
        Assert.Equal(4.00m, pricing.GetProperty("InputPer1M").GetDecimal());
        Assert.Equal(20.00m, pricing.GetProperty("OutputPer1M").GetDecimal());
    }

    [Fact]
    public void ModelDropdown_PreservesConfiguredModelOrder()
    {
        var root = GetProjectRoot();
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "workspace.html")).Replace("\r\n", "\n");

        var solIndex = html.IndexOf("value=\"gpt-6.2-sol\"", StringComparison.Ordinal);
        var opusIndex = html.IndexOf("value=\"claude-opus-5-6\"", StringComparison.Ordinal);

        Assert.True(solIndex >= 0 && solIndex < opusIndex);
        var geminiIndex = html.IndexOf("value=\"gemini-4-hydrogen\"", StringComparison.Ordinal);
        var sonnetIndex = html.IndexOf("value=\"claude-sonnet-5-6\"", StringComparison.Ordinal);
        var currentLunaIndex = html.IndexOf("value=\"gpt-6-luna\"", StringComparison.Ordinal);
        Assert.True(opusIndex < geminiIndex && geminiIndex < sonnetIndex && sonnetIndex < currentLunaIndex);
        Assert.DoesNotContain("value=\"gpt-5.3-codex\"", html);
    }

    [Fact]
    public void ModelPersistence_PreservesDefaultAndMarksLunaLowCost()
    {
        var root = GetProjectRoot();
        var script = File.ReadAllText(Path.Combine(
            root,
            "wwwroot",
            "js",
            "workspace.js"));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "workspace.html")).Replace("\r\n", "\n");

        Assert.Contains("const defaultModel = \"gpt-6.2-sol\";", script);
        Assert.Contains("data-model-family=\"openai-sol\" selected>\n                            GPT Sol 6.2", html);
        Assert.Contains("localStorage.getItem(\"nx_selected_model\")", script);
        Assert.Contains("modelGenerationForModel(projectModel)", script);
        Assert.Contains(
            "else\n        applyPreferredModelGeneration();",
            script.Replace("\r\n", "\n"));
        Assert.Contains("applyPreferredModelGeneration();", script);
        Assert.Contains("modelForGeneration(", script);
        Assert.Contains("option.disabled = option.hidden;", script);
        Assert.Contains("\"gpt-5.6-luna\"", script);
        Assert.Contains("\"gpt-6-luna\"", script);
        var unsupportedStart = script.IndexOf(
            "const imageUnsupportedModels",
            StringComparison.Ordinal);
        var unsupportedEnd = script.IndexOf(
            "]);",
            unsupportedStart,
            StringComparison.Ordinal);
        var unsupportedModels = script[unsupportedStart..unsupportedEnd];
        Assert.DoesNotContain("\"gpt-5.6-luna\"", unsupportedModels);
    }

    [Fact]
    public void OpenAiProvider_AllowsLunaImageInput()
    {
        var root = GetProjectRoot();
        var provider = File.ReadAllText(Path.Combine(
            root,
            "Services",
            "OpenAiStreamingClient.cs"));

        Assert.Contains(
            "model.Equals(\"gpt-5.6-luna\", StringComparison.OrdinalIgnoreCase)",
            provider);
        Assert.Contains(
            "model.Equals(\"gpt-6-sol\", StringComparison.OrdinalIgnoreCase)",
            provider);
        Assert.Contains(
            "model.Equals(\"gpt-6-luna\", StringComparison.OrdinalIgnoreCase)",
            provider);
    }

    [Fact]
    public void Gpt6Models_HavePricingAndEndpointAllowlistEntries()
    {
        var root = GetProjectRoot();
        var settings = File.ReadAllText(Path.Combine(root, "chatsettings.json"));
        var chatEndpoint = File.ReadAllText(Path.Combine(root, "Endpoints", "ChatEndpoints.cs"));
        var requirementsEndpoint = File.ReadAllText(Path.Combine(root, "Endpoints", "RequirementsEndpoints.cs"));

        using var config = JsonDocument.Parse(settings);
        var models = config.RootElement.GetProperty("Pricing").GetProperty("Models");
        Assert.Equal(2.00m, models.GetProperty("gpt-6.1-sol").GetProperty("InputPer1M").GetDecimal());
        Assert.Equal(10.00m, models.GetProperty("gpt-6.1-sol").GetProperty("OutputPer1M").GetDecimal());
        Assert.Equal(0.10m, models.GetProperty("gpt-6.1-sol").GetProperty("CachedInputPer1M").GetDecimal());
        Assert.False(models.TryGetProperty("gpt-5.3-codex", out _));
        Assert.Equal(2.00m, models.GetProperty("gpt-6-sol").GetProperty("InputPer1M").GetDecimal());
        Assert.Equal(10.00m, models.GetProperty("gpt-6-sol").GetProperty("OutputPer1M").GetDecimal());
        Assert.Equal(0.10m, models.GetProperty("gpt-6-luna").GetProperty("InputPer1M").GetDecimal());
        Assert.Equal(0.50m, models.GetProperty("gpt-6-luna").GetProperty("OutputPer1M").GetDecimal());

        foreach (var model in new[] { "gpt-6.2-sol", "gpt-6.1-sol", "gpt-6-luna", "claude-sonnet-5-5", "claude-sonnet-5-6", "claude-opus-5-6" })
        {
            Assert.Contains($"\"{model}\"", chatEndpoint);
            Assert.Contains($"\"{model}\"", requirementsEndpoint);
        }
    }

    [Theory]
    [InlineData("gpt-6-sol", 0.045)]
    [InlineData("gpt-6.1-sol", 0.045)]
    [InlineData("gpt-6.2-sol", 0.045)]
    [InlineData("claude-sonnet-5-6", 0.045)]
    [InlineData("claude-opus-5-6", 0.09)]
    [InlineData("claude-sonnet-5-5", 0.045)]
    [InlineData("gpt-5.6-luna", 0.00525)]
    [InlineData("gpt-6-luna", 0.00225)]
    [InlineData("claude-opus-5-5", 0.09)]
    [InlineData("gpt-5.6-sol", 0.13125)]
    [InlineData("claude-sonnet-4-6", 0.0675)]
    [InlineData("deepseek-v4-pro", 0.004894)]
    [InlineData("kimi-k2.7-code", 0.018562)]
    public void Billing_UsesSelectedModelRates(string model, double expected)
    {
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddJsonFile(Path.Combine(GetProjectRoot(), "chatsettings.json")).Build();
        foreach (var endpoint in new[] { typeof(NinjaTrader_Xen.Endpoints.ChatEndpoints), typeof(NinjaTrader_Xen.Endpoints.RequirementsEndpoints) })
        {
            var calculate = endpoint.GetMethod("CalculateRetailCostGbp",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            Assert.Equal((decimal)expected, (decimal)calculate.Invoke(null, [config, model, 1000, 1000, 0])!);
            var source = File.ReadAllText(Path.Combine(GetProjectRoot(), "Endpoints", endpoint.Name + ".cs"));
            Assert.Contains("request = request with { Model = ModelCompatibility.Resolve(request.Model) };", source);
        }
    }

    [Fact]
    public void NewModels_PreserveHistoricalPricingAndCopyAllSol61Rates()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(GetProjectRoot(), "chatsettings.json")));
        var models = config.RootElement.GetProperty("Pricing").GetProperty("Models");
        Assert.Equal(models.GetProperty("gpt-6.1-sol").ToString(), models.GetProperty("gpt-6.2-sol").ToString());
        Assert.Equal(0.20m, models.GetProperty("gpt-6-sol").GetProperty("CachedInputPer1M").GetDecimal());
        Assert.Equal(2m, models.GetProperty("claude-sonnet-5-5").GetProperty("InputPer1M").GetDecimal());
        Assert.Equal(10m, models.GetProperty("claude-sonnet-5-5").GetProperty("OutputPer1M").GetDecimal());
        var html = File.ReadAllText(Path.Combine(GetProjectRoot(), "wwwroot", "workspace.html"));
        Assert.Contains("data-model-family=\"claude-sonnet\">Claude Sonnet 5.6</option>", html);
        Assert.DoesNotContain("value=\"gpt-6-sol\"", html);
        Assert.DoesNotContain("Upgrade to", html);
        Assert.Contains("Include Claude Opus 5.5 and Claude Sonnet 5.5 alongside the latest models.", html);
    }

    [Theory]
    [InlineData("gpt-6-sol", "gpt-6.1-sol")]
    [InlineData("GPT-6-SOL", "gpt-6.1-sol")]
    [InlineData("gpt-5.3-codex", "gpt-6.1-sol")]
    [InlineData("claude-opus-5", "claude-opus-5-5")]
    [InlineData("gpt-5.6-sol", "gpt-5.6-sol")]
    [InlineData("claude-sonnet-4-6", "claude-sonnet-4-6")]
    public void RequestAliases_ResolveDirectly(string oldModel, string expected) =>
        Assert.Equal(expected, NinjaTrader_Xen.Services.ModelCompatibility.Resolve(oldModel));

    private static string GetProjectRoot(
        [CallerFilePath] string sourceFile = "") =>
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(sourceFile)!,
            ".."));
}
