namespace RipVerify.Core.Models;

public sealed record SpectrumTrackAnalysis
{
    public string FilePath { get; init; } = string.Empty;
    public double NyquistCutoffHz { get; init; }
    public int SampleRateHz { get; init; }
    public int BitsPerSample { get; init; }
    public double NyquistLimitHz { get; init; }
    public bool IsBlockySpectrum { get; init; }
    public double BrickwallScore { get; init; }
    public double RawBrickwallScore { get; init; }
    public bool IsBrickwallSuspected { get; init; }
    public bool MasteringFilterDetected { get; init; }
    public SpectralShape? Shape { get; init; }
    public double WallSlopeDbPerKHz { get; init; }
    public double? TransitionWidthHz { get; init; }
    public double? CutoffIqrHz { get; init; }
    public double? CutoffPercentileSpread { get; init; }
    public double? AboveCutoffLevelDb { get; init; }
    public IReadOnlyList<double> BandEnergyDb { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> BandEdgesHz { get; init; } = Array.Empty<double>();
}
