namespace RipVerify.Core.Models;

public sealed record AlbumMetadata
{
    public string Album { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public IReadOnlyList<TrackMetadata> Tracks { get; init; } = Array.Empty<TrackMetadata>();
    public int ExpectedTrackCount { get; init; }
    public bool HasTrackCountConflict { get; init; }
    public bool MetadataFallbackUsed { get; init; }
    public DbPowerampEvidence DbPoweramp { get; init; } = DbPowerampEvidence.Empty;
    public byte[]? CoverArtBytes { get; init; }
    public string CoverArtMimeType { get; init; } = "image/jpeg";
    public string? CoverArtSourcePath { get; init; }
}
