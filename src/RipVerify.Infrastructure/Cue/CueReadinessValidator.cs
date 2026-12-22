using System.Globalization;
using RipVerify.Core.Models;
using RipVerify.Infrastructure.Audio;

namespace RipVerify.Infrastructure.Cue;

public sealed record CueReadinessResult
{
    public bool IsReady => Issues.Count == 0;
    public IReadOnlyList<string> Issues { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public static class CueReadinessValidator
{
    public static CueReadinessResult Validate(CueSheet cue, ScanResult scan)
    {
        var issues = new List<string>();
        var warnings = new List<string>();
        var numbers = cue.Tracks.Select(t => t.Number).ToList();

        if (numbers.Count == 0)
        {
            issues.Add("CueFixer_ReadinessNoTracks");
            return new CueReadinessResult { Issues = issues, Warnings = warnings };
        }

        var outOfRange = numbers.FirstOrDefault(n => n < 1 || n > 99);
        if (outOfRange != 0)
        {
            issues.Add($"CueFixer_ReadinessOutOfRange:{outOfRange.ToString(CultureInfo.InvariantCulture)}");
        }

        var duplicate = numbers.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1)?.Key ?? 0;
        if (duplicate != 0)
        {
            issues.Add($"CueFixer_ReadinessDuplicateTrack:{duplicate.ToString("00", CultureInfo.InvariantCulture)}");
        }

        var audioNumbers = numbers.Where(n => n != 99).OrderBy(n => n).Distinct().ToList();
        if (audioNumbers.Count == 0)
        {
            issues.Add("CueFixer_ReadinessNoTracks");
        }
        else
        {
            var max = audioNumbers[^1];
            var missing = Enumerable.Range(1, max).Where(n => !audioNumbers.Contains(n)).ToList();
            if (missing.Count > 0)
            {
                issues.Add($"CueFixer_ReadinessMissingTracks:{missing.Count.ToString(CultureInfo.InvariantCulture)}|{FormatRanges(missing)}");
            }

            var expected = scan.Album?.ExpectedTrackCount ?? 0;
            if (expected > 0 && expected != audioNumbers.Count)
            {
                if (cue.WasGenerated)
                {
                    issues.Add($"CueFixer_ReadinessTotalTracksMismatch:{expected.ToString(CultureInfo.InvariantCulture)}|{audioNumbers.Count.ToString(CultureInfo.InvariantCulture)}");
                }
                else
                {
                    warnings.Add($"CueFixer_ReadinessTagCountMismatch:{expected.ToString(CultureInfo.InvariantCulture)}|{audioNumbers.Count.ToString(CultureInfo.InvariantCulture)}");
                }
            }
        }

        if (GetIdentityGroupCount(scan) > 1)
        {
            issues.Add("CueFixer_ReadinessMultipleAlbums");
        }

        var nonRedBook = GetNonRedBookTracks(scan);
        if (nonRedBook.Count > 0)
        {
            issues.Add($"CueFixer_ReadinessNonRedBook:{nonRedBook.Count.ToString(CultureInfo.InvariantCulture)}|{FormatRanges(nonRedBook.Select(t => t.Number).Distinct().OrderBy(n => n).ToList())}|{FormatNonRedBookDetails(nonRedBook)}");
        }

        if (cue.WasGenerated)
        {
            if (scan.Album is null || scan.Album.Tracks.Count == 0)
            {
                issues.Add("CueFixer_ReadinessNoMetadata");
            }
            else
            {
                if (scan.Album.HasTrackCountConflict)
                {
                    issues.Add("CueFixer_ReadinessTrackCountConflict");
                }

                if (scan.Album.Tracks.Any(t => !t.HasTrackNumberTag))
                {
                    issues.Add("CueFixer_ReadinessTrackNumberUnknown");
                }

                if (scan.Album.ExpectedTrackCount == 0)
                {
                    warnings.Add("CueFixer_ReadinessTotalTracksUnknown");
                }
            }
        }
        else
        {
            if (scan.Album?.HasTrackCountConflict == true)
            {
                warnings.Add("CueFixer_ReadinessTagConflict");
            }
        }

        return new CueReadinessResult { Issues = issues, Warnings = warnings };
    }

    private static int GetIdentityGroupCount(ScanResult scan)
    {
        var tracks = scan.Album?.Tracks;
        if (tracks is null || tracks.Count < 2) return 0;

        var identities = new HashSet<(string Album, string Artist, uint Disc)>();
        foreach (var track in tracks)
        {
            var folder = MetadataFallback.GetFolderName(track.FilePath);
            var album = MetadataFallback.ResolveAlbum(track.Album, track.FilePath);
            var artist = string.IsNullOrWhiteSpace(track.Artist)
                ? folder
                : track.Artist.Trim();
            identities.Add((
                album.ToUpperInvariant(),
                artist.ToUpperInvariant(),
                track.Disc));
        }

        return identities.Count;
    }

    private static string FormatRanges(List<int> numbers)
    {
        if (numbers.Count == 0) return string.Empty;

        var parts = new List<string>();
        var start = numbers[0];
        var previous = start;

        for (var i = 1; i < numbers.Count; i++)
        {
            var current = numbers[i];
            if (current == previous + 1)
            {
                previous = current;
                continue;
            }

            parts.Add(FormatRange(start, previous));
            start = current;
            previous = current;
        }

        parts.Add(FormatRange(start, previous));
        return string.Join(", ", parts);
    }

    private static string FormatRange(int start, int end) =>
        start == end
            ? start.ToString("00", CultureInfo.InvariantCulture)
            : $"{start.ToString("00", CultureInfo.InvariantCulture)}-{end.ToString("00", CultureInfo.InvariantCulture)}";

    private static List<TrackMetadata> GetNonRedBookTracks(ScanResult scan)
    {
        var tracks = scan.Album?.Tracks;
        if (tracks is null || tracks.Count == 0) return [];

        return tracks
            .Where(t => t.SampleRateHz > 0 || t.BitsPerSample > 0 || t.Channels > 0)
            .Where(t => t.SampleRateHz != 44100 || t.BitsPerSample != 16 || t.Channels != 2)
            .ToList();
    }

    private static string FormatNonRedBookDetails(IReadOnlyList<TrackMetadata> tracks)
    {
        var details = tracks
            .Select(FormatTrackFormat)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return string.Join("; ", details);
    }

    private static string FormatTrackFormat(TrackMetadata track)
    {
        var rate = track.SampleRateHz > 0
            ? (track.SampleRateHz % 1000 == 0
                ? $"{(track.SampleRateHz / 1000).ToString(CultureInfo.InvariantCulture)} kHz"
                : $"{(track.SampleRateHz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture)} kHz")
            : "? kHz";
        var bits = track.BitsPerSample > 0
            ? $"{track.BitsPerSample.ToString(CultureInfo.InvariantCulture)}-bit"
            : "?-bit";
        var channels = track.Channels switch
        {
            1 => "mono",
            2 => "stereo",
            > 0 => $"{track.Channels.ToString(CultureInfo.InvariantCulture)}ch",
            _ => "?ch"
        };
        return $"{bits}/{rate}/{channels}";
    }
}
