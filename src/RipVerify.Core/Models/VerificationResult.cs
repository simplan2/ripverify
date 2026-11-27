namespace RipVerify.Core.Models;

public sealed record VerificationResult
{
    public string AlbumPath { get; init; } = string.Empty;
    public string? CuePath { get; init; }
    public CueOrigin CueOrigin { get; init; } = CueOrigin.Original;
    public DbPowerampEvidence DbPoweramp { get; init; } = DbPowerampEvidence.Empty;
    public AccurateRipStatus AccurateRipStatus { get; init; }
    public string AccurateRipId { get; init; } = string.Empty;
    public int AccurateRipMatches { get; init; }
    public int AccurateRipMismatches { get; init; }
    public int ConfidenceScore { get; init; }
    public CtdbStatus CtdbStatus { get; init; } = CtdbStatus.Unprocessable;
    public string CtdbTocId { get; init; } = string.Empty;
    public int CtdbConfidenceScore { get; init; }
    public int CtdbMatches { get; init; }
    public int CtdbMismatches { get; init; }
    public int? DriveOffset { get; init; }
    public bool CtdbParityAvailable { get; init; }
    public IReadOnlyList<TrackVerificationResult> TrackResults { get; init; } = Array.Empty<TrackVerificationResult>();
    public IReadOnlyList<CtdbDiscComparison> CtdbDiscComparisons { get; init; } = Array.Empty<CtdbDiscComparison>();
    public IReadOnlyList<OffsetAttempt> OffsetAttempts { get; init; } = Array.Empty<OffsetAttempt>();
    public string DiscCrc32 { get; init; } = string.Empty;
    public string DiscCrc32WithoutNull { get; init; } = string.Empty;
    public string DiscLogCrc32 { get; init; } = string.Empty;
    public string AppliedPregap { get; init; } = string.Empty;
    public string AppliedDataTrackLength { get; init; } = string.Empty;
    public int? AppliedOffsetSamples { get; init; }
    public IReadOnlyList<string> Diagnostics { get; init; } = Array.Empty<string>();
    public DateTimeOffset VerifiedAt { get; init; }
    public IReadOnlyList<string> ParserWarnings { get; init; } = Array.Empty<string>();
    public string RawLog { get; init; } = string.Empty;
}

public sealed record TrackVerificationResult
{
    public int TrackNumber { get; init; }
    public AccurateRipStatus AccurateRipStatus { get; init; } = AccurateRipStatus.Unprocessable;
    public int AccurateRipV1 { get; init; }
    public int AccurateRipV2 { get; init; }
    public int AccurateRipTotal { get; init; }
    public string AccurateRipHash { get; init; } = string.Empty;
    public string AccurateRipStatusText { get; init; } = string.Empty;
    public CtdbStatus CtdbStatus { get; init; } = CtdbStatus.Unprocessable;
    public int CtdbConfidence { get; init; }
    public int CtdbTotal { get; init; }
    public string CtdbStatusText { get; init; } = string.Empty;
    public int? SampleCount { get; init; }
    public IReadOnlyList<string> SampleRanges { get; init; } = Array.Empty<string>();
    public int? AlternativeConfidence { get; init; }
    public int? AlternativeSampleCount { get; init; }
    public IReadOnlyList<string> AlternativeSampleRanges { get; init; } = Array.Empty<string>();
    public double? Peak { get; init; }
    public string Crc32 { get; init; } = string.Empty;
    public string Crc32WithoutNull { get; init; } = string.Empty;
    public string LogCrc32 { get; init; } = string.Empty;
    public string RawCtdbLine { get; init; } = string.Empty;
    public string RawAccurateRipLine { get; init; } = string.Empty;
}

public sealed record CtdbDiscComparison
{
    public string CtdbId { get; init; } = string.Empty;
    public int Confidence { get; init; }
    public int Total { get; init; }
    public int? SampleCount { get; init; }
    public IReadOnlyList<string> SampleRanges { get; init; } = Array.Empty<string>();
    public string StatusText { get; init; } = string.Empty;
    public string RawLine { get; init; } = string.Empty;
}

public sealed record OffsetAttempt
{
    public int Offset { get; init; }
    public IReadOnlyList<OffsetTrackResult> Tracks { get; init; } = Array.Empty<OffsetTrackResult>();
}

public sealed record OffsetTrackResult
{
    public int TrackNumber { get; init; }
    public string Hash { get; init; } = string.Empty;
    public int Confidence { get; init; }
    public int Total { get; init; }
    public string StatusText { get; init; } = string.Empty;
}
