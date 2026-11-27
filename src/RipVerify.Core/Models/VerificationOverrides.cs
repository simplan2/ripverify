using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RipVerify.Core.Models;

public sealed record VerificationOverrides
{
    private static readonly Regex MsfRegex = new(@"^\s*(\d+):(\d{1,2}):(\d{1,2})\s*$", RegexOptions.Compiled);

    public int OffsetSamples { get; init; }
    public TimeSpan Pregap { get; init; }
    public TimeSpan DataTrackLength { get; init; }

    public bool HasAny => OffsetSamples != 0 || Pregap > TimeSpan.Zero || DataTrackLength > TimeSpan.Zero;
    public bool RequiresOverlay => Pregap > TimeSpan.Zero || DataTrackLength > TimeSpan.Zero;

    public static bool TryParseMsf(string? text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var match = MsfRegex.Match(text);
        if (!match.Success ||
            !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var frames) ||
            seconds > 59 ||
            frames > 74)
        {
            return false;
        }

        value = TimeSpan.FromSeconds((minutes * 60d) + seconds + (frames / 75d));
        return true;
    }

    public static long ToFrames(TimeSpan value)
    {
        return (long)Math.Round(value.TotalSeconds * 75d, MidpointRounding.AwayFromZero);
    }

    public static string FormatMsf(TimeSpan value)
    {
        return FormatFrames(ToFrames(value));
    }

    public static string FormatFrames(long frames)
    {
        if (frames < 0)
        {
            frames = 0;
        }

        var minutes = frames / (75L * 60L);
        var seconds = (frames / 75L) % 60L;
        var frame = frames % 75L;
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", minutes, seconds, frame);
    }
}
