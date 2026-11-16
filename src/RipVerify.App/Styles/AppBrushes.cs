using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using RipVerify.Core.Models;

namespace RipVerify.App.Styles;

public static class AppBrushes
{
    public static IBrush Accent => Get("RvAccentBrush");
    public static IBrush Danger => Get("RvDangerBrush");
    public static IBrush Muted => Get("RvIndicatorMutedBrush");
    public static IBrush Verified => Get("StatusVerifiedBrush");
    public static IBrush AuthenticWithLog => Get("StatusAuthenticWithLogBrush");
    public static IBrush Streaming => Get("StatusStreamingBrush");
    public static IBrush Undetermined => Get("StatusUndeterminedBrush");
    public static IBrush Fake => Get("StatusFakeBrush");
    public static IBrush Unprocessable => Get("StatusUnprocessableBrush");
    public static IBrush Success => Get("RvSuccessBrush");
    public static IBrush Warning => Get("RvWarningBrush");
    public static IBrush TrackUnknown => Get("RvTrackUnknownBrush");

    public static IBrush ForStatus(VerificationStatus status)
    {
        return status switch
        {
            VerificationStatus.VerifiedCdRip => Verified,
            VerificationStatus.VerifiedWithWarnings => Verified,
            VerificationStatus.AuthenticRipWithLog => AuthenticWithLog,
            VerificationStatus.LikelyStreaming => Streaming,
            VerificationStatus.UndeterminedLossless => Undetermined,
            VerificationStatus.FakeLossless => Fake,
            VerificationStatus.Unprocessable => Unprocessable,
            _ => Undetermined
        };
    }

    private static IBrush Get(string key)
        => Application.Current?.TryFindResource(key, out var value) == true && value is IBrush brush
            ? brush
            : Brushes.Transparent;
}
