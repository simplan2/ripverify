using System.Text;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using RipVerify.Infrastructure.Audio;

namespace RipVerify.Infrastructure.FileSystem;

public sealed class FolderScanner : IFolderScanner
{
    private static readonly string[] AudioExtensions = { ".flac", ".wav", ".ape", ".wv" };
    private static readonly string[] LineSplitArray = { "\r\n", "\n", "\r" };

    private readonly ICueMetadataReader _metadataReader;
    private readonly ICueSanitizer? _cueSanitizer;

    public FolderScanner(ICueMetadataReader metadataReader, ICueSanitizer? cueSanitizer = null)
    {
        _metadataReader = metadataReader;
        _cueSanitizer = cueSanitizer;
    }

    public async Task<ScanResult> ScanAsync(ScanInput input, CancellationToken cancellationToken)
    {
        if (input.Paths.Count == 0)
        {
            return new ScanResult { Kind = ScanInputKind.Unknown, Errors = new[] { "Scanner_NoPathsProvided" } };
        }

        var directories = input.Paths.Where(Directory.Exists).ToList();
        var cueFiles = input.Paths.Where(p => File.Exists(p) && IsCueFile(p)).ToList();
        var audioFiles = input.Paths.Where(p => File.Exists(p) && IsAudioFile(p)).ToList();

        if (cueFiles.Count == 1 && directories.Count == 0 && audioFiles.Count == 0)
        {
            return await ScanCueFileAsync(cueFiles[0], cancellationToken);
        }

        if (directories.Count == 1 && cueFiles.Count == 0 && audioFiles.Count == 0)
        {
            return await ScanDirectoryAsync(directories[0], cancellationToken);
        }

        if (directories.Count == 0 && cueFiles.Count == 0 && audioFiles.Count > 0)
        {
            return await ScanLooseFilesAsync(audioFiles, cancellationToken);
        }

        if (directories.Count >= 1 && audioFiles.Count > 0)
        {
            var result = await ScanDirectoryAsync(directories[0], cancellationToken);
            var loose = await ScanLooseFilesAsync(audioFiles, cancellationToken);
            var warnings = result.Warnings.Concat(loose.Warnings).ToList();
            return result with { Warnings = warnings };
        }

        if (cueFiles.Count > 1)
        {
            return new ScanResult { Kind = ScanInputKind.Unknown, Errors = new[] { "Scanner_MultipleAlbumsInLooseFiles" } };
        }

        return new ScanResult { Kind = ScanInputKind.Unknown, Warnings = new[] { "Scanner_MultipleAlbumsInLooseFiles" } };
    }

    private async Task<ScanResult> ScanCueFileAsync(string cuePath, CancellationToken cancellationToken)
    {
        var albumFolder = Path.GetDirectoryName(cuePath) ?? string.Empty;
        var references = await ReadCueFileReferencesAsync(cuePath, cancellationToken);
        var referencedPaths = references
            .Select(reference => ResolveCueReference(cuePath, reference))
            .Where(path => path is not null)
            .Select(path => path!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var existingReferenced = referencedPaths.Where(File.Exists).ToList();
        var missingReferenced = referencedPaths.Where(path => !File.Exists(path)).ToList();
        var metadataSourceFiles = existingReferenced.Where(IsAudioFile).ToList();

        var warnings = new List<string>();
        var errors = new List<string>();

        if (referencedPaths.Count == 0)
        {
            errors.Add("Scanner_CueNoFileReferences");
        }

        foreach (var missing in missingReferenced)
        {
            errors.Add("Scanner_CueReferencedFileMissing:" + Path.GetFileName(missing));
        }

        AlbumMetadata? metadata = null;
        if (metadataSourceFiles.Count > 0)
        {
            metadata = ValidateTrackIntegrity(await _metadataReader.ReadAlbumMetadataAsync(metadataSourceFiles, cancellationToken));
        }

        if (existingReferenced.Count == 0)
        {
            if (errors.Count == 0)
            {
                errors.Add("Scanner_NoAudioFound");
            }

            return new ScanResult
            {
                Kind = ScanInputKind.Unknown,
                AlbumFolder = albumFolder,
                CuePath = cuePath,
                Warnings = warnings,
                Errors = errors
            };
        }

        var kind = existingReferenced.Count == 1 ? ScanInputKind.SingleImageWithCue : ScanInputKind.AlbumFolder;
        return new ScanResult
        {
            Kind = kind,
            AlbumFolder = albumFolder,
            CuePath = cuePath,
            AudioFilePaths = existingReferenced,
            Album = metadata,
            Warnings = warnings,
            Errors = errors
        };
    }

    private async Task<ScanResult> ScanDirectoryAsync(string directory, CancellationToken cancellationToken)
    {
        var cueFiles = Directory.GetFiles(directory, "*.cue", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var audioFiles = Directory.GetFiles(directory, "*.*", SearchOption.TopDirectoryOnly)
            .Where(IsAudioFile)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var imageFiles = Directory.GetFiles(directory, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var warnings = new List<string>();
        if (cueFiles.Length > 1)
        {
            warnings.Add("Scanner_MultipleCueSelected");
        }

        if (cueFiles.Length == 0 && audioFiles.Count == 0 && imageFiles.Count == 0)
        {
            warnings.Add("Scanner_NoAudioFound");
            return new ScanResult { Kind = ScanInputKind.Unknown, AlbumFolder = directory, Warnings = warnings };
        }

        var cueSelection = await SelectCueAsync(cueFiles, audioFiles, cancellationToken);
        var selectedCuePath = cueSelection.Path;
        if (cueFiles.Length > 0 && cueSelection.MatchedFiles == 0 && audioFiles.Count > 0)
        {
            selectedCuePath = null;
            warnings.Add("Scanner_CueNotMatchingAudio");
        }

        var metadata = audioFiles.Count > 0
            ? await _metadataReader.ReadAlbumMetadataAsync(audioFiles, cancellationToken)
            : null;
        if (metadata is not null)
        {
            metadata = ValidateTrackIntegrity(metadata);

            if (selectedCuePath is not null && _cueSanitizer is not null)
            {
                var cue = await _cueSanitizer.SanitizeAsync(selectedCuePath, cancellationToken);
                metadata = MergeCueMetadata(metadata, cue);
            }
        }

        if (cueFiles.Length > 0 && audioFiles.Count == 1)
        {
            return new ScanResult { Kind = ScanInputKind.SingleImageWithCue, AlbumFolder = directory, CuePath = selectedCuePath, AudioFilePaths = audioFiles, Album = metadata, Warnings = warnings };
        }

        if (cueFiles.Length > 0 && audioFiles.Count > 1)
        {
            return new ScanResult { Kind = ScanInputKind.AlbumFolder, AlbumFolder = directory, CuePath = selectedCuePath, AudioFilePaths = audioFiles, Album = metadata, Warnings = warnings };
        }

        if (cueFiles.Length == 0 && audioFiles.Count > 1)
        {
            return new ScanResult { Kind = ScanInputKind.AlbumFolder, AlbumFolder = directory, AudioFilePaths = audioFiles, Album = metadata };
        }

        if (cueFiles.Length == 0 && audioFiles.Count == 1)
        {
            return new ScanResult { Kind = ScanInputKind.SingleImageWithoutCue, AlbumFolder = directory, AudioFilePaths = audioFiles, Album = metadata, Warnings = new[] { "Scanner_SingleTrackLooseFile" } };
        }

        if (cueFiles.Length == 0 && imageFiles.Count == 1 && audioFiles.Count == 0)
        {
            return new ScanResult { Kind = ScanInputKind.SingleImageWithoutCue, AlbumFolder = directory };
        }

        return new ScanResult { Kind = ScanInputKind.Unknown, AlbumFolder = directory, Warnings = warnings };
    }

    private static async Task<CueSelection> SelectCueAsync(
        string[] cueFiles,
        IReadOnlyList<string> audioFiles,
        CancellationToken cancellationToken)
    {
        if (cueFiles.Length == 0)
        {
            return new CueSelection(null, 0);
        }

        var audioPaths = new HashSet<string>(
            audioFiles.Select(Path.GetFullPath),
            StringComparer.OrdinalIgnoreCase);
        var preferredExtension = GetPreferredAudioExtension(audioFiles);
        CueCandidate? best = null;

        foreach (var cuePath in cueFiles)
        {
            var references = await ReadCueFileReferencesAsync(cuePath, cancellationToken);
            var matchedFiles = references
                .Select(reference => ResolveCueReference(cuePath, reference))
                .Where(path => path is not null && audioPaths.Contains(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var candidate = new CueCandidate(
                cuePath,
                matchedFiles.Count,
                preferredExtension is null
                    ? 0
                    : matchedFiles.Count(path => string.Equals(
                        Path.GetExtension(path),
                        preferredExtension,
                        StringComparison.OrdinalIgnoreCase)));

            if (best is null || candidate.IsBetterThan(best))
            {
                best = candidate;
            }
        }

        return new CueSelection(best!.Path, best!.MatchedFiles);
    }

    private static async Task<IReadOnlyList<string>> ReadCueFileReferencesAsync(
        string cuePath,
        CancellationToken cancellationToken)
    {
        string content;
        try
        {
            content = await ReadCueTextAsync(cuePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }

        var references = new List<string>();
        foreach (var line in content.Split(LineSplitArray, StringSplitOptions.None))
        {
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith("FILE", StringComparison.OrdinalIgnoreCase) ||
                (trimmed.Length > 4 && !char.IsWhiteSpace(trimmed[4])))
            {
                continue;
            }

            var start = trimmed.IndexOf('"');
            var end = trimmed.LastIndexOf('"');
            if (start < 0 || end <= start)
            {
                continue;
            }

            var reference = trimmed.Substring(start + 1, end - start - 1)
                .Replace("\\\"", "\"", StringComparison.Ordinal);
            if (!string.IsNullOrWhiteSpace(reference))
            {
                references.Add(reference);
            }
        }

        return references;
    }

    private static async Task<string> ReadCueTextAsync(string cuePath, CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(cuePath, cancellationToken);
        var hadBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        if (hadBom)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        var content = Encoding.UTF8.GetString(bytes);
        if (!content.Contains('\uFFFD', StringComparison.Ordinal))
        {
            return content;
        }

        try
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static string? ResolveCueReference(string cuePath, string reference)
    {
        try
        {
            var directory = Path.GetDirectoryName(cuePath) ?? string.Empty;
            return Path.GetFullPath(Path.IsPathRooted(reference)
                ? reference
                : Path.Combine(directory, reference));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string? GetPreferredAudioExtension(IReadOnlyList<string> audioFiles)
    {
        return audioFiles
            .Select(Path.GetExtension)
            .Where(extension => !string.IsNullOrWhiteSpace(extension))
            .GroupBy(extension => extension, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Key)
            .FirstOrDefault();
    }

    private sealed record CueSelection(string? Path, int MatchedFiles);

    private sealed record CueCandidate(string Path, int MatchedFiles, int PreferredExtensionMatches)
    {
        public bool IsBetterThan(CueCandidate other)
        {
            if (MatchedFiles != other.MatchedFiles)
            {
                return MatchedFiles > other.MatchedFiles;
            }

            if (PreferredExtensionMatches != other.PreferredExtensionMatches)
            {
                return PreferredExtensionMatches > other.PreferredExtensionMatches;
            }

            return string.Compare(Path, other.Path, StringComparison.OrdinalIgnoreCase) < 0;
        }
    }

    private static bool IsAudioFile(string path)
        => AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static bool IsCueFile(string path)
        => string.Equals(Path.GetExtension(path), ".cue", StringComparison.OrdinalIgnoreCase);

    private static AlbumMetadata ValidateTrackIntegrity(AlbumMetadata album)
        => album;

    private static AlbumMetadata MergeCueMetadata(AlbumMetadata album, CueSheet cue)
    {
        var albumTitle = string.IsNullOrWhiteSpace(cue.AlbumTitle)
            ? album.Album
            : cue.AlbumTitle.Trim();
        var artist = string.IsNullOrWhiteSpace(cue.Artist)
            ? album.Artist
            : cue.Artist.Trim();

        var tracks = album.Tracks;
        if (cue.Tracks.Count > 0 && cue.Tracks.Count == album.Tracks.Count)
        {
            var cueByNumber = cue.Tracks
                .GroupBy(track => track.Number)
                .ToDictionary(group => group.Key, group => group.First());

            var updatedTracks = new List<TrackMetadata>(album.Tracks.Count);
            for (var index = 0; index < album.Tracks.Count; index++)
            {
                var track = album.Tracks[index];
                var cueTrack = cueByNumber.TryGetValue(track.Number, out var byNumber)
                    ? byNumber
                    : cue.Tracks[index];
                var title = string.IsNullOrWhiteSpace(cueTrack.Title)
                    ? track.Title
                    : cueTrack.Title.Trim();
                updatedTracks.Add(string.Equals(title, track.Title, StringComparison.Ordinal)
                    ? track
                    : track with { Title = title });
            }

            tracks = updatedTracks;
        }

        var cueProvidedAlbum = !string.IsNullOrWhiteSpace(cue.AlbumTitle);
        var cueProvidedAllTitles = cue.Tracks.Count == album.Tracks.Count &&
                                   cue.Tracks.All(track => !string.IsNullOrWhiteSpace(track.Title));
        var metadataFallbackUsed = album.MetadataFallbackUsed &&
                                   !(cueProvidedAlbum && cueProvidedAllTitles);

        return album with
        {
            Album = albumTitle,
            Artist = artist,
            Tracks = tracks,
            MetadataFallbackUsed = metadataFallbackUsed
        };
    }

    private async Task<ScanResult> ScanLooseFilesAsync(List<string> files, CancellationToken cancellationToken)
    {
        var metadata = ValidateTrackIntegrity(
            await _metadataReader.ReadAlbumMetadataAsync(files, cancellationToken));
        var groups = files
            .Select(f =>
            {
                try
                {
                    using var file = TagLib.File.Create(f);
                    var album = MetadataFallback.ResolveAlbum(file.Tag.Album, f);
                    var artist = (file.Tag.FirstAlbumArtist ?? file.Tag.FirstPerformer ?? string.Empty).Trim();
                    return (file: f, album, artist);
                }
                catch
                {
                    return (file: f, album: MetadataFallback.GetFolderName(f), artist: string.Empty);
                }
            })
            .GroupBy(g => (album: g.album.ToUpperInvariant(), artist: g.artist.ToUpperInvariant()))
            .ToList();

        if (groups.Count == 1 && files.Count >= 2)
        {
            var first = groups[0].First();
            var albumMeta = new AlbumMetadata
            {
                Album = string.IsNullOrWhiteSpace(first.album) ? metadata.Album : first.album,
                Artist = string.IsNullOrWhiteSpace(first.artist) ? metadata.Artist : first.artist,
                Tracks = metadata.Tracks,
                MetadataFallbackUsed = metadata.MetadataFallbackUsed,
                DbPoweramp = metadata.DbPoweramp,
                CoverArtBytes = metadata.CoverArtBytes,
                CoverArtMimeType = metadata.CoverArtMimeType,
                CoverArtSourcePath = metadata.CoverArtSourcePath
            };
            return new ScanResult { Kind = ScanInputKind.LooseFiles, LooseFilePaths = files, Album = albumMeta };
        }

        if (groups.Count == 1 && files.Count == 1)
        {
            var first = groups[0].First();
            var albumMeta = new AlbumMetadata
            {
                Album = string.IsNullOrWhiteSpace(first.album) ? metadata.Album : first.album,
                Artist = string.IsNullOrWhiteSpace(first.artist) ? metadata.Artist : first.artist,
                Tracks = metadata.Tracks,
                MetadataFallbackUsed = metadata.MetadataFallbackUsed,
                DbPoweramp = metadata.DbPoweramp,
                CoverArtBytes = metadata.CoverArtBytes,
                CoverArtMimeType = metadata.CoverArtMimeType,
                CoverArtSourcePath = metadata.CoverArtSourcePath
            };
            return new ScanResult { Kind = ScanInputKind.LooseFiles, LooseFilePaths = files, Album = albumMeta, Warnings = new[] { "Scanner_SingleTrackLooseFile" } };
        }

        return new ScanResult { Kind = ScanInputKind.LooseFiles, LooseFilePaths = files, Album = null, Warnings = new[] { "Scanner_MultipleAlbumsInLooseFiles" } };
    }
}
