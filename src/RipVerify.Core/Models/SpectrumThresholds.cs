namespace RipVerify.Core.Models;

public static class SpectrumThresholds
{
    public const double HighCutoffGuardHz = 19500.0;
    public const double HighCutoffNyquistMarginHz = 2500.0;
    public const double HighCutoffPenaltyMultiplier = 0.3;
    public const double StreamingCutoffMinHz = 15400.0;
    public const double PlatformIsrcExtendedCutoffMinHz = 14000.0;
    public const double StreamingCutoffMaxHz = 19000.0;
    public const double FakeLosslessCutoffHz = 15000.0;

    public const double BrickwallWallSlopeDbPerKHz = 24.0;
    public const double BrickwallAboveCutoffLevelDb = -35.0;
    public const double NaturalRolloffTransitionWidthHz = 1500.0;
    public const double NaturalRolloffAboveCutoffLevelDb = -30.0;
    public const double NaturalRolloffCutoffIqrHz = 500.0;
    public const double NaturalRolloffCutoffSpreadHz = 500.0;
    public const double BlockyFrameRatioThreshold = 0.2;
    public const double HighCutoffBrickwallMinHz = 20000.0;
    public const double HighCutoffBrickwallWallSlopeDbPerKHz = 13.0;
}
