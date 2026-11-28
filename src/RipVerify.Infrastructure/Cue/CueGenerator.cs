using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;

namespace RipVerify.Infrastructure.Cue;

public sealed class CueGenerator : ICueGenerator
{
    private static readonly string[] DurationWarning = new[] { "CueFixer_GeneratedFromDurations" };

    public Task<CueSheet?> GenerateAsync(AlbumMetadata metadata, CancellationToken cancellationToken)
    {
        if (metadata.Tracks.Count == 0)
        {
            return Task.FromResult<CueSheet?>(null);
        }

        return Task.FromResult<CueSheet?>(GenerateFromMetadata(metadata, DurationWarning));
    }

    private static CueSheet GenerateFromMetadata(AlbumMetadata source, IReadOnlyList<string> notes)
    {
        var tracks = new List<CueTrack>();
        for (var i = 0; i < source.Tracks.Count; i++)
        {
            var trackFile = Path.GetFileName(source.Tracks[i].FilePath);
            tracks.Add(new CueTrack
            {
                Number = source.Tracks[i].Number,
                FileName = trackFile,
                Start = TimeSpan.Zero,
                Pregap = TimeSpan.Zero
            });
        }

        return new CueSheet
        {
            FilePath = string.Empty,
            Encoding = "UTF-8",
            Tracks = tracks,
            WasGenerated = true,
            RepairNotes = notes,
            Origin = CueOrigin.GeneratedFromMetadata
        };
    }
}
