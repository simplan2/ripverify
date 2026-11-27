namespace RipVerify.Core.Models;

public enum SpectrumChannelMode
{
    Mix,
    Left,
    Right
}

public sealed record SpectrumAnalysisOptions
{
    public int FftSize { get; init; } = 2048;
    public string WindowFunction { get; init; } = "Hann";
    public SpectrumChannelMode Channel { get; init; } = SpectrumChannelMode.Left;
    public double MinDb { get; init; } = -90.0;
    public double MaxDb { get; init; }
    public double Gamma { get; init; } = 1.0;

    public static readonly int[] SupportedFftSizes = [1024, 2048, 4096, 8192];
    public static readonly double[] SupportedMinDbValues = [-120.0, -100.0, -90.0, -80.0, -70.0, -60.0];
    public static readonly double[] SupportedGammaValues = [0.5, 0.65, 0.8, 1.0, 1.2, 1.5];

    public SpectrumAnalysisOptions Normalize(int availableChannels = 2)
    {
        var fft = Array.IndexOf(SupportedFftSizes, FftSize) >= 0 ? FftSize : 2048;
        var window = string.Equals(WindowFunction, "Hann", StringComparison.OrdinalIgnoreCase) ? "Hann" : "Hann";
        var channel = availableChannels > 1 ? Channel : SpectrumChannelMode.Mix;
        var minDb = Array.IndexOf(SupportedMinDbValues, MinDb) >= 0 ? MinDb : -90.0;
        var gamma = Array.IndexOf(SupportedGammaValues, Gamma) >= 0 ? Gamma : 1.0;
        return this with { FftSize = fft, WindowFunction = window, Channel = channel, MinDb = minDb, MaxDb = 0.0, Gamma = gamma };
    }
}

public sealed record AudioFileInfo
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string CodecName { get; init; } = string.Empty;
    public string FormatName { get; init; } = string.Empty;
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public int BitsPerSample { get; init; }
    public int BitrateKbps { get; init; }
    public TimeSpan Duration { get; init; }
}

public sealed record SpectrogramData
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] PixelsBgra { get; init; } = System.Array.Empty<byte>();
    public double MinDb { get; init; }
    public double MaxDb { get; init; }
    public double Gamma { get; init; } = 1.0;
    public double MaxFrequency { get; init; }
    public double DurationSeconds { get; init; }
    public int FftSize { get; init; }
    public string WindowFunction { get; init; } = string.Empty;
    public SpectrumChannelMode ChannelMode { get; init; } = SpectrumChannelMode.Mix;
}

public sealed record SpectrumAnalysisResult
{
    public AudioFileInfo? FileInfo { get; init; }
    public SpectrogramData? Spectrogram { get; init; }
    public string? ErrorKey { get; init; }
    public string? ErrorDetail { get; init; }
    public bool IsCancelled { get; init; }
    public SpectrumAnalysisOptions? AppliedOptions { get; init; }
}
