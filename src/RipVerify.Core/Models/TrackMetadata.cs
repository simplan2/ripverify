namespace RipVerify.Core.Models;

public sealed record TrackMetadata
{
    public int Number { get; init; }
    public bool HasTrackNumberTag { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Album { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public uint Disc { get; init; }
    public string? Isrc { get; init; }
    public TimeSpan Duration { get; init; }
    public int SampleRateHz { get; init; }
    public int BitsPerSample { get; init; }
    public int Channels { get; init; }
    public string FilePath { get; init; } = string.Empty;
    public bool IsIncomplete { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}
