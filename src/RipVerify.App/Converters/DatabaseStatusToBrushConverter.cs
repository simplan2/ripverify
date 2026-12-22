using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using RipVerify.App.Styles;
using RipVerify.Core.Models;

namespace RipVerify.App.Converters;

public enum VerificationOutcome
{
    Verified,
    Partial,
    Mismatch,
    NotFound,
    NoData
}

public static class VerificationPresentation
{
    public static IBrush BrushFor(AccurateRipStatus status) => status switch
    {
        AccurateRipStatus.AccuratelyRipped => AppBrushes.Verified,
        AccurateRipStatus.Inaccurate => AppBrushes.Warning,
        AccurateRipStatus.NotFound => AppBrushes.Muted,
        _ => AppBrushes.Unprocessable
    };

    public static IBrush BrushFor(CtdbStatus status) => status switch
    {
        CtdbStatus.AccuratelyRipped => AppBrushes.Verified,
        CtdbStatus.Inaccurate => AppBrushes.Warning,
        CtdbStatus.NotFound => AppBrushes.Muted,
        _ => AppBrushes.Unprocessable
    };

    public static IBrush BrushFor(VerificationOutcome outcome) => outcome switch
    {
        VerificationOutcome.Verified => AppBrushes.Verified,
        VerificationOutcome.Partial => AppBrushes.Warning,
        VerificationOutcome.Mismatch => AppBrushes.Warning,
        VerificationOutcome.NotFound => AppBrushes.Muted,
        _ => AppBrushes.Unprocessable
    };

    public static VerificationOutcome Overall(VerificationResult? result)
    {
        if (result is null) return VerificationOutcome.NoData;

        var arFull = IsFullMatch(result.AccurateRipStatus, result.AccurateRipMatches, result.AccurateRipMismatches);
        var ctdbFull = IsFullMatch(result.CtdbStatus, result.CtdbMatches, result.CtdbMismatches);
        if (arFull || ctdbFull)
            return VerificationOutcome.Verified;

        if (IsPartialMatch(result.AccurateRipMatches, result.AccurateRipMismatches) ||
            IsPartialMatch(result.CtdbMatches, result.CtdbMismatches))
            return VerificationOutcome.Partial;

        var arMismatch = result.AccurateRipStatus != AccurateRipStatus.NotFound &&
                         result.AccurateRipStatus != AccurateRipStatus.Unprocessable &&
                         result.AccurateRipMismatches > 0 &&
                         result.AccurateRipMatches == 0;
        var ctdbMismatch = result.CtdbStatus != CtdbStatus.NotFound &&
                           result.CtdbStatus != CtdbStatus.Unprocessable &&
                           result.CtdbMismatches > 0 &&
                           result.CtdbMatches == 0;
        if (arMismatch || ctdbMismatch)
            return VerificationOutcome.Mismatch;

        if (result.AccurateRipStatus == AccurateRipStatus.NotFound ||
            result.CtdbStatus == CtdbStatus.NotFound)
            return VerificationOutcome.NotFound;

        return VerificationOutcome.NoData;
    }

    public static bool IsFullMatch(AccurateRipStatus status, int matches, int mismatches) =>
        status == AccurateRipStatus.AccuratelyRipped || (matches > 0 && mismatches == 0);

    public static bool IsFullMatch(CtdbStatus status, int matches, int mismatches) =>
        status == CtdbStatus.AccuratelyRipped || (matches > 0 && mismatches == 0);

    public static bool IsBothSourceVerified(VerificationResult result) =>
        IsFullMatch(result.AccurateRipStatus, result.AccurateRipMatches, result.AccurateRipMismatches) &&
        IsFullMatch(result.CtdbStatus, result.CtdbMatches, result.CtdbMismatches);

    public static IBrush BrushForVerifiedOutcome(VerificationResult result) =>
        IsBothSourceVerified(result) ? AppBrushes.Verified : AppBrushes.Success;

    private static bool IsPartialMatch(int matches, int mismatches) => matches > 0 && mismatches > 0;
}

public sealed class DatabaseStatusToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            AccurateRipStatus accurateRip => VerificationPresentation.BrushFor(accurateRip),
            CtdbStatus ctdb => VerificationPresentation.BrushFor(ctdb),
            _ => AppBrushes.Unprocessable
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
