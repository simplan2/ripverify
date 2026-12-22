using System.Text.RegularExpressions;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;

namespace RipVerify.Infrastructure.Audio;

public sealed class TagLibMetadataReader : ICueMetadataReader
{
    private static readonly Regex LeadingTrackNumberPattern = new(
        @"^\s*(\d{1,2})(?=[\s.\-_)\]]|$)",
        RegexOptions.CultureInvariant);

    private static readonly string[] TrackIncompleteWarnings = { "TrackIncomplete" };
    private static readonly string[] CoverFileNames =
    {
        "cover.jpg", "cover.jpeg", "cover.png",
        "folder.jpg", "folder.jpeg", "folder.png",
        "front.jpg", "front.jpeg", "front.png",
        "album.jpg", "album.jpeg", "album.png"
    };

    public Task<AlbumMetadata> ReadAlbumMetadataAsync(IReadOnlyList<string> filePaths, CancellationToken cancellationToken)
    {
        var tracks = new List<TrackMetadata>();
        var dbPowerampTracks = new List<DbPowerampTrackEvidence>();
        string? taggedAlbum = null;
        string artist = string.Empty;
        int expectedTrackCount = 0;
        var hasTrackCountConflict = false;
        string? accurateRipDiscId = null;
        string? accurateRipResult = null;
        var hasAccurate = false;
        var hasInaccurate = false;
        var metadataFallbackUsed = false;
        byte[]? coverArtBytes = null;
        string? coverArtMimeType = null;
        string? coverArtSourcePath = null;

        for (var i = 0; i < filePaths.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var filePath = filePaths[i];
            try
            {
                using var file = TagLib.File.Create(filePath);
                if (coverArtBytes is null)
                {
                    var picture = file.Tag.Pictures?.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover)
                                  ?? file.Tag.Pictures?.FirstOrDefault();
                    if (picture?.Data?.Data is { Length: > 0 } pictureData)
                    {
                        coverArtBytes = pictureData;
                        coverArtMimeType = string.IsNullOrWhiteSpace(picture.MimeType) ? "image/jpeg" : picture.MimeType;
                        coverArtSourcePath = filePath;
                    }
                }
                var hasTrackNumberTag = file.Tag.Track > 0;
                var inferredTrackNumber = hasTrackNumberTag ? 0 : TryGetTrackNumberFromFileName(filePath);
                var hasKnownTrackNumber = hasTrackNumberTag || inferredTrackNumber > 0;
                var trackNumber = hasTrackNumberTag
                    ? (int)file.Tag.Track
                    : inferredTrackNumber > 0 ? inferredTrackNumber : i + 1;
                var taggedTrackCount = file.Tag.TrackCount;
                if (taggedTrackCount > 0)
                {
                    if (expectedTrackCount == 0)
                        expectedTrackCount = (int)taggedTrackCount;
                    else if (expectedTrackCount != (int)taggedTrackCount)
                        hasTrackCountConflict = true;
                }

                var discId = ReadTagValue(file, "ACCURATERIPDISCID");
                var ripResult = ReadTagValue(file, "ACCURATERIPRESULT");
                if (!string.IsNullOrWhiteSpace(discId) || !string.IsNullOrWhiteSpace(ripResult))
                {
                    accurateRipDiscId ??= discId;
                    accurateRipResult ??= ripResult;
                    var isAccurate = IsAccurateResult(ripResult);
                    if (isAccurate)
                    {
                        hasAccurate = true;
                    }
                    else if (IsInaccurateResult(ripResult))
                    {
                        hasInaccurate = true;
                    }

                    dbPowerampTracks.Add(new DbPowerampTrackEvidence
                    {
                        TrackNumber = trackNumber,
                        AccurateRipResult = ripResult ?? string.Empty,
                        IsAccurate = isAccurate
                    });
                }

                var candidateAlbum = file.Tag.Album;
                if (!string.IsNullOrWhiteSpace(candidateAlbum) &&
                    (string.IsNullOrWhiteSpace(taggedAlbum) || MetadataFallback.IsGenericAlbum(taggedAlbum)))
                {
                    taggedAlbum = candidateAlbum;
                }
                if (MetadataFallback.IsGenericAlbum(candidateAlbum))
                {
                    metadataFallbackUsed = true;
                }
                if (string.IsNullOrWhiteSpace(artist))
                {
                    artist = (file.Tag.FirstAlbumArtist ?? file.Tag.FirstPerformer ?? string.Empty).Trim();
                }

                string? isrc = null;
                if (file.TagTypes.HasFlag(TagLib.TagTypes.Xiph) && file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiphTag)
                {
                    var isrcValues = xiphTag.GetField("ISRC");
                    if (isrcValues != null && isrcValues.Length > 0)
                    {
                        isrc = isrcValues[0];
                    }
                }

                var taggedTitle = file.Tag.Title;
                if (string.IsNullOrWhiteSpace(taggedTitle) || MetadataFallback.IsGenericTrackTitle(taggedTitle))
                {
                    metadataFallbackUsed = true;
                }

                tracks.Add(new TrackMetadata
                {
                    Number = trackNumber,
                    HasTrackNumberTag = hasKnownTrackNumber,
                    Title = MetadataFallback.ResolveTrackTitle(taggedTitle, filePath),
                    Album = MetadataFallback.ResolveAlbum(candidateAlbum, filePath),
                    Artist = (file.Tag.FirstAlbumArtist ?? file.Tag.FirstPerformer ?? string.Empty).Trim(),
                    Disc = file.Tag.Disc,
                    Isrc = isrc,
                    Duration = file.Properties.Duration,
                    SampleRateHz = file.Properties.AudioSampleRate,
                    BitsPerSample = file.Properties.BitsPerSample,
                    Channels = file.Properties.AudioChannels,
                    FilePath = filePath
                });
            }
            catch
            {
                metadataFallbackUsed = true;
                var inferredTrackNumber = TryGetTrackNumberFromFileName(filePath);
                tracks.Add(new TrackMetadata
                {
                    Number = inferredTrackNumber > 0 ? inferredTrackNumber : i + 1,
                    HasTrackNumberTag = inferredTrackNumber > 0,
                    Album = MetadataFallback.ResolveAlbum(null, filePath),
                    Title = MetadataFallback.ResolveTrackTitle(null, filePath),
                    Isrc = null,
                    Duration = TimeSpan.Zero,
                    FilePath = filePath,
                    IsIncomplete = true,
                    Warnings = TrackIncompleteWarnings
                });
            }
        }

        if (coverArtBytes is null)
        {
            (coverArtBytes, coverArtMimeType, coverArtSourcePath) = ReadFolderCover(filePaths, cancellationToken);
        }

        var album = filePaths.Count > 0
            ? MetadataFallback.ResolveAlbum(taggedAlbum, filePaths[0])
            : string.Empty;
        if (string.IsNullOrWhiteSpace(taggedAlbum))
        {
            metadataFallbackUsed = true;
        }

        var dbPoweramp = dbPowerampTracks.Count == 0 &&
                         string.IsNullOrWhiteSpace(accurateRipDiscId) &&
                         string.IsNullOrWhiteSpace(accurateRipResult)
            ? DbPowerampEvidence.Empty
            : new DbPowerampEvidence
            {
                AccurateRipDiscId = accurateRipDiscId,
                AccurateRipResult = accurateRipResult,
                IsAccurate = hasAccurate && !hasInaccurate,
                Tracks = dbPowerampTracks
            };

        return Task.FromResult(new AlbumMetadata
        {
            Album = album,
            Artist = artist,
            Tracks = tracks,
            ExpectedTrackCount = hasTrackCountConflict ? 0 : expectedTrackCount,
            HasTrackCountConflict = hasTrackCountConflict,
            MetadataFallbackUsed = metadataFallbackUsed,
            DbPoweramp = dbPoweramp,
            CoverArtBytes = coverArtBytes,
            CoverArtMimeType = coverArtMimeType ?? "image/jpeg",
            CoverArtSourcePath = coverArtSourcePath
        });
    }

    private static int TryGetTrackNumberFromFileName(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(name)) return 0;

        var match = LeadingTrackNumberPattern.Match(name);
        if (!match.Success) return 0;
        if (!int.TryParse(match.Groups[1].Value, out var number)) return 0;
        return number is >= 1 and <= 99 ? number : 0;
    }

    private static (byte[]? Bytes, string? MimeType, string? SourcePath) ReadFolderCover(
        IReadOnlyList<string> filePaths,
        CancellationToken cancellationToken)
    {
        if (filePaths.Count == 0) return (null, null, null);

        var folder = Path.GetDirectoryName(filePaths[0]);
        if (string.IsNullOrWhiteSpace(folder)) return (null, null, null);

        foreach (var name in CoverFileNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) continue;

            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) continue;

            var mime = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".bmp" => "image/bmp",
                _ => "image/jpeg"
            };
            return (bytes, mime, path);
        }

        return (null, null, null);
    }

    private static string? ReadTagValue(TagLib.File file, string key)
    {
        if (file.TagTypes.HasFlag(TagLib.TagTypes.Xiph) &&
            file.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiphTag)
        {
            var values = xiphTag.GetField(key);
            if (values is { Length: > 0 } && !string.IsNullOrWhiteSpace(values[0]))
            {
                return values[0].Trim();
            }
        }

        if (file.TagTypes.HasFlag(TagLib.TagTypes.Id3v2) &&
            file.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3Tag)
        {
            var frame = TagLib.Id3v2.UserTextInformationFrame.Get(id3Tag, key, false);
            if (frame is not null && frame.Text.Length > 0 && !string.IsNullOrWhiteSpace(frame.Text[0]))
            {
                return frame.Text[0].Trim();
            }
        }

        if (file.TagTypes.HasFlag(TagLib.TagTypes.Ape) &&
            file.GetTag(TagLib.TagTypes.Ape, false) is TagLib.Ape.Tag apeTag)
        {
            var item = apeTag.GetItem(key);
            if (item is not null)
            {
                var value = item.ToString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim();
                }
            }
        }

        return null;
    }

    private static bool IsAccurateResult(string? result)
    {
        return !string.IsNullOrWhiteSpace(result) &&
               result.TrimStart().StartsWith("Accurate", StringComparison.OrdinalIgnoreCase) &&
               !result.Contains("Inaccurate", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInaccurateResult(string? result)
    {
        return !string.IsNullOrWhiteSpace(result) &&
               result.Contains("Inaccurate", StringComparison.OrdinalIgnoreCase);
    }
}

