using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;

namespace RipVerify.Infrastructure.Cue;

public sealed class CueVerifyOverlayService : ICueVerifyOverlayService
{
    private const int DataTrackGapFrames = 152 * 75;
    private static readonly Regex TrackLineRegex = new(@"^\s*TRACK\s+(\d+)\s+AUDIO\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PregapLineRegex = new(@"^\s*PREGAP\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public CueVerifyOverlay Create(CueSheet cue, VerificationOverrides verificationOverrides)
    {
        if (string.IsNullOrWhiteSpace(cue.FilePath))
        {
            throw new InvalidOperationException("CueVerifyOverlay_CuePathMissing");
        }

        var originalCuePath = Path.GetFullPath(cue.FilePath);
        var directory = Path.GetDirectoryName(originalCuePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            throw new InvalidOperationException("CueVerifyOverlay_DirectoryMissing");
        }

        var cueBaseName = Path.GetFileNameWithoutExtension(originalCuePath);
        var (cueText, cueEncoding) = ReadText(originalCuePath);
        var modifiedCueText = ApplyPregap(cueText, verificationOverrides.Pregap);
        var tempCuePath = CreateUniquePath(directory, cueBaseName, ".cue");

        string? tempLogPath = null;
        try
        {
            File.WriteAllText(tempCuePath, modifiedCueText, cueEncoding);

            if (verificationOverrides.DataTrackLength > TimeSpan.Zero)
            {
                var logPath = FindLog(directory, cueBaseName);
                var (logText, logEncoding) = ReadText(logPath);
                var modifiedLogText = ApplyDataTrack(logText, cue.Tracks.Count, verificationOverrides.DataTrackLength);
                tempLogPath = Path.ChangeExtension(tempCuePath, ".log");
                File.WriteAllText(tempLogPath, modifiedLogText, logEncoding);
            }

            return new CueVerifyOverlay(tempCuePath, new Cleanup(tempCuePath, tempLogPath));
        }
        catch
        {
            TryDelete(tempCuePath);
            TryDelete(tempLogPath);
            throw;
        }
    }

    private static string ApplyPregap(string cueText, TimeSpan pregap)
    {
        if (pregap <= TimeSpan.Zero)
        {
            return cueText;
        }

        var lines = SplitLines(cueText);
        var trackIndex = lines.FindIndex(IsTrackOne);
        if (trackIndex < 0)
        {
            throw new InvalidOperationException("CueVerifyOverlay_Track01NotFound");
        }

        for (var i = lines.Count - 1; i > trackIndex; i--)
        {
            if (TrackLineRegex.IsMatch(lines[i]))
            {
                continue;
            }

            if (PregapLineRegex.IsMatch(lines[i]))
            {
                lines.RemoveAt(i);
            }
        }

        lines.Insert(trackIndex + 1, "    PREGAP " + VerificationOverrides.FormatMsf(pregap));
        return string.Join("\r\n", lines);
    }

    private static string ApplyDataTrack(string logText, int audioTrackCount, TimeSpan dataTrackLength)
    {
        if (audioTrackCount <= 0)
        {
            throw new InvalidOperationException("CueVerifyOverlay_NoAudioTracks");
        }

        var lines = SplitLines(logText);
        var lastEnd = -1L;
        var foundLastAudioRow = false;

        foreach (var line in lines)
        {
            if (TryParseLogRow(line, out var trackNumber, out _, out var end) &&
                trackNumber == audioTrackCount)
            {
                lastEnd = end;
                foundLastAudioRow = true;
            }
        }

        if (!foundLastAudioRow)
        {
            throw new InvalidOperationException("CueVerifyOverlay_LogTocNotFound");
        }

        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (TryParseLogRow(lines[i], out var trackNumber, out _, out _) && trackNumber > audioTrackCount)
            {
                lines.RemoveAt(i);
            }
        }

        var lastAudioIndex = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (TryParseLogRow(lines[i], out var trackNumber, out _, out _) && trackNumber == audioTrackCount)
            {
                lastAudioIndex = i;
            }
        }

        if (lastAudioIndex < 0)
        {
            throw new InvalidOperationException("CueVerifyOverlay_LogTocNotFound");
        }

        var dataLengthFrames = VerificationOverrides.ToFrames(dataTrackLength);
        if (dataLengthFrames <= 0)
        {
            throw new InvalidOperationException("CueVerifyOverlay_InvalidDataLength");
        }

        var dataStart = lastEnd + 1 + DataTrackGapFrames;
        var dataEnd = dataStart + dataLengthFrames - 1;
        var row = string.Format(
            CultureInfo.InvariantCulture,
            "{0,9}  | {1,8} | {2,8} |  {3,8}    | {4,8}   ",
            audioTrackCount + 1,
            VerificationOverrides.FormatFrames(dataStart),
            VerificationOverrides.FormatFrames(dataLengthFrames),
            dataStart,
            dataEnd);

        lines.Insert(lastAudioIndex + 1, row);
        return string.Join("\r\n", lines);
    }

    private static string FindLog(string directory, string cueBaseName)
    {
        var preferred = Path.Combine(directory, cueBaseName + ".log");
        if (File.Exists(preferred))
        {
            return preferred;
        }

        var logs = Directory.GetFiles(directory, "*.log");
        return logs.Length == 1
            ? logs[0]
            : throw new InvalidOperationException(logs.Length == 0
                ? "CueVerifyOverlay_LogNotFound"
                : "CueVerifyOverlay_LogAmbiguous");
    }

    private static string CreateUniquePath(string directory, string baseName, string extension)
    {
        for (var attempt = 0; attempt < 32; attempt++)
        {
            var token = Guid.NewGuid().ToString("N").Substring(0, 8);
            var path = Path.Combine(directory, "." + baseName + ".rvverify-" + token + extension);
            if (!File.Exists(path))
            {
                return path;
            }
        }

        throw new InvalidOperationException("CueVerifyOverlay_TempPathUnavailable");
    }

    private static List<string> SplitLines(string text)
    {
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
    }

    private static bool IsTrackOne(string line)
    {
        var match = TrackLineRegex.Match(line);
        return match.Success && int.TryParse(match.Groups[1].Value, out var trackNumber) && trackNumber == 1;
    }

    private static bool TryParseLogRow(string line, out int trackNumber, out long start, out long end)
    {
        trackNumber = 0;
        start = 0;
        end = 0;

        var parts = line.Split('|');
        return parts.Length == 5 &&
               int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out trackNumber) &&
               long.TryParse(parts[3].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out start) &&
               long.TryParse(parts[4].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out end) &&
               trackNumber > 0;
    }

    private static (string Text, Encoding Encoding) ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), new UnicodeEncoding(false, true));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), new UnicodeEncoding(true, true));
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3), new UTF8Encoding(true));
        }

        return (new UTF8Encoding(false).GetString(bytes), new UTF8Encoding(false));
    }

    private static void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch
        {
        }
    }

    private sealed class Cleanup : IDisposable
    {
        private readonly string _cuePath;
        private readonly string? _logPath;

        public Cleanup(string cuePath, string? logPath)
        {
            _cuePath = cuePath;
            _logPath = logPath;
        }

        public void Dispose()
        {
            TryDelete(_cuePath);
            TryDelete(_logPath);
        }
    }
}
