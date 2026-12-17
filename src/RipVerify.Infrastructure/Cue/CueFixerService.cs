using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;

namespace RipVerify.Infrastructure.Cue;

public sealed class CueFixerService : ICueFixerService
{
    private readonly IFolderScanner _folderScanner;
    private readonly ICueSanitizer _cueSanitizer;
    private readonly ICueGenerator _cueGenerator;
    private readonly ICueMetadataReader _metadataReader;
    private readonly ILogger<CueFixerService> _logger;
    private static readonly string[] SingleImageNoToc = new[] { "CueFixer_SingleImageNoToc" };
    private static readonly string[] NoCueAndNoAlbum = new[] { "CueFixer_NoCueAndNoAlbum" };
    private static readonly string[] GenerationFailed =
        new[] { "CueFixer_GenerationFailed" };
    private static readonly string[] NoCueAndNoAlbumError =
        new[] { "CueFixer_NoCueAndNoAlbumError" };
    private const string UnusualCueStructureWarning = "CueFixer_UnusualStructure";

    public CueFixerService(
        IFolderScanner folderScanner,
        ICueSanitizer cueSanitizer,
        ICueGenerator cueGenerator,
        ICueMetadataReader metadataReader,
        ILogger<CueFixerService> logger)
    {
        _folderScanner = folderScanner;
        _cueSanitizer = cueSanitizer;
        _cueGenerator = cueGenerator;
        _metadataReader = metadataReader;
        _logger = logger;
    }

    public async Task<CueFixResult> FixAsync(ScanResult scan, CancellationToken cancellationToken)
    {
        if (scan.Errors.Count > 0)
        {
            return new CueFixResult { Errors = scan.Errors };
        }

        if (scan.Kind == ScanInputKind.Unknown)
        {
            return new CueFixResult { Errors = scan.Errors, Warnings = scan.Warnings };
        }

        if (!string.IsNullOrEmpty(scan.CuePath) && File.Exists(scan.CuePath))
        {
            var sanitized = await _cueSanitizer.SanitizeAsync(scan.CuePath, cancellationToken);
            var warnings = scan.Warnings.ToList();
            var errors = new List<string>();
            ValidateCuePreflight(sanitized, scan, warnings, errors);
            if (HasUnusualStructure(sanitized, scan) && !warnings.Contains(UnusualCueStructureWarning))
            {
                warnings.Add(UnusualCueStructureWarning);
            }

            var readiness = CueReadinessValidator.Validate(sanitized, scan);
            warnings.AddRange(readiness.Warnings);

            if (errors.Count > 0)
            {
                return new CueFixResult
                {
                    Cue = sanitized,
                    WasRepaired = sanitized.RepairNotes.Count > 0,
                    WasGenerated = false,
                    Origin = sanitized.Origin,
                    RepairNotes = sanitized.RepairNotes,
                    Warnings = warnings,
                    Errors = errors,
                    IsVerificationReady = false,
                    ReadinessMessages = readiness.Issues
                };
            }

            if (!readiness.IsReady)
            {
                return new CueFixResult
                {
                    Cue = sanitized,
                    WasRepaired = sanitized.RepairNotes.Count > 0,
                    WasGenerated = false,
                    Origin = sanitized.Origin,
                    RepairNotes = sanitized.RepairNotes,
                    Warnings = warnings,
                    IsVerificationReady = false,
                    ReadinessMessages = readiness.Issues
                };
            }

            return new CueFixResult
            {
                Cue = sanitized,
                WasRepaired = sanitized.RepairNotes.Count > 0,
                WasGenerated = false,
                Origin = sanitized.Origin,
                RepairNotes = sanitized.RepairNotes,
                Warnings = warnings
            };
        }

        if (scan.Album is not null && scan.Album.Tracks.Count > 0)
        {
            var generated = await _cueGenerator.GenerateAsync(scan.Album, cancellationToken);
            if (generated is null)
            {
                return new CueFixResult
                {
                    Warnings = SingleImageNoToc.Concat(scan.Warnings).ToList(),
                    Errors = GenerationFailed
                };
            }

            var albumFolder = scan.AlbumFolder ?? string.Empty;
            if (string.IsNullOrEmpty(albumFolder) && scan.LooseFilePaths.Count > 0)
            {
                albumFolder = Path.GetDirectoryName(scan.LooseFilePaths[0]) ?? string.Empty;
            }

            var cueFilePath = CueFileNaming.BuildGeneratedPath(
                albumFolder,
                scan.Album.Album,
                Path.GetFileName(albumFolder));
            generated = generated with { FilePath = cueFilePath };
            var warnings = scan.Warnings.ToList();
            var errors = new List<string>();
            ValidateCuePreflight(generated, scan, warnings, errors);
            var readiness = CueReadinessValidator.Validate(generated, scan);
            warnings.AddRange(readiness.Warnings);

            if (errors.Count > 0 || !readiness.IsReady)
            {
                return new CueFixResult
                {
                    Cue = generated,
                    WasRepaired = false,
                    WasGenerated = true,
                    Origin = generated.Origin,
                    RepairNotes = generated.RepairNotes,
                    Warnings = warnings,
                    Errors = errors,
                    IsVerificationReady = false,
                    ReadinessMessages = readiness.Issues
                };
            }

            var content = CueProvenance.BuildHeader(generated.Origin) + BuildCueContent(scan.Album, generated);
            var utf8 = new UTF8Encoding(false);
            await File.WriteAllTextAsync(cueFilePath, content, utf8, cancellationToken);

            return new CueFixResult
            {
                Cue = generated,
                WasRepaired = false,
                WasGenerated = true,
                Origin = generated.Origin,
                RepairNotes = generated.RepairNotes,
                Warnings = warnings,
                Errors = errors
            };
        }

        return new CueFixResult
        {
            Warnings = NoCueAndNoAlbum.Concat(scan.Warnings).ToList(),
            Errors = NoCueAndNoAlbumError
        };
    }

    private static void ValidateCuePreflight(CueSheet cue, ScanResult scan, List<string> warnings, List<string> errors)
    {
        var cueDir = Path.GetDirectoryName(cue.FilePath) ?? scan.AlbumFolder ?? string.Empty;
        if (cue.Tracks.Count == 0)
        {
            errors.Add("CueTools_NoTracks");
            return;
        }

        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in cue.Tracks)
        {
            if (string.IsNullOrWhiteSpace(track.FileName))
            {
                continue;
            }

            var fullPath = Path.IsPathRooted(track.FileName)
                ? track.FileName
                : Path.Combine(cueDir, track.FileName);
            if (!File.Exists(fullPath))
            {
                var name = Path.GetFileName(track.FileName);
                if (!string.IsNullOrWhiteSpace(name) && missing.Add(name))
                {
                    errors.Add("CueFixer_PreflightMissingFile:" + name);
                }
            }
        }

        ValidateCapacity(cue, scan, warnings, errors);

        if (errors.Count > 0)
        {
            return;
        }

        var numbers = cue.Tracks.Select(t => t.Number).ToList();
        var ordered = numbers.OrderBy(n => n).ToList();
        var sequential = ordered.Count > 0 && ordered[0] == 1;
        for (var i = 1; sequential && i < ordered.Count; i++)
        {
            if (ordered[i] != ordered[i - 1] + 1)
            {
                sequential = false;
            }
        }

        if (!sequential || numbers.Distinct().Count() != numbers.Count)
        {
            warnings.Add("CueFixer_PreflightTrackOrder");
        }

        var distinctCueFiles = cue.Tracks
            .Select(t => t.FileName)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        var availableAudioCount = scan.AudioFilePaths.Count > 0 ? scan.AudioFilePaths.Count : scan.LooseFilePaths.Count;
        if (scan.Kind != ScanInputKind.SingleImageWithCue &&
            distinctCueFiles > 1 &&
            availableAudioCount > 0 &&
            distinctCueFiles != availableAudioCount)
        {
            warnings.Add($"CueFixer_PreflightTrackCountMismatch:{cue.Tracks.Count}|{availableAudioCount}");
        }

        if (scan.Album is not null && scan.Album.Tracks.Count > 0)
        {
            if (scan.Album.Tracks.Count != cue.Tracks.Count)
            {
                warnings.Add("CueFixer_PreflightDurationCoverage");
            }
            else if (scan.Album.Tracks.Any(t => t.Duration <= TimeSpan.Zero || t.IsIncomplete))
            {
                warnings.Add("CueFixer_PreflightDurationCoverage");
            }
            else
            {
                var cueFiles = cue.Tracks.Select(t => t.FileName).ToList();
                var cueStarts = cue.Tracks.Select(t => t.Start).ToList();
                var outOfOrder = false;
                for (var i = 1; i < cue.Tracks.Count; i++)
                {
                    var sameFile = string.Equals(cueFiles[i], cueFiles[i - 1], StringComparison.OrdinalIgnoreCase);
                    if (sameFile && cueStarts[i] < cueStarts[i - 1])
                    {
                        outOfOrder = true;
                        break;
                    }
                }

                if (outOfOrder)
                {
                    warnings.Add("CueFixer_PreflightDurationCoverage");
                }
            }
        }
    }

    private static void ValidateCapacity(CueSheet cue, ScanResult scan, List<string> warnings, List<string> errors)
    {
        var trackCount = cue.Tracks.Count;
        double? totalMinutes = null;
        if (scan.Album?.Tracks is { Count: > 0 } tracks &&
            tracks.Count == cue.Tracks.Count &&
            tracks.All(t => t.Duration > TimeSpan.Zero && !t.IsIncomplete))
        {
            totalMinutes = tracks.Sum(t => t.Duration.TotalMinutes);
        }

        var exceedsWarn = trackCount > 99 || (totalMinutes.HasValue && totalMinutes.Value > 80.0);
        var exceedsBlock = trackCount > 99 || (totalMinutes.HasValue && totalMinutes.Value > 90.0);
        if (!exceedsWarn)
        {
            return;
        }

        var minutesText = totalMinutes.HasValue
            ? totalMinutes.Value.ToString("0.#", CultureInfo.InvariantCulture)
            : "?";
        var capacityKey = $"CueFixer_PreflightExceedsCdCapacity:{minutesText}|{trackCount}";
        if (!warnings.Contains(capacityKey))
        {
            warnings.Add(capacityKey);
        }

        if (exceedsBlock)
        {
            errors.Add($"CueFixer_PreflightTooLargeForVerification:{minutesText}|{trackCount}");
        }
    }

    private static bool HasUnusualStructure(CueSheet cue, ScanResult scan)
    {
        if (cue.Tracks.Count == 0)
        {
            return true;
        }

        var cueDirectory = Path.GetDirectoryName(cue.FilePath) ?? string.Empty;
        var trackNumbers = new HashSet<int>();
        foreach (var track in cue.Tracks)
        {
            if (!trackNumbers.Add(track.Number) ||
                string.IsNullOrWhiteSpace(track.FileName) ||
                track.Start < TimeSpan.Zero)
            {
                return true;
            }

            var candidate = Path.IsPathRooted(track.FileName)
                ? track.FileName
                : Path.Combine(cueDirectory, track.FileName);
            if (!File.Exists(candidate))
            {
                return true;
            }
        }

        if (scan.Kind != ScanInputKind.SingleImageWithCue &&
            scan.AudioFilePaths.Count > 0 &&
            scan.AudioFilePaths.Count != cue.Tracks.Count)
        {
            return true;
        }

        return false;
    }

    private static string BuildCueContent(AlbumMetadata album, CueSheet cue)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(album.Artist))
        {
            sb.AppendLine("PERFORMER \"" + album.Artist.Replace("\"", "\\\"") + "\"");
        }
        if (!string.IsNullOrEmpty(album.Album))
        {
            sb.AppendLine("TITLE \"" + album.Album.Replace("\"", "\\\"") + "\"");
        }

        string currentFile = string.Empty;
        foreach (var track in cue.Tracks)
        {
            if (track.FileName != currentFile)
            {
                currentFile = track.FileName;
                sb.AppendLine("FILE \"" + currentFile.Replace("\"", "\\\"") + "\" WAVE");
            }
            sb.AppendLine("  TRACK " + track.Number.ToString("00", CultureInfo.InvariantCulture) + " AUDIO");
            if (!string.IsNullOrEmpty(album.Artist))
            {
                sb.AppendLine("    PERFORMER \"" + album.Artist.Replace("\"", "\\\"") + "\"");
            }
            var trackMeta = album.Tracks.FirstOrDefault(t => t.Number == track.Number);
            if (trackMeta is not null && !string.IsNullOrEmpty(trackMeta.Title))
            {
                sb.AppendLine("    TITLE \"" + trackMeta.Title.Replace("\"", "\\\"") + "\"");
            }
            if (track.Pregap.HasValue && track.Pregap.Value > TimeSpan.Zero)
            {
                sb.AppendLine("    PREGAP " + FormatTime(track.Pregap.Value));
            }
            sb.AppendLine("    INDEX 01 " + FormatTime(track.Start));
        }

        return sb.ToString();
    }

    private static string FormatTime(TimeSpan time)
    {
        var totalSeconds = (int)time.TotalSeconds;
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        var frames = (int)((time.TotalSeconds - totalSeconds) * 75);
        return minutes.ToString("00", CultureInfo.InvariantCulture) + ":" + seconds.ToString("00", CultureInfo.InvariantCulture) + ":" + frames.ToString("00", CultureInfo.InvariantCulture);
    }
}
