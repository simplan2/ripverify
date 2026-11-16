namespace RipVerify.Core.Models;

/// <summary>
/// Source of a single piece of verification evidence. Evidence is presented to the
/// user as context; it does not replace the final <see cref="VerificationStatus"/>.
/// </summary>
public enum EvidenceKind
{
    Container,
    AccurateRip,
    Ctdb,
    DbPoweramp,
    RipLog,
    CueOrigin,
    Isrc,
    StreamingMetadata,
    SpectrumAvailability,
    SpectrumCutoff,
    SpectrumShape,
    SpectrumWall,
    SpectrumConsensus
}
