// Validated against CUETools 2.2.6
// Parser is versioned and defensive - handles unknown lines without throwing

using System.Globalization;
using System.Text.RegularExpressions;

using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;

namespace RipVerify.Infrastructure.Cue;

public sealed class CueToolsOutputParser
{
    private enum Section
    {
        None,
        CtdbTracks,
        AccurateRipTracks,
        AccurateRipOffsets,
        CrcTable

    }

    private static readonly char[] LineSeparators = new[] { '\r', '\n' };
    private static readonly Regex CtdbTrackRegex = new(
        @"^\s*(\d+)\s*\|\s*\(\s*(\d+)\s*/\s*(\d+)\s*\)\s*(.*)$",
        RegexOptions.Compiled);
    private static readonly Regex AccurateRipTrackRegex = new(
        @"^\s*(\d+)\s+\[([^\]]+)\]\s+\((\d+)\+(\d+)/(\d+)\)\s*(.*)$",
        RegexOptions.Compiled);
    private static readonly Regex CtdbDiscRegex = new(
        @"^\s*\[\s*([0-9a-f]+)\s*\]\s*\(\s*(\d+)\s*/\s*(\d+)\s*\)\s*(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DiffersRegex = new(
        @"differs\s+in\s+(\d+)\s+samples?\s*@?(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AlternativeRegex = new(
        @"or\s*\(\s*(\d+)\s*/\s*(\d+)\s*\)\s*(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex OffsetHeaderRegex = new(
        @"^\s*Offsetted\s+by\s+([+-]?\d+)\s*:?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex OffsetTrackRegex = new(
        @"^\s*(\d+)\s+\[([^\]]+)\]\s+\((\d+)(?:\+(\d+))?/(\d+)\)\s*(.*)$",
        RegexOptions.Compiled);
    private static readonly Regex CrcHeaderRegex = new(
        @"^\s*Track\s+Peak\s+\[\s*CRC32\s*\]\s+\[\s*W/O\s+NULL\s*\](?:\s*\[\s*LOG\s*\]\s*)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CrcTrackRegex = new(
        @"^\s*(\d{1,2}|--)\s+(\d+(?:\.\d+)?)\s+\[([0-9a-fA-F]{8})\]\s+\[([0-9a-fA-F]{8})\](?:\s+\[([0-9a-fA-F]{8})\])?",
        RegexOptions.Compiled);
    private static readonly Regex AccurateRipIdRegex = new(
        @"\[\s*AccurateRip\s+ID:\s*([^\]]+)\s*\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CtdbTocIdRegex = new(
        @"\[\s*CTDB\s+TOCID:\s*([^\]]+)\s*\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DriveOffsetRegex = new(
        @"(?:Drive\s+offset|Offset)[:\s]+([+-]?\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ConfidenceRegex = new(
        @"confidence[:\s]+(\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AppliedPregapRegex = new(
        @"^\s*Pregap\s+length\s+([0-9:]+)\.",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AppliedDataTrackRegex = new(
        @"^\s*(?:CD-Extra|Playstation\s+type)\s+data\s+track\s+length\s+(.+?)\.",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AppliedOffsetRegex = new(
        @"^\s*Offset\s+applied:\s*([+-]?\d+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);


    public static VerificationResult Parse(CueToolsRunResult runResult, CueSheet cueSheet, AppSettings settings)
    {
        var parserWarnings = new List<string>();
        var diagnostics = new List<string>();
        var process = runResult.Process;

        var fullOutput = process.StandardOutput;
        if (!string.IsNullOrEmpty(process.StandardError))
        {
            fullOutput = string.IsNullOrEmpty(fullOutput) ? process.StandardError : fullOutput + "\n" + process.StandardError;
        }

        var lines = fullOutput.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries);

        if (process.WasCancelled)
        {
            return CreateUnprocessable(cueSheet, diagnostics, parserWarnings, fullOutput, "Parser_Cancelled");
        }

        if (process.TimedOut)
        {
            return CreateUnprocessable(cueSheet, diagnostics, parserWarnings, fullOutput, "Parser_TimedOut");
        }

        if (process.ExitCode != 0)
        {
            var detail = FirstMeaningfulLine(lines);
            var diagnostic = detail is null
                ? $"Parser_ExitCodeNonZero:{process.ExitCode}"
                : $"Parser_ExitCodeNonZero:{process.ExitCode}:{detail}";
            return CreateUnprocessable(cueSheet, diagnostics, parserWarnings, fullOutput, diagnostic);
        }

        var section = Section.None;
        var accurateRipFound = false;
        var accurateRipMissing = false;
        var accurateRipId = string.Empty;
        var ctdbTocId = string.Empty;
        var ctdbFound = false;
        var ctdbMissing = false;
        var accurateRipMatches = 0;
        var accurateRipMismatches = 0;
        var accurateRipTrackCount = 0;
        var accurateRipConfidence = 0;
        var ctdbMatches = 0;
        var ctdbMismatches = 0;
        var ctdbTrackCount = 0;
        var ctdbConfidence = 0;
        var trackResults = new Dictionary<int, TrackVerificationResult>();
        var ctdbDiscComparisons = new List<CtdbDiscComparison>();
        var offsetAttempts = new List<OffsetAttempt>();
        var discCrc32 = string.Empty;
        var discCrc32WithoutNull = string.Empty;
        var discLogCrc32 = string.Empty;
        var appliedPregap = string.Empty;
        var appliedDataTrackLength = string.Empty;
        int? appliedOffsetSamples = null;
        int? driveOffset = null;


        foreach (var rawLine in lines)
        {
            try
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (line.Contains("CTDB TOCID:", StringComparison.OrdinalIgnoreCase))
                {
                    var tocIdMatch = CtdbTocIdRegex.Match(line);
                    if (tocIdMatch.Success)
                        ctdbTocId = tocIdMatch.Groups[1].Value.Trim();

                    if (line.Contains("disk not present", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("not found in database", StringComparison.OrdinalIgnoreCase))
                    {
                        ctdbMissing = true;
                    }
                    else if (line.Contains("database access error", StringComparison.OrdinalIgnoreCase) ||
                             line.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
                             line.Contains("timeout", StringComparison.OrdinalIgnoreCase))
                    {
                        parserWarnings.Add("Parser_CtdbAccessError");
                    }
                    else if (line.Contains("found", StringComparison.OrdinalIgnoreCase))
                    {
                        ctdbFound = true;
                    }

                    section = Section.None;
                    continue;
                }

                if (line.Contains("AccurateRip ID:", StringComparison.OrdinalIgnoreCase))
                {
                    var accurateRipIdMatch = AccurateRipIdRegex.Match(line);
                    if (accurateRipIdMatch.Success)
                        accurateRipId = accurateRipIdMatch.Groups[1].Value.Trim();

                    if (line.Contains("disk not present", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("not found", StringComparison.OrdinalIgnoreCase))
                    {
                        accurateRipMissing = true;
                    }
                    else if (line.Contains("found", StringComparison.OrdinalIgnoreCase))
                    {
                        accurateRipFound = true;
                    }

                    section = Section.None;
                    continue;
                }

                var appliedPregapMatch = AppliedPregapRegex.Match(line);
                if (appliedPregapMatch.Success)
                {
                    appliedPregap = appliedPregapMatch.Groups[1].Value.Trim();
                    continue;
                }

                var appliedDataTrackMatch = AppliedDataTrackRegex.Match(line);
                if (appliedDataTrackMatch.Success)
                {
                    appliedDataTrackLength = appliedDataTrackMatch.Groups[1].Value.Trim();
                    continue;
                }

                var appliedOffsetMatch = AppliedOffsetRegex.Match(line);
                if (appliedOffsetMatch.Success)
                {
                    appliedOffsetSamples = ParseInt(appliedOffsetMatch.Groups[1].Value);
                    continue;
                }

                var offsetHeaderMatch = OffsetHeaderRegex.Match(line);
                if (offsetHeaderMatch.Success)
                {
                    offsetAttempts.Add(new OffsetAttempt { Offset = ParseInt(offsetHeaderMatch.Groups[1].Value) });
                    section = Section.AccurateRipOffsets;
                    continue;
                }

                if (line.StartsWith("Track | CTDB Status", StringComparison.OrdinalIgnoreCase))
                {
                    section = Section.CtdbTracks;
                    continue;
                }

                if (line.StartsWith("Track", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("CRC", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("Status", StringComparison.OrdinalIgnoreCase))
                {
                    section = Section.AccurateRipTracks;
                    continue;
                }

                if (CrcHeaderRegex.IsMatch(line))
                {
                    section = Section.CrcTable;
                    continue;
                }


                var discMatch = CtdbDiscRegex.Match(line);
                if (discMatch.Success)
                {
                    var statusText = discMatch.Groups[4].Value.Trim();
                    var comparison = new CtdbDiscComparison
                    {
                        CtdbId = discMatch.Groups[1].Value,
                        Confidence = ParseInt(discMatch.Groups[2].Value),
                        Total = ParseInt(discMatch.Groups[3].Value),
                        StatusText = statusText,
                        RawLine = line
                    };

                    var difference = DiffersRegex.Match(statusText);
                    if (difference.Success)
                    {
                        comparison = comparison with
                        {
                            SampleCount = ParseInt(difference.Groups[1].Value),
                            SampleRanges = ParseRanges(difference.Groups[2].Value)
                        };
                    }

                    ctdbDiscComparisons.Add(comparison);
                    continue;
                }

                var confidenceMatch = ConfidenceRegex.Match(line);

                if (confidenceMatch.Success && int.TryParse(confidenceMatch.Groups[1].Value, out var explicitConfidence))
                {
                    accurateRipConfidence = Math.Max(accurateRipConfidence, explicitConfidence);
                }

                var offsetMatch = DriveOffsetRegex.Match(line);
                if (offsetMatch.Success && int.TryParse(offsetMatch.Groups[1].Value, out var offset))
                {
                    driveOffset = offset;
                }

                if (section == Section.CtdbTracks)
                {
                    var match = CtdbTrackRegex.Match(line);
                    if (match.Success)
                    {
                        var trackNumber = ParseInt(match.Groups[1].Value);
                        var statusText = match.Groups[4].Value.Trim();
                        var isAccurate = IsAccurate(statusText);
                        var track = GetTrack(trackResults, trackNumber) with
                        {
                            CtdbStatus = isAccurate ? CtdbStatus.AccuratelyRipped : CtdbStatus.Inaccurate,
                            CtdbConfidence = ParseInt(match.Groups[2].Value),
                            CtdbTotal = ParseInt(match.Groups[3].Value),
                            CtdbStatusText = statusText,
                            RawCtdbLine = line
                        };

                        var difference = DiffersRegex.Match(statusText);
                        if (difference.Success)
                        {
                            track = track with
                            {
                                SampleCount = ParseInt(difference.Groups[1].Value),
                                SampleRanges = ParseRanges(difference.Groups[2].Value)
                            };
                        }

                        var alternative = AlternativeRegex.Match(statusText);
                        if (alternative.Success)
                        {
                            var alternativeDifference = DiffersRegex.Match(alternative.Groups[3].Value);
                            track = track with
                            {
                                AlternativeConfidence = ParseInt(alternative.Groups[1].Value),
                                AlternativeSampleCount = alternativeDifference.Success
                                    ? ParseInt(alternativeDifference.Groups[1].Value)
                                    : null,
                                AlternativeSampleRanges = alternativeDifference.Success
                                    ? ParseRanges(alternativeDifference.Groups[2].Value)
                                    : Array.Empty<string>()
                            };
                        }

                        trackResults[trackNumber] = track;
                        ctdbTrackCount++;
                        ctdbConfidence = Math.Max(ctdbConfidence, ParseInt(match.Groups[2].Value));
                        if (isAccurate)
                        {
                            ctdbMatches++;
                        }
                        else
                        {
                            ctdbMismatches++;
                        }
                    }

                    continue;
                }

                if (section == Section.AccurateRipTracks)
                {
                    var match = AccurateRipTrackRegex.Match(line);
                    if (match.Success)
                    {
                        var trackNumber = ParseInt(match.Groups[1].Value);
                        var statusText = match.Groups[6].Value.Trim();
                        var isAccurate = IsAccurate(statusText);
                        var versionOne = ParseInt(match.Groups[3].Value);
                        var versionTwo = ParseInt(match.Groups[4].Value);
                        var track = GetTrack(trackResults, trackNumber) with
                        {
                            AccurateRipStatus = isAccurate
                                ? AccurateRipStatus.AccuratelyRipped
                                : AccurateRipStatus.Inaccurate,
                            AccurateRipV1 = versionOne,
                            AccurateRipV2 = versionTwo,
                            AccurateRipTotal = ParseInt(match.Groups[5].Value),
                            AccurateRipHash = match.Groups[2].Value,
                            AccurateRipStatusText = statusText,
                            RawAccurateRipLine = line
                        };
                        trackResults[trackNumber] = track;

                        accurateRipTrackCount++;
                        if (isAccurate)
                        {
                            accurateRipMatches++;
                            accurateRipConfidence = Math.Max(accurateRipConfidence, versionOne + versionTwo);
                        }
                        else
                        {
                            accurateRipMismatches++;
                        }
                    }

                    continue;
                }

                if (section == Section.AccurateRipOffsets)
                {
                    var match = OffsetTrackRegex.Match(line);
                    if (match.Success && offsetAttempts.Count > 0)
                    {
                        var attempt = offsetAttempts[^1];
                        var tracks = attempt.Tracks.ToList();
                        tracks.Add(new OffsetTrackResult
                        {
                            TrackNumber = ParseInt(match.Groups[1].Value),
                            Hash = match.Groups[2].Value,
                            Confidence = ParseInt(match.Groups[3].Value),
                            Total = ParseInt(match.Groups[5].Value),
                            StatusText = match.Groups[6].Value.Trim()
                        });
                        offsetAttempts[^1] = attempt with { Tracks = tracks };
                    }

                    continue;
                }

                if (section == Section.CrcTable)
                {
                    var match = CrcTrackRegex.Match(line);
                    if (match.Success)
                    {
                        var peak = double.TryParse(
                            match.Groups[2].Value,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out var parsedPeak)
                            ? parsedPeak
                            : (double?)null;
                        var crc32 = match.Groups[3].Value.ToUpperInvariant();
                        var crc32WithoutNull = match.Groups[4].Value.ToUpperInvariant();
                        var logCrc32 = match.Groups[5].Success
                            ? match.Groups[5].Value.ToUpperInvariant()
                            : string.Empty;

                        if (match.Groups[1].Value == "--")
                        {
                            discCrc32 = crc32;
                            discCrc32WithoutNull = crc32WithoutNull;
                            discLogCrc32 = logCrc32;
                        }
                        else
                        {
                            var trackNumber = ParseInt(match.Groups[1].Value);
                            var track = GetTrack(trackResults, trackNumber) with
                            {
                                Peak = peak,
                                Crc32 = crc32,
                                Crc32WithoutNull = crc32WithoutNull,
                                LogCrc32 = logCrc32
                            };
                            trackResults[trackNumber] = track;
                        }
                    }

                    continue;
                }

                var lowerLine = line.ToLowerInvariant();
                if (lowerLine.Contains("error") || lowerLine.Contains("warning") || lowerLine.Contains("fail") ||
                    lowerLine.Contains("unknown") || lowerLine.Contains("unrecognized") || lowerLine.Contains("exception") ||
                    lowerLine.Contains("differs"))
                {
                    AddParserWarning(parserWarnings, line);
                }
            }
            catch
            {
                // Never throw - just continue
                continue;
            }
        }

        var accurateRipStatus = AccurateRipStatus.Unprocessable;
        var ctdbStatus = CtdbStatus.Unprocessable;
        var confidenceScore = 0;

        if (accurateRipFound && accurateRipTrackCount > 0)
        {
            confidenceScore = accurateRipConfidence;
            accurateRipStatus = accurateRipMismatches == 0
                ? AccurateRipStatus.AccuratelyRipped
                : AccurateRipStatus.Inaccurate;
        }
        else if (accurateRipMissing)
        {
            accurateRipStatus = AccurateRipStatus.NotFound;
        }

        if (ctdbFound && ctdbTrackCount > 0)
        {
            ctdbStatus = ctdbMismatches == 0
                ? CtdbStatus.AccuratelyRipped
                : CtdbStatus.Inaccurate;
        }
        else if (ctdbMissing)
        {
            ctdbStatus = CtdbStatus.NotFound;
        }

        if (accurateRipStatus == AccurateRipStatus.NotFound && ctdbStatus == CtdbStatus.AccuratelyRipped)
        {
            confidenceScore = ctdbConfidence;
        }

        if (accurateRipStatus == AccurateRipStatus.Unprocessable &&
            ctdbStatus == CtdbStatus.Unprocessable)
        {
            diagnostics.Add("Parser_StatusNotDetected");
        }
        else
        {
            diagnostics.Add(
                $"Parser_Status:{accurateRipStatus};ARFound={accurateRipFound};ARMissing={accurateRipMissing};" +
                $"ARTracks={accurateRipTrackCount};ARMatches={accurateRipMatches};ARMismatches={accurateRipMismatches};" +
                $"ARConfidence={accurateRipConfidence};CTDBStatus={ctdbStatus};CTDBFound={ctdbFound};" +
                $"CTDBTracks={ctdbTrackCount};CTDBMatches={ctdbMatches};CTDBMismatches={ctdbMismatches};" +
                $"CTDBConfidence={ctdbConfidence}");
        }

        var finalDriveOffset = appliedOffsetSamples ?? driveOffset;

        return new VerificationResult
        {
            AlbumPath = cueSheet.FilePath ?? string.Empty,
            CuePath = cueSheet.FilePath,
            CueOrigin = cueSheet.Origin,
            AccurateRipStatus = accurateRipStatus,
            AccurateRipId = accurateRipId,
            AccurateRipMatches = accurateRipMatches,
            AccurateRipMismatches = accurateRipMismatches,
            ConfidenceScore = confidenceScore,
            CtdbStatus = ctdbStatus,
            CtdbTocId = ctdbTocId,
            CtdbConfidenceScore = ctdbConfidence,
            CtdbMatches = ctdbMatches,
            CtdbMismatches = ctdbMismatches,
            DriveOffset = finalDriveOffset,
            CtdbParityAvailable = ctdbMatches > 0,
            TrackResults = trackResults.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList(),
            CtdbDiscComparisons = ctdbDiscComparisons,
            OffsetAttempts = offsetAttempts,
            DiscCrc32 = discCrc32,
            DiscCrc32WithoutNull = discCrc32WithoutNull,
            DiscLogCrc32 = discLogCrc32,
            AppliedPregap = appliedPregap,
            AppliedDataTrackLength = appliedDataTrackLength,
            AppliedOffsetSamples = appliedOffsetSamples,
            Diagnostics = diagnostics.Take(20).ToList(),
            VerifiedAt = DateTimeOffset.UtcNow,
            ParserWarnings = parserWarnings.Take(20).ToList(),
            RawLog = fullOutput

        };
    }

    private static bool IsAccurate(string status)
    {
        return status.Contains("accurately ripped", StringComparison.OrdinalIgnoreCase) ||
               (status.Contains("accurate", StringComparison.OrdinalIgnoreCase) &&
                !status.Contains("no match", StringComparison.OrdinalIgnoreCase) &&
                !status.Contains("differs", StringComparison.OrdinalIgnoreCase));
    }

    private static int ParseInt(string value)
    {
        return int.TryParse(value, out var parsed) ? parsed : 0;
    }

    private static TrackVerificationResult GetTrack(
        Dictionary<int, TrackVerificationResult> trackResults,
        int trackNumber)
    {
        return trackResults.TryGetValue(trackNumber, out var track)
            ? track
            : new TrackVerificationResult { TrackNumber = trackNumber };
    }

    private static List<string> ParseRanges(string value)
    {
        var ranges = value.Trim().TrimStart('@').Split(',', StringSplitOptions.RemoveEmptyEntries);
        return ranges.Select(range => range.Trim()).Where(range => range.Length > 0).ToList();
    }

    private static void AddParserWarning(List<string> parserWarnings, string line)

    {
        if (parserWarnings.Count < 20)
        {
            parserWarnings.Add(line);
        }
    }

    private static string? FirstMeaningfulLine(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("[CUETools log", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return trimmed.Length > 160 ? trimmed[..160] : trimmed;
        }

        return null;
    }

    private static VerificationResult CreateUnprocessable(
        CueSheet cueSheet,
        List<string> diagnostics,
        List<string> parserWarnings,
        string rawLog,
        string diagnostic)
    {
        diagnostics.Add(diagnostic);
        return new VerificationResult
        {
            AlbumPath = cueSheet.FilePath ?? string.Empty,
            CuePath = cueSheet.FilePath,
            CueOrigin = cueSheet.Origin,
            AccurateRipStatus = AccurateRipStatus.Unprocessable,
            ConfidenceScore = 0,
            CtdbStatus = CtdbStatus.Unprocessable,
            CtdbParityAvailable = false,
            Diagnostics = diagnostics,
            VerifiedAt = DateTimeOffset.UtcNow,
            ParserWarnings = parserWarnings,
            RawLog = rawLog
        };

    }
}

