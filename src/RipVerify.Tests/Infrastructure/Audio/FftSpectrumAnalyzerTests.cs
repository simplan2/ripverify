namespace RipVerify.Tests.Infrastructure.Audio;

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RipVerify.Core.Models;
using RipVerify.Core.Services;
using RipVerify.Core.Services.Classification;
using RipVerify.Infrastructure.Audio;
using Xunit;

[Trait("Category", "Integration")]
public sealed class FftSpectrumAnalyzerTests : IDisposable
{
    private static readonly SpectrumAnalysisOptions Options = new();
    private readonly string _directory;
    private readonly FftSpectrumAnalyzer _analyzer;

    public FftSpectrumAnalyzerTests()
    {
        _directory = Directory.CreateTempSubdirectory("ripverify-spectrum-").FullName;

        var reader = new FfmpegPcmReader();
        _analyzer = new FftSpectrumAnalyzer(reader);
    }

    [Fact]
    public async Task FullSpectrum22kHz_IsNotBrickwall()
    {
        var path = AudioFixtures.CreateFullSpectrum(_directory);

        var result = await _analyzer.AnalyzeAsync(path, Options, CancellationToken.None);

        result.BandEnergyDb.Should().NotBeEmpty();
        result.NyquistCutoffHz.Should().BeGreaterThan(20000);
        result.BrickwallScore.Should().BeLessThan(0.40);
        result.IsBrickwallSuspected.Should().BeFalse();
    }

    [Fact]
    public async Task FullSpectrum96kHz_UsesNativeSampleRateAndNyquist()
    {
        var path = AudioFixtures.CreateHiResFullSpectrum(_directory);

        var result = await _analyzer.AnalyzeAsync(path, Options, CancellationToken.None);

        result.BandEnergyDb.Should().NotBeEmpty();
        result.SampleRateHz.Should().Be(96000);
        result.NyquistLimitHz.Should().BeApproximately(48000, 0.1);
        result.NyquistCutoffHz.Should().BeGreaterThan(40000);
        result.IsBrickwallSuspected.Should().BeFalse();
    }

    [Fact]
    public async Task GradualRolloff15kHz_IsNotFlaggedAsBrickwall()
    {
        var path = AudioFixtures.CreateGradualRolloff(_directory);

        var result = await _analyzer.AnalyzeAsync(path, Options, CancellationToken.None);

        result.BandEnergyDb.Should().NotBeEmpty();
        result.NyquistCutoffHz.Should().BeInRange(14000, 16500);
        result.BrickwallScore.Should().BeLessThan(0.40);
        result.IsBrickwallSuspected.Should().BeFalse();
        result.WorstTrackFilePath.Should().BeNull();
    }

    [Fact]
    public async Task Mp3LikeBrickwall16kHz_IsFlaggedAsBrickwall()
    {
        var path = AudioFixtures.CreateMp3LikeBrickwall(_directory);

        var result = await _analyzer.AnalyzeAsync(path, Options, CancellationToken.None);

        result.BandEnergyDb.Should().NotBeEmpty();
        result.NyquistCutoffHz.Should().BeInRange(14500, 17500);
        result.BrickwallScore.Should().BeGreaterThanOrEqualTo(0.65);
        result.IsBrickwallSuspected.Should().BeTrue();
    }

    [Fact]
    public async Task MasteringFilterAt19700Hz_IsNotFlaggedAsBrickwall()
    {
        var path = AudioFixtures.CreateMasteringFilter(_directory);

        var result = await _analyzer.AnalyzeAsync(path, Options, CancellationToken.None);

        result.BandEnergyDb.Should().NotBeEmpty();
        result.NyquistCutoffHz.Should().BeInRange(18000, 20500);
        result.RawBrickwallScore.Should().BeGreaterThanOrEqualTo(0.65);
        result.BrickwallScore.Should().BeLessThan(0.40);
        result.BrickwallScore.Should().BeApproximately(
            result.RawBrickwallScore * SpectrumThresholds.HighCutoffPenaltyMultiplier,
            0.001);
        result.MasteringFilterDetected.Should().BeTrue();
        result.IsBrickwallSuspected.Should().BeFalse();
        result.Tracks.Should().ContainSingle();
        result.Tracks[0].MasteringFilterDetected.Should().BeTrue();
    }

    [Fact]
    public async Task LunoJamesCorpus_IsFakeLossless()
    {
        var folder = Environment.GetEnvironmentVariable("RIPVERIFY_LUNOJAMES_PATH")
            ?? @"D:\Archivos De Musica\Test Rip\LunoJames - Chapter33";
        if (!Directory.Exists(folder))
        {
            return;
        }

        var paths = Directory.GetFiles(folder, "*.flac", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        paths.Should().NotBeEmpty();

        var metadataReader = new TagLibMetadataReader();
        var album = await metadataReader.ReadAlbumMetadataAsync(paths, CancellationToken.None);
        album.Tracks.Should().OnlyContain(track => !string.IsNullOrWhiteSpace(track.Isrc));

        var originReader = new OriginSignalReader();
        var origin = await originReader.ReadAsync(album, CancellationToken.None);
        origin.HasPlatformIsrc.Should().BeTrue();

        var spectrum = await _analyzer.AnalyzeAlbumAsync(album, Options, CancellationToken.None);
        spectrum.BandEnergyDb.Should().NotBeEmpty();
        spectrum.SampleRateHz.Should().Be(44100);
        spectrum.BitsPerSample.Should().Be(16);
        spectrum.NyquistLimitHz.Should().BeApproximately(22050, 0.1);
        spectrum.NyquistCutoffHz.Should().BeInRange(15500, 19000);
        spectrum.Shape.Should().Be(SpectralShape.Brickwall);
        spectrum.IsBlockySpectrum.Should().BeFalse();
        spectrum.Tracks.Should().OnlyContain(track =>
            track.Shape == SpectralShape.Brickwall &&
            track.NyquistCutoffHz >= 15500 &&
            track.NyquistCutoffHz <= 19000 &&
            track.BandEnergyDb.Count > 0 &&
            track.BandEdgesHz.Count > 0);

        var partial = new VerificationResult
        {
            AlbumPath = folder,
            AccurateRipStatus = AccurateRipStatus.NotFound,
            CtdbStatus = CtdbStatus.NotFound,
            Status = VerificationStatus.UndeterminedLossless,
            StatusIsPreliminary = true,
            Diagnostics = new List<string>()
        };
        var classified = new VerificationClassifier().Classify(partial, spectrum, origin);

        classified.Status.Should().Be(VerificationStatus.FakeLossless);
        classified.Diagnostics.Should().Contain(d => d.Contains("brickwall consensus"));
    }

    [Fact]
    public async Task AlexBuenoCorpus_NoiseFloorAboveCutoff_IsFakeLossless()
    {
        var folder = Environment.GetEnvironmentVariable("RIPVERIFY_ALEXBUENO_PATH")
            ?? @"D:\Archivos De Musica\Test Rip\Alex Bueno - Los Años Dorados";
        if (!Directory.Exists(folder))
        {
            return;
        }

        var paths = Directory.GetFiles(folder, "*.flac", SearchOption.TopDirectoryOnly)
            .Where(path =>
            {
                var name = Path.GetFileName(path);
                return name.StartsWith("02.", StringComparison.Ordinal) ||
                       name.StartsWith("03.", StringComparison.Ordinal) ||
                       name.StartsWith("08.", StringComparison.Ordinal) ||
                       name.StartsWith("11.", StringComparison.Ordinal);
            })
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        paths.Should().HaveCount(4);

        var metadataReader = new TagLibMetadataReader();
        var album = await metadataReader.ReadAlbumMetadataAsync(paths, CancellationToken.None);
        var originReader = new OriginSignalReader();
        var origin = await originReader.ReadAsync(album, CancellationToken.None);
        origin.HasPlatformIsrc.Should().BeTrue();

        var spectrum = await _analyzer.AnalyzeAlbumAsync(album, Options, CancellationToken.None);
        spectrum.BandEnergyDb.Should().NotBeEmpty();
        spectrum.SampleRateHz.Should().Be(44100);
        spectrum.NyquistLimitHz.Should().BeApproximately(22050, 0.1);

        var track02 = spectrum.Tracks.Single(track =>
            Path.GetFileName(track.FilePath).StartsWith("02.", StringComparison.Ordinal));
        var track03 = spectrum.Tracks.Single(track =>
            Path.GetFileName(track.FilePath).StartsWith("03.", StringComparison.Ordinal));
        var track11 = spectrum.Tracks.Single(track =>
            Path.GetFileName(track.FilePath).StartsWith("11.", StringComparison.Ordinal));

        track02.NyquistCutoffHz.Should().BeInRange(15000, 17000);
        track03.NyquistCutoffHz.Should().BeInRange(15000, 17000);
        track11.NyquistCutoffHz.Should().BeGreaterThanOrEqualTo(SpectrumThresholds.PlatformIsrcExtendedCutoffMinHz);
        spectrum.Shape.Should().Be(SpectralShape.Brickwall);
        spectrum.Tracks.Should().OnlyContain(track => track.Shape == SpectralShape.Brickwall);
        spectrum.IsBlockySpectrum.Should().BeFalse();

        var partial = new VerificationResult
        {
            AlbumPath = folder,
            AccurateRipStatus = AccurateRipStatus.NotFound,
            CtdbStatus = CtdbStatus.NotFound,
            Status = VerificationStatus.UndeterminedLossless,
            StatusIsPreliminary = true,
            Diagnostics = new List<string>()
        };
        var classified = new VerificationClassifier().Classify(partial, spectrum, origin);

        classified.Status.Should().Be(VerificationStatus.FakeLossless);
    }

    [Fact]
    public async Task ZarWavCorpus_IsFakeLossless()
    {
        var folder = Environment.GetEnvironmentVariable("RIPVERIFY_ZAR_WAV_PATH")
            ?? @"D:\Archivos De Musica\Test Rip\Mp3\Zar - Por favor (1997) - wav";
        if (!Directory.Exists(folder))
        {
            return;
        }

        var paths = Directory.GetFiles(folder, "*.wav", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        paths.Should().HaveCount(4);

        var metadataReader = new TagLibMetadataReader();
        var album = await metadataReader.ReadAlbumMetadataAsync(paths, CancellationToken.None);
        var originReader = new OriginSignalReader();
        var origin = await originReader.ReadAsync(album, CancellationToken.None);
        origin.HasPlatformIsrc.Should().BeFalse();

        var spectrum = await _analyzer.AnalyzeAlbumAsync(album, Options, CancellationToken.None);
        spectrum.NyquistCutoffHz.Should().BeInRange(15000, 16000);
        spectrum.Shape.Should().Be(SpectralShape.Brickwall);
        spectrum.Tracks.Count(track => track.Shape == SpectralShape.Brickwall)
            .Should().BeGreaterThanOrEqualTo(3);

        var partial = new VerificationResult
        {
            AlbumPath = folder,
            AccurateRipStatus = AccurateRipStatus.NotFound,
            CtdbStatus = CtdbStatus.NotFound,
            Status = VerificationStatus.UndeterminedLossless,
            StatusIsPreliminary = true,
            Diagnostics = new List<string>()
        };
        var classified = new VerificationClassifier().Classify(partial, spectrum, origin);

        classified.Status.Should().Be(VerificationStatus.FakeLossless);
        classified.Diagnostics.Should().Contain(d => d.Contains("brickwall consensus"));
    }

    [Fact]
    public async Task ZarMp3Corpus_IsFakeLosslessAt48kHz()
    {
        var folder = Environment.GetEnvironmentVariable("RIPVERIFY_ZAR_MP3_PATH")
            ?? @"D:\Archivos De Musica\Test Rip\Mp3\Zar - Por Favor (1997) - mp3";
        if (!Directory.Exists(folder))
        {
            return;
        }

        var paths = Directory.GetFiles(folder, "*.mp3", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        paths.Should().HaveCount(4);

        var metadataReader = new TagLibMetadataReader();
        var album = await metadataReader.ReadAlbumMetadataAsync(paths, CancellationToken.None);
        var originReader = new OriginSignalReader();
        var origin = await originReader.ReadAsync(album, CancellationToken.None);
        origin.HasPlatformIsrc.Should().BeFalse();

        var spectrum = await _analyzer.AnalyzeAlbumAsync(album, Options, CancellationToken.None);
        var track02 = spectrum.Tracks.Single(track =>
            Path.GetFileName(track.FilePath).Contains("Club Mix", StringComparison.OrdinalIgnoreCase));

        track02.SampleRateHz.Should().Be(48000);
        track02.NyquistLimitHz.Should().BeApproximately(24000, 0.1);
        track02.NyquistCutoffHz.Should().BeInRange(19500, 20500);
        track02.Shape.Should().Be(SpectralShape.Brickwall);
        track02.IsBrickwallSuspected.Should().BeTrue();
        track02.MasteringFilterDetected.Should().BeFalse();
        spectrum.Shape.Should().Be(SpectralShape.Brickwall);

        var partial = new VerificationResult
        {
            AlbumPath = folder,
            AccurateRipStatus = AccurateRipStatus.NotFound,
            CtdbStatus = CtdbStatus.NotFound,
            Status = VerificationStatus.UndeterminedLossless,
            StatusIsPreliminary = true,
            Diagnostics = new List<string>()
        };
        var classified = new VerificationClassifier().Classify(partial, spectrum, origin);

        classified.Status.Should().Be(VerificationStatus.FakeLossless);
    }

    [Fact]
    public async Task JoseJoseMp3Corpus_IsFakeLossless()
    {
        var folder = Environment.GetEnvironmentVariable("RIPVERIFY_JOSEJOSE_PATH")
            ?? @"D:\Archivos De Musica\Test Rip\Mp3\Jose Jose - El Príncipe de la Canción\CD1";
        var paths = new[]
        {
            Path.Combine(folder, "01 - El Amar Y El Querer.mp3"),
            Path.Combine(folder, "03 - Lo Pasado, Pasado (Remasterizado).mp3")
        };
        if (!paths.All(File.Exists))
        {
            return;
        }

        var metadataReader = new TagLibMetadataReader();
        var album = await metadataReader.ReadAlbumMetadataAsync(paths, CancellationToken.None);
        var originReader = new OriginSignalReader();
        var origin = await originReader.ReadAsync(album, CancellationToken.None);
        origin.HasPlatformIsrc.Should().BeFalse();

        var spectrum = await _analyzer.AnalyzeAlbumAsync(album, Options, CancellationToken.None);
        spectrum.Tracks.Should().HaveCount(2);
        spectrum.Tracks.Should().OnlyContain(track => track.Shape == SpectralShape.Brickwall);
        spectrum.Shape.Should().Be(SpectralShape.Brickwall);
        spectrum.IsBlockySpectrum.Should().BeFalse();

        var partial = new VerificationResult
        {
            AlbumPath = folder,
            AccurateRipStatus = AccurateRipStatus.NotFound,
            CtdbStatus = CtdbStatus.NotFound,
            Status = VerificationStatus.UndeterminedLossless,
            StatusIsPreliminary = true,
            Diagnostics = new List<string>()
        };
        var classified = new VerificationClassifier().Classify(partial, spectrum, origin);

        classified.Status.Should().Be(VerificationStatus.FakeLossless);
    }

    [Fact]
    public async Task SalserinCorpus_IsUndeterminedLossless()
    {
        var folder = Environment.GetEnvironmentVariable("RIPVERIFY_SALSERIN_PATH")
            ?? @"D:\Archivos De Musica\Test Rip\Salserin - Orqesta Salserin [1993-WAV]";
        if (!Directory.Exists(folder))
        {
            return;
        }

        var paths = Directory.GetFiles(folder, "*.wav", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        paths.Should().NotBeEmpty();

        var metadataReader = new TagLibMetadataReader();
        var album = await metadataReader.ReadAlbumMetadataAsync(paths, CancellationToken.None);
        var originReader = new OriginSignalReader();
        var origin = await originReader.ReadAsync(album, CancellationToken.None);
        origin.HasPlatformIsrc.Should().BeFalse();

        var spectrum = await _analyzer.AnalyzeAlbumAsync(album, Options, CancellationToken.None);
        spectrum.NyquistCutoffHz.Should().BeInRange(16000, 18000);
        spectrum.Shape.Should().Be(SpectralShape.NaturalRolloff);
        spectrum.IsBlockySpectrum.Should().BeFalse();

        var partial = new VerificationResult
        {
            AlbumPath = folder,
            AccurateRipStatus = AccurateRipStatus.NotFound,
            CtdbStatus = CtdbStatus.NotFound,
            Status = VerificationStatus.UndeterminedLossless,
            StatusIsPreliminary = true,
            Diagnostics = new List<string>()
        };
        var classified = new VerificationClassifier().Classify(partial, spectrum, origin);

        classified.Status.Should().Be(VerificationStatus.UndeterminedLossless);
        classified.Diagnostics.Should().Contain(d => d.Contains("natural rolloff"));
    }

    [Fact]
    public void ClassifyShape_SteepWallWithWideTransition_IsBrickwall()
    {
        var shape = FftSpectrumAnalyzer.ClassifyShape(
            hasKnee: true,
            cutoffHz: 18088,
            nyquistHz: 22050,
            transitionWidthHz: 3488.4,
            wallSlopeDbPerKHz: 71.5,
            aboveCutoffLevelDb: -70.8,
            cutoffIqrHz: 2045.7,
            cutoffPercentileSpreadHz: 4155.9,
            isBrickwallSuspected: true);

        shape.Should().Be(SpectralShape.Brickwall);
    }

    [Fact]
    public void ClassifyShape_SteepWallAt48kHz_IsBrickwall()
    {
        var shape = FftSpectrumAnalyzer.ClassifyShape(
            hasKnee: true,
            cutoffHz: 19922,
            nyquistHz: 24000,
            transitionWidthHz: 7734.4,
            wallSlopeDbPerKHz: 69.0,
            aboveCutoffLevelDb: -84.7,
            cutoffIqrHz: 2625.0,
            cutoffPercentileSpreadHz: 2343.8,
            isBrickwallSuspected: true);

        shape.Should().Be(SpectralShape.Brickwall);
    }

    [Fact]
    public void ClassifyShape_ModerateWallWideTransition_IsNaturalRolloff()
    {
        var shape = FftSpectrumAnalyzer.ClassifyShape(
            hasKnee: true,
            cutoffHz: 17205,
            nyquistHz: 22050,
            transitionWidthHz: 3014.6,
            wallSlopeDbPerKHz: 20.0,
            aboveCutoffLevelDb: -52.7,
            cutoffIqrHz: 3337.6,
            cutoffPercentileSpreadHz: 5447.9,
            isBrickwallSuspected: true);

        shape.Should().Be(SpectralShape.NaturalRolloff);
    }

    [Fact]
    public void ClassifyShape_SteepWallWithEnergyAboveCutoff_IsNaturalRolloff()
    {
        var shape = FftSpectrumAnalyzer.ClassifyShape(
            hasKnee: true,
            cutoffHz: 9561,
            nyquistHz: 22050,
            transitionWidthHz: 990.5,
            wallSlopeDbPerKHz: 25.9,
            aboveCutoffLevelDb: -16.8,
            cutoffIqrHz: null,
            cutoffPercentileSpreadHz: null,
            isBrickwallSuspected: true);

        shape.Should().Be(SpectralShape.NaturalRolloff);
    }

    [Theory]
    [InlineData(40.0, 15.0, 1.0, 1.0)]
    [InlineData(0.0, 0.0, 0.0, 0.0)]
    [InlineData(5.0, 0.1, 0.3, 0.1245)]
    [InlineData(80.0, 30.0, 1.5, 1.0)]
    public void ComputeBrickwallScore_UsesFixedWeights(
        double energyDropDb,
        double rolloffSlopeDbPerKHz,
        double flatnessAfterCutoff,
        double expected)
    {
        var score = FftSpectrumAnalyzer.ComputeBrickwallScore(
            energyDropDb,
            rolloffSlopeDbPerKHz,
            flatnessAfterCutoff);

        score.Should().BeApproximately(expected, 0.001);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
