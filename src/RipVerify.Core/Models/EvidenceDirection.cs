namespace RipVerify.Core.Models;

/// <summary>
/// Direction in which a piece of evidence points.
/// </summary>
public enum EvidenceDirection
{
    SupportsLossless,
    SuggestsLossy,
    Neutral
}
