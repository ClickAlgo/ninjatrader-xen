using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using NinjaTrader_Xen.Models;
using NinjaTrader_Xen.Services;

namespace NinjaTrader_Xen.Endpoints;

public static class PreflightBuildEndpoints
{
    private const string NinjaTraderArchiveVersion = "8.0.0.9";

    private static readonly HashSet<string> AllowedTasks =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "build-strategy",
            "build-indicator",
            "existing-strategy",
            "existing-indicator",
            "convert-strategy",
            "convert-indicator"
        };

    public static IEndpointRouteBuilder MapPreflightBuildEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/preflight/build",
            Build).RequireAuthorization();
        app.MapPost(
            "/api/preflight/addon",
            DownloadAddOn).RequireAuthorization();
        return app;
    }

    internal static IResult DownloadAddOn(
        PreflightBuildRequest request)
    {
        if (!AllowedTasks.Contains(request.Task))
        {
            return Results.BadRequest(new
            {
                message = "Select a valid NinjaTrader task."
            });
        }

        if (string.IsNullOrWhiteSpace(request.Code) ||
            request.Code.Length > 500_000)
        {
            return Results.BadRequest(new
            {
                message =
                    "A complete NinjaScript source file of 500,000 characters or fewer is required."
            });
        }

        // Chat downloads also use this endpoint and may omit version metadata.
        var version = string.IsNullOrWhiteSpace(request.Version) ? null : request.Version.Trim();
        if (version is not null &&
            !Regex.IsMatch(version, @"\A[A-Za-z0-9][A-Za-z0-9._+\-]{0,49}\z"))
            return Results.BadRequest(new { message = "Enter a version of up to 50 characters using letters, numbers, dots, hyphens, underscores or + (for example, 1.0.0)." });
        if (request.ReleaseNotes?.Length > 4000)
            return Results.BadRequest(new { message = "Release notes must be 4,000 characters or fewer." });
        var releaseNotes = request.ReleaseNotes?.Trim();

        var indicator = request.Task.Contains(
            "indicator",
            StringComparison.OrdinalIgnoreCase);
        var scriptType = indicator ? "Indicator" : "Strategy";
        var scriptFolder = indicator ? "Indicators" : "Strategies";
        var namespaceName =
            $"NinjaTrader.NinjaScript.{scriptFolder}";

        if (!Regex.IsMatch(
                request.Code,
                $@"\bnamespace\s+{Regex.Escape(namespaceName)}\b"))
        {
            return Results.BadRequest(new
            {
                message =
                    $"The source must use the {namespaceName} namespace."
            });
        }

        var classMatch = Regex.Match(
            request.Code,
            $@"\bpublic\s+(?:(?:sealed|partial|abstract)\s+)*class\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*:\s*(?:[A-Za-z_][A-Za-z0-9_.]*\.)?{scriptType}\b");
        if (!classMatch.Success)
        {
            return Results.BadRequest(new
            {
                message =
                    $"Xen could not identify one public NinjaScript {scriptType} class."
            });
        }

        var className = classMatch.Groups["name"].Value;
        var downloadName = Regex.Replace(
            className,
            "Custom",
            string.Empty,
            RegexOptions.IgnoreCase);
        if (string.IsNullOrWhiteSpace(downloadName))
            downloadName = className;

        downloadName = ToReadableScriptName(downloadName);
        var source = request.Code.Trim();
        var sourcePath = $"{scriptFolder}/{className}.cs";

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(
                   output,
                   ZipArchiveMode.Create,
                   leaveOpen: true))
        {
            WriteArchiveEntry(
                archive,
                "Info.xml",
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <NinjaTrader>
                  <Export>
                    <Version>{NinjaTraderArchiveVersion}</Version>
                  </Export>
                </NinjaTrader>
                """);
            WriteArchiveEntry(
                archive,
                sourcePath,
                source);
            WriteArchiveEntry(
                archive,
                "VERSION.txt",
                $"""
                NinjaTrader Xen - Add-On Version Note

                Script: {className}
                Type: {scriptType}
                Source file: {sourcePath}
                Version: {version ?? "v1"}
                Exported (UTC): {DateTimeOffset.UtcNow:O}

                Release notes:
                {(string.IsNullOrEmpty(releaseNotes) ? "None provided." : releaseNotes)}

                Keep this note with your ZIP and quote the script name and version when reporting a problem.
                The version identifies the saved project snapshot or the version entered by the script author.

                This is a source package; NinjaTrader compiles it on import.
                The Version value in Info.xml is NinjaTrader import metadata, not the script version.
                """);
        }

        return Results.File(
            output.ToArray(),
            "application/zip",
            $"{downloadName}-Addon.zip");
    }

    private static string ToReadableScriptName(string className)
    {
        var name = Regex.Replace(
            className,
            "([a-z0-9])([A-Z])",
            "$1 $2");
        name = Regex.Replace(
            name,
            "([A-Z]+)([A-Z][a-z])",
            "$1 $2");

        return Regex.Replace(name, @"\s+", " ").Trim();
    }

    private static void WriteArchiveEntry(
        ZipArchive archive,
        string path,
        string content)
    {
        var entry = archive.CreateEntry(
            path,
            CompressionLevel.Optimal);
        using var writer = new StreamWriter(
            entry.Open(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static async Task<IResult> Build(
        PreflightBuildRequest request,
        NinjaTraderPreflightCompiler compiler,
        HttpContext context,
        ILogger<NinjaTraderPreflightCompiler> logger)
    {
        if (!AllowedTasks.Contains(request.Task))
        {
            return Results.BadRequest(new
            {
                message = "Select a valid NinjaTrader task."
            });
        }

        if (string.IsNullOrWhiteSpace(request.Code) ||
            request.Code.Length > 500_000)
        {
            return Results.BadRequest(new
            {
                message =
                    "A complete NinjaScript source file of 500,000 characters or fewer is required."
            });
        }

        if (!compiler.TryGetConfigurationError(out var configurationError))
        {
            return Results.Json(
                new { message = configurationError },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            var result = await compiler.BuildAsync(
                request.Code,
                context.RequestAborted);
            return Results.Ok(new
            {
                success = result.Success,
                errors = result.Errors,
                durationMilliseconds = result.DurationMilliseconds,
                message = result.Success
                    ? "Xen compiled against its installed NinjaTrader assemblies and checked selected lifecycle rules. Compile and test in NinjaTrader to verify local dependencies and runtime behaviour."
                    : result.Errors.Count > 0 && result.Errors.All(error =>
                        error.Line.HasValue && (error.Code.StartsWith("CS", StringComparison.Ordinal) ||
                                                error.Code.StartsWith("NTX", StringComparison.Ordinal)))
                        ? "Build checks did not pass. Review the diagnostics for code errors or missing assembly references."
                        : "The compiler infrastructure could not complete the check. Retry the check; automatic source repair is unavailable."
            });
        }
        catch (OperationCanceledException)
            when (context.RequestAborted.IsCancellationRequested)
        {
            return Results.Empty;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "The NinjaTrader preflight build infrastructure failed.");
            return Results.Problem(
                title: "Add-on build unavailable",
                detail:
                    "The NinjaTrader add-on build could not be completed. Please try again.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}
