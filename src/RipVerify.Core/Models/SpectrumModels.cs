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
    Phoenix,
    Inferno
}

public readonly record struct SpectrumPaletteStop(double Offset, byte R, byte G, byte B);

public static class SpectrumPalettes
{
    public static readonly SpectrumPalette[] Supported =
    [
        SpectrumPalette.Aurora,
        SpectrumPalette.Mako,
        SpectrumPalette.Phoenix,
        SpectrumPalette.Inferno
    ];

    private static readonly SpectrumPaletteStop[] AuroraStops =
    [
        new(0.0, 7, 10, 24),
        new(1.0 / 6.0, 27, 40, 88),
        new(2.0 / 6.0, 52, 76, 140),
        new(3.0 / 6.0, 88, 140, 158),
        new(4.0 / 6.0, 110, 175, 140),
        new(5.0 / 6.0, 190, 203, 168),
        new(1.0, 240, 238, 222)
    ];

   // private static readonly SpectrumPaletteStop[] AuroraStops =
   //[
   //    new(0.0, 7, 10, 24),
   //     new(1.0 / 6.0, 27, 40, 88),
   //     new(2.0 / 6.0, 52, 76, 140),
   //     new(3.0 / 6.0, 80, 128, 152),
   //     new(4.0 / 6.0, 126, 168, 144),
   //     new(5.0 / 6.0, 190, 203, 168),
   //     new(1.0, 240, 238, 222)
   //];

    private static readonly SpectrumPaletteStop[] MakoStops =
    [
        new(0.0, 8, 10, 26),
        new(1.0 / 6.0, 24, 59, 99),
        new(2.0 / 6.0, 45, 100, 128), //new(2.0 / 6.0, 39, 107, 131)
        new(3.0 / 6.0, 41, 154, 145),
        new(4.0 / 6.0, 100, 190, 145),
        new(5.0 / 6.0, 181, 217, 154),
        new(1.0, 240, 232, 197)
    ];


    private static readonly SpectrumPaletteStop[] PhoenixStops =
[
    new(0.0, 6, 8, 20),              // Fondo con más profundidad
    new(1.0 / 6.0, 12, 6, 86),       // Índigo profundo (sin cambios)
    new(2.0 / 6.0, 110, 28, 114),    // Púrpura magenta (sin cambios)
    new(3.0 / 6.0, 225, 35, 40),     // Rojo ligeramente suavizado
    new(3.5 / 6.0, 228, 70, 52),     // Stop intermedio (opcional)
    new(4.0 / 6.0, 217, 111, 65),    // Naranja tostado (sin cambios)
    new(5.0 / 6.0, 232, 186, 96),    // Amarillo dorado (sin cambios)
    new(1.0, 248, 236, 214)          // Blanco crema (sin cambios)
];
    //private static readonly SpectrumPaletteStop[] PhoenixStops =
    //[
    //    new(0.0, 6, 8, 20),
    //    new(1.0 / 6.0, 12, 6, 86),
    //    new(2.0 / 6.0, 110, 28, 114),
    //    new(3.0 / 6.0, 225, 35, 40),
    //    new(4.0 / 6.0, 217, 111, 65),
    //    new(5.0 / 6.0, 232, 186, 96),
    //    new(1.0, 248, 236, 214)
    //];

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
            SpectrumPalette.Phoenix => PhoenixStops,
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
