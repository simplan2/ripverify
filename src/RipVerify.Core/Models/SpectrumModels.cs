namespace RipVerify.Core.Models;

public enum SpectrumChannelMode
{
    Mix,
    Left,
    Right
}

public enum SpectrumPalette
{
    Aurora,
    Mako,
    Batlow,
    Inferno
}

public readonly record struct SpectrumPaletteStop(double Offset, byte R, byte G, byte B);

public static class SpectrumPalettes
{
    public static readonly SpectrumPalette[] Supported =
    [
        SpectrumPalette.Aurora,
        SpectrumPalette.Mako,
        SpectrumPalette.Batlow,
        SpectrumPalette.Inferno
    ];

    private static readonly SpectrumPaletteStop[] AuroraStops =
    [
        new(0.0, 7, 10, 24),
        new(1.0 / 6.0, 27, 40, 88),
        new(2.0 / 6.0, 52, 76, 140),
        new(3.0 / 6.0, 78, 126, 150),
        new(4.0 / 6.0, 126, 166, 143),
        new(5.0 / 6.0, 190, 203, 168),
        new(1.0, 240, 238, 222)
    ];

    private static readonly SpectrumPaletteStop[] MakoStops =
    [
        new(0.0, 8, 13, 28),
        new(1.0 / 6.0, 24, 59, 99),
        new(2.0 / 6.0, 39, 107, 131),
        new(3.0 / 6.0, 41, 154, 145),
        new(4.0 / 6.0, 100, 190, 145),
        new(5.0 / 6.0, 181, 217, 154),
        new(1.0, 240, 232, 197)
    ];

    private static readonly SpectrumPaletteStop[] BatlowStops =
    [
        new(0.0, 16, 27, 54),
        new(1.0 / 6.0, 36, 70, 107),
        new(2.0 / 6.0, 54, 122, 128),
        new(3.0 / 6.0, 85, 166, 138),
        new(4.0 / 6.0, 160, 189, 121),
        new(5.0 / 6.0, 215, 198, 107),
        new(1.0, 245, 230, 160)
    ];

    private static readonly SpectrumPaletteStop[] InfernoStops =
    [
        new(0.0, 0, 0, 4),
        new(1.0 / 6.0, 27, 12, 65),
        new(2.0 / 6.0, 74, 12, 107),
        new(3.0 / 6.0, 165, 44, 96),
        new(4.0 / 6.0, 237, 105, 37),
        new(5.0 / 6.0, 251, 155, 6),
        new(1.0, 252, 255, 164)
    ];

    public static IReadOnlyList<SpectrumPaletteStop> GetStops(SpectrumPalette palette)
        => palette switch
        {
            SpectrumPalette.Mako => MakoStops,
            SpectrumPalette.Batlow => BatlowStops,
            SpectrumPalette.Inferno => InfernoStops,
            _ => AuroraStops
        };
}

public sealed record SpectrumAnalysisOptions
{
    public int FftSize { get; init; } = 2048;
    public string WindowFunction { get; init; } = "Hann";
    public SpectrumChannelMode Channel { get; init; } = SpectrumChannelMode.Left;
    public double MinDb { get; init; } = -100.0;
    public double MaxDb { get; init; }
    public double Gamma { get; init; } = 1.0;
    public SpectrumPalette Palette { get; init; } = SpectrumPalette.Mako;

    public static readonly int[] SupportedFftSizes = [1024, 2048, 4096, 8192];
    public static readonly double[] SupportedMinDbValues = [-120.0, -100.0, -90.0, -80.0, -70.0, -60.0];
    public static readonly double[] SupportedGammaValues = [0.5, 0.65, 0.8, 1.0, 1.2, 1.5];

    public SpectrumAnalysisOptions Normalize(int availableChannels = 2)
    {
        var fft = Array.IndexOf(SupportedFftSizes, FftSize) >= 0 ? FftSize : 2048;
        var window = string.Equals(WindowFunction, "Hann", StringComparison.OrdinalIgnoreCase) ? "Hann" : "Hann";
        var channel = availableChannels > 1 ? Channel : SpectrumChannelMode.Mix;
        var minDb = Array.IndexOf(SupportedMinDbValues, MinDb) >= 0 ? MinDb : -100.0;
        var gamma = Array.IndexOf(SupportedGammaValues, Gamma) >= 0 ? Gamma : 1.0;
        var palette = Array.IndexOf(SpectrumPalettes.Supported, Palette) >= 0 ? Palette : SpectrumPalette.Mako;
        return this with { FftSize = fft, WindowFunction = window, Channel = channel, MinDb = minDb, MaxDb = 0.0, Gamma = gamma, Palette = palette };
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
    public SpectrumPalette Palette { get; init; } = SpectrumPalette.Mako;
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
