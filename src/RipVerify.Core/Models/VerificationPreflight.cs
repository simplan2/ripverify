namespace RipVerify.Core.Models;

public enum VerificationPreflightSeverity
{
    Warning,
    Error
}

public sealed record VerificationPreflightIssue(
    string Key,
    VerificationPreflightSeverity Severity,
    string? Argument = null,
    bool OpenSettings = false);

public sealed record VerificationPreflight
{
    public IReadOnlyList<VerificationPreflightIssue> Issues { get; init; } =
        Array.Empty<VerificationPreflightIssue>();

    public bool HasErrors => Issues.Any(i => i.Severity == VerificationPreflightSeverity.Error);
    public bool HasWarnings => Issues.Any(i => i.Severity == VerificationPreflightSeverity.Warning);
    public bool IsReady => !HasErrors;
}
