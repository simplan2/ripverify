namespace RipVerify.Core.Models;

/// <summary>
/// A single, user-visible piece of evidence behind a verification result.
/// <see cref="Code"/> is a localization key; <see cref="Detail"/> carries the
/// measured or technical value without embedding language-specific prose.
/// </summary>
public sealed record EvidenceItem
{
    public EvidenceKind Kind { get; init; }
    public EvidenceStrength Strength { get; init; }
    public EvidenceDirection Direction { get; init; }
    public string Code { get; init; } = string.Empty;
    public string? Detail { get; init; }
}
