namespace NinjaTrader_Xen.Models;

public sealed record PreflightBuildRequest(
    string Code,
    string Task,
    string? Version = null,
    string? ReleaseNotes = null);

public sealed record PreflightBuildError(
    string? File,
    int? Line,
    int? Column,
    string Code,
    string Message);

public sealed record PreflightBuildResult(
    bool Success,
    IReadOnlyList<PreflightBuildError> Errors,
    long DurationMilliseconds);
