using System.Globalization;
using System.IO.Compression;
using Microsoft.AspNetCore.Http.HttpResults;
using NinjaTrader_Xen.Endpoints;
using NinjaTrader_Xen.Models;

namespace NinjaTrader_Xen.Tests;

public sealed class AddOnExportTests
{
    [Theory]
    [InlineData("Indicator", "Indicators", "existing-indicator")]
    [InlineData("Strategy", "Strategies", "existing-strategy")]
    public void PackageIncludesAuthorVersionAndReleaseNotes(string type, string folder, string task)
    {
        var source = $"namespace NinjaTrader.NinjaScript.{folder} {{ public class Example : {type} {{ }} }} // café";
        var before = DateTimeOffset.UtcNow;
        using var archive = Export(task, "\n" + source + "\n", " 1.2.0-beta.1 ", " Fixed breakout detection.\nImproved café labels. ");
        Assert.Equal(3, archive.Entries.Count);
        Assert.Contains("<Version>8.0.0.9</Version>", Read(archive, "Info.xml"));
        Assert.Equal(source, Read(archive, $"{folder}/Example.cs"));

        var note = Read(archive, "VERSION.txt");
        Assert.Contains("Script: Example", note);
        Assert.Contains($"Type: {type}", note);
        Assert.Contains($"Source file: {folder}/Example.cs", note);
        Assert.Contains("Version: 1.2.0-beta.1", note);
        Assert.Contains("Release notes:\nFixed breakout detection.\nImproved café labels.", note.Replace("\r\n", "\n"));
        Assert.DoesNotContain("SHA-256", note);
        Assert.DoesNotContain("Build ID", note);
        var date = note.Split('\n').Single(line => line.StartsWith("Exported (UTC): "))
            .Trim()["Exported (UTC): ".Length..];
        var exported = DateTimeOffset.Parse(date, CultureInfo.InvariantCulture);
        Assert.Equal(TimeSpan.Zero, exported.Offset);
        Assert.InRange(exported, before, DateTimeOffset.UtcNow);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void DownloadsWithoutVersionDefaultToV1(string? version)
    {
        const string source = "namespace NinjaTrader.NinjaScript.Strategies { public class Example : Strategy {} }";
        using var original = Export("existing-strategy", source, version);
        Assert.Contains("Version: v1", Read(original, "VERSION.txt"));
        Assert.Contains("None provided.", Read(original, "VERSION.txt"));
    }

    [Theory]
    [InlineData("1.0\nInjected: value")]
    [InlineData("version with spaces")]
    public void InvalidVersionsAreRejected(string version)
    {
        var result = PreflightBuildEndpoints.DownloadAddOn(
            new PreflightBuildRequest("source", "existing-strategy", version));
        Assert.Equal(400, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public void OversizedMetadataIsRejected()
    {
        var longVersion = PreflightBuildEndpoints.DownloadAddOn(new PreflightBuildRequest(
            "source", "existing-strategy", new string('1', 51)));
        Assert.Equal(400, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(longVersion).StatusCode);
        var result = PreflightBuildEndpoints.DownloadAddOn(new PreflightBuildRequest(
            "source", "existing-strategy", "1.0.0", new string('x', 4001)));
        Assert.Equal(400, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(result).StatusCode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(25)]
    public async Task ProjectExportUsesVersionOfMatchingSourceIncludingV1(int expectedVersion)
    {
        var source = $"namespace NinjaTrader.NinjaScript.Strategies {{ public class Example : Strategy {{ }} }} // revision {expectedVersion}";
        var snapshots = Enumerable.Range(1, 25).Reverse().Select(version => (
            (long)version,
            $"namespace NinjaTrader.NinjaScript.Strategies {{ public class Example : Strategy {{ }} }} // revision {version}"));
        var version = await ProjectEndpoints.FindExportVersionAsync("\n" + source + "\n", Snapshots(snapshots));
        Assert.Equal($"v{expectedVersion}", version);
        using var archive = Export("existing-strategy", source, version);
        Assert.Contains($"Version: v{expectedVersion}", Read(archive, "VERSION.txt"));
        Assert.Equal(source, Read(archive, "Strategies/Example.cs"));
    }

    [Fact]
    public async Task RestoredSourceUsesItsNewestMatchingSnapshotNumber()
    {
        var version = await ProjectEndpoints.FindExportVersionAsync("original", Snapshots(
            [(3L, "original"), (2L, "changed"), (1L, "original")]));
        Assert.Equal("v3", version);
    }

    [Theory]
    [InlineData("unsaved source")]
    [InlineData("SAVED SOURCE")]
    public async Task SourceWithoutASavedVersionDefaultsToV1(string source)
    {
        var version = await ProjectEndpoints.FindExportVersionAsync(source, Snapshots(
            [(2L, "new source"), (1L, "saved source")]));
        Assert.Equal("v1", version);
        using var archive = Export("existing-strategy",
            "namespace NinjaTrader.NinjaScript.Strategies { public class Example : Strategy {} }", version);
        Assert.Contains("Version: v1", Read(archive, "VERSION.txt"));
    }

    private static async IAsyncEnumerable<(long VersionNumber, string Source)> Snapshots(
        IEnumerable<(long VersionNumber, string Source)> snapshots)
    {
        foreach (var snapshot in snapshots)
        {
            await Task.Yield();
            yield return snapshot;
        }
    }

    private static ZipArchive Export(string task, string source, string? version = null, string? notes = null)
    {
        var result = Assert.IsType<FileContentHttpResult>(PreflightBuildEndpoints.DownloadAddOn(
            new PreflightBuildRequest(source, task, version, notes)));
        Assert.Equal("application/zip", result.ContentType);
        Assert.Equal("Example-Addon.zip", result.FileDownloadName);
        return new ZipArchive(new MemoryStream(result.FileContents.ToArray()), ZipArchiveMode.Read);
    }

    private static string Read(ZipArchive archive, string path)
    {
        using var reader = new StreamReader(Assert.IsType<ZipArchiveEntry>(archive.GetEntry(path)).Open());
        return reader.ReadToEnd();
    }

}
