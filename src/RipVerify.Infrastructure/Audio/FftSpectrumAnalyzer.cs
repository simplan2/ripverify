using FftSharp;
using System.Numerics;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using Serilog;

namespace RipVerify.Infrastructure.Audio;

public sealed class FftSpectrumAnalyzer : ISpectrumAnalyzer
{
    private const double KneeSearchStartHz = 8000.0;
    private const double SmoothingWindowHz = 300.0;
    private const double PeakSearchStartHz = 1000.0;
    private const double EnergyBeforeHz = 1000.0;
    private const double EnergyAfterHz = 2000.0;
    private const double EnergyPostOffsetHz = 1000.0;
    private const double FlatnessAfterCutoffOffsetHz = 2000.0;
    private const double PassbandReferenceStartHz = 6000.0;
    private const double PassbandReferenceEndHz = 12000.0;
    private const double WallPassbandToleranceDb = 50.0;
    private const double OnsetDropDb = 10.0;
    private const double NoiseFloorDropDb = 35.0;
    private const double WallSlopeBeforeHz = 500.0;
    private const double WallSlopeAfterHz = 500.0;
    private const double WallSlopeDbPerKHz = 12.0;
    private const double CutoffHoldHz = 500.0;
    private const double PassbandHoldHz = 500.0;
    private const double SlopeMeasurementBeforeHz = 3000.0;
    private const double SlopeMeasurementAfterHz = 3000.0;
    private const double BlockyRegionStartHz = 12000.0;
    private const double BlockyRegionBeforeKneeHz = 5000.0;
    private const double BlockyRegionEndOffsetHz = 500.0;
    private const double BlockyGridStepHz = 200.0;
    private const int BlockyMedianWindow = 5;
    private const double BlockyQuantizationDb = 1.5;
    private const int BlockyMinRuns = 6;
    private const double HistogramMinDb = -160.0;
    private const double HistogramMaxDb = 40.0;
    private const double HistogramStepDb = 0.5;
    private const int PerFrameMetricStride = 4;

    private readonly FfmpegPcmReader _ffmpegReader;

    public FftSpectrumAnalyzer(FfmpegPcmReader ffmpegReader)
    {
        _ffmpegReader = ffmpegReader;
    }

    public async Task<SpectrumAnalysis> AnalyzeAlbumAsync(
        AlbumMetadata album,
        SpectrumAnalysisOptions options,
        CancellationToken cancellationToken)
    {
        if (album is null)
        {
            return SpectrumAnalysis.Empty;
        }

        var incompleteTracks = album.Tracks
            .Where(track => track.IsIncomplete || track.Warnings.Contains("TrackIncomplete", StringComparer.Ordinal))
            .ToList();
        if (incompleteTracks.Count > 0)
        {
            Log.Information(
                "Album spectrum analysis ignoring {Count} incomplete track(s): {Tracks}",
                incompleteTracks.Count,
                string.Join("; ", incompleteTracks.Select(track => track.FilePath)));
        }

        var trackPaths = album.Tracks
            .Where(track => !track.IsIncomplete && !track.Warnings.Contains("TrackIncomplete", StringComparer.Ordinal))
            .Select(track => track.FilePath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (trackPaths.Count == 0)
        {
            Log.Warning("Album spectrum analysis skipped: no complete track paths available for album {Album}", album.Album);
            return SpectrumAnalysis.Empty;
        }

        if (trackPaths.Count == 1)
        {
            return await AnalyzeAsync(trackPaths[0], options, cancellationToken).ConfigureAwait(false);
        }

        var perTrack = new List<(string Path, SpectrumAnalysis Analysis)>();
        foreach (var trackPath in trackPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var analysis = await AnalyzeAsync(trackPath, options, cancellationToken).ConfigureAwait(false);
            if (analysis.BandEnergyDb.Count == 0)
            {
                Log.Warning("Album spectrum analysis skipped unreadable track: {TrackPath}", trackPath);
                continue;
            }

            perTrack.Add((trackPath, analysis));
        }

        if (perTrack.Count == 0)
        {
            Log.Warning("Album spectrum analysis failed for every track of album {Album}", album.Album);
            return SpectrumAnalysis.Empty;
        }

        // The "worst" track is the one with the lowest cutoff, because that is the track the
        // user needs to identify when the aggregate reports a low NyquistCutoffHz. The album
        // BrickwallScore still uses the maximum so the most suspicious track is never hidden.
        var worst = perTrack
            .OrderBy(item => item.Analysis.NyquistCutoffHz)
            .ThenByDescending(item => item.Analysis.BrickwallScore)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .First();

        var minimumNyquist = perTrack.Min(item => item.Analysis.NyquistCutoffHz);
        var maximumScore = perTrack.Max(item => item.Analysis.BrickwallScore);
        var maximumRawScore = perTrack.Max(item => item.Analysis.RawBrickwallScore);
        var masteringFilterDetected = perTrack.Any(item => item.Analysis.MasteringFilterDetected);
        var blockySpectrum = perTrack.Any(item => item.Analysis.IsBlockySpectrum);
        var albumShape = ResolveAlbumShape(perTrack.Select(item => item.Analysis.Shape).ToList());
        var bandCount = perTrack.Min(item => item.Analysis.BandEnergyDb.Count);
        var averagedBands = new List<double>(bandCount);
        for (var band = 0; band < bandCount; band++)
        {
            averagedBands.Add(perTrack.Average(item => item.Analysis.BandEnergyDb[band]));
        }

        Log.Information(
            "Album spectrum analysis completed: Album={Album} Tracks={TrackCount} WorstTrack={WorstTrack} " +
            "MaxBrickwallScore={BrickwallScore:F3} MaxRawBrickwallScore={RawBrickwallScore:F3} " +
            "MasteringFilterDetected={MasteringFilterDetected} IsBlockySpectrum={IsBlockySpectrum} " +
            "MinNyquistCutoffHz={NyquistCutoffHz:F0} Shape={Shape}",
            album.Album,
            perTrack.Count,
            worst.Path,
            maximumScore,
            maximumRawScore,
            masteringFilterDetected,
            blockySpectrum,
            minimumNyquist,
            albumShape);

        return new SpectrumAnalysis
        {
            NyquistCutoffHz = minimumNyquist,
            SampleRateHz = worst.Analysis.SampleRateHz,
            BitsPerSample = worst.Analysis.BitsPerSample,
            NyquistLimitHz = worst.Analysis.NyquistLimitHz,
            IsBlockySpectrum = blockySpectrum,
            BrickwallScore = maximumScore,
            RawBrickwallScore = maximumRawScore,
            IsBrickwallSuspected = perTrack.Any(item => item.Analysis.IsBrickwallSuspected),
            MasteringFilterDetected = masteringFilterDetected,
            Shape = albumShape,
            WallSlopeDbPerKHz = worst.Analysis.WallSlopeDbPerKHz,
            TransitionWidthHz = worst.Analysis.TransitionWidthHz,
            CutoffIqrHz = worst.Analysis.CutoffIqrHz,
            CutoffPercentileSpread = worst.Analysis.CutoffPercentileSpread,
            AboveCutoffLevelDb = worst.Analysis.AboveCutoffLevelDb,
            BandEnergyDb = averagedBands,
            BandEdgesHz = worst.Analysis.BandEdgesHz,
            Tracks = perTrack
                .Select(item => new SpectrumTrackAnalysis
                {
                    FilePath = item.Path,
                    NyquistCutoffHz = item.Analysis.NyquistCutoffHz,
                    SampleRateHz = item.Analysis.SampleRateHz,
                    BitsPerSample = item.Analysis.BitsPerSample,
                    NyquistLimitHz = item.Analysis.NyquistLimitHz,
                    IsBlockySpectrum = item.Analysis.IsBlockySpectrum,
                    BrickwallScore = item.Analysis.BrickwallScore,
                    RawBrickwallScore = item.Analysis.RawBrickwallScore,
                    IsBrickwallSuspected = item.Analysis.IsBrickwallSuspected,
                    MasteringFilterDetected = item.Analysis.MasteringFilterDetected,
                    Shape = item.Analysis.Shape,
                    WallSlopeDbPerKHz = item.Analysis.WallSlopeDbPerKHz,
                    TransitionWidthHz = item.Analysis.TransitionWidthHz,
                    CutoffIqrHz = item.Analysis.CutoffIqrHz,
                    CutoffPercentileSpread = item.Analysis.CutoffPercentileSpread,
                    AboveCutoffLevelDb = item.Analysis.AboveCutoffLevelDb,
                    BandEnergyDb = item.Analysis.BandEnergyDb,
                    BandEdgesHz = item.Analysis.BandEdgesHz
                })
                .ToList(),
            SpectralFlatness = worst.Analysis.SpectralFlatness,
            RolloffSlopeDbPerKHz = worst.Analysis.RolloffSlopeDbPerKHz,
            WorstTrackFilePath = worst.Path
        };
    }

    public async Task<SpectrumAnalysis> AnalyzeAsync(string audioFilePath, SpectrumAnalysisOptions options, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
        {
            Log.Warning("Audio file not found for spectrum analysis: {Path}", audioFilePath);
            return SpectrumAnalysis.Empty;
        }

        try
        {
            Log.Debug("Starting spectrum analysis for {AudioFilePath}", audioFilePath);

            var (sampleRate, bitsPerSample) = ReadAudioProperties(audioFilePath, options.SampleRateHint);
            var nyquistHz = sampleRate / 2.0;
            var pcm = await _ffmpegReader.ReadMonoAsync(audioFilePath, sampleRate, cancellationToken).ConfigureAwait(false);
            if (pcm == null || pcm.Length == 0)
            {
                Log.Warning(
                    "Failed to decode audio or empty PCM for spectrum analysis: {AudioFilePath}. Check the bundled FFmpeg native libraries and the FFmpeg warnings above.",
                    audioFilePath);
                return SpectrumAnalysis.Empty;
            }

            if (pcm.Length < sampleRate * 2) // less than 2 seconds
            {
                Log.Warning(
                    "Audio too short for spectrum analysis: {AudioFilePath} Samples={SampleCount} SampleRate={SampleRate}",
                    audioFilePath,
                    pcm.Length,
                    sampleRate);
                return SpectrumAnalysis.Empty;
            }

            var fftSize = options.FftSize;
            var hopSize = options.HopSize;
            if (fftSize < 256 || hopSize <= 0 || pcm.Length < fftSize)
            {
                Log.Warning(
                    "Invalid or insufficient FFT configuration for spectrum analysis: {AudioFilePath} FftSize={FftSize} HopSize={HopSize} Samples={SampleCount}",
                    audioFilePath,
                    fftSize,
                    hopSize,
                    pcm.Length);
                return SpectrumAnalysis.Empty;
            }

            int frameCount = Math.Max(1, (pcm.Length - fftSize) / hopSize + 1);
            var binCount = fftSize / 2 + 1;
            var histogramBins = (int)Math.Round((HistogramMaxDb - HistogramMinDb) / HistogramStepDb) + 1;
            var binHistogram = new int[binCount * histogramBins];
            var bandEdges = BuildBandEdges(options.BandEdgesHz, nyquistHz);
            var bandCount = Math.Max(0, bandEdges.Count - 1);
            var bandLowBins = new int[bandCount];
            var bandHighBins = new int[bandCount];
            var bandPowerHistory = new List<double>[bandCount];
            for (var band = 0; band < bandCount; band++)
            {
                bandLowBins[band] = Math.Max(1, FrequencyToBin(bandEdges[band], fftSize, sampleRate));
                bandHighBins[band] = Math.Max(
                    bandLowBins[band],
                    Math.Min(binCount - 1, FrequencyToBin(bandEdges[band + 1], fftSize, sampleRate)));
                bandPowerHistory[band] = new List<double>(frameCount);
            }

            var smoothingBins = Math.Max(3, Odd((int)Math.Round(SmoothingWindowHz * fftSize / sampleRate)));
            var searchStartBin = Math.Max(1, (int)(KneeSearchStartHz * fftSize / sampleRate));
            var searchEndBin = Math.Min(
                binCount - 2,
                (int)((nyquistHz - 500.0) * fftSize / sampleRate));
            var peakStartBin = Math.Max(1, FrequencyToBin(PeakSearchStartHz, fftSize, sampleRate));
            peakStartBin = Math.Min(peakStartBin, searchEndBin);
            var referenceLowBin = Math.Max(1, FrequencyToBin(PassbandReferenceStartHz, fftSize, sampleRate));
            var referenceHighBin = Math.Min(
                binCount - 1,
                FrequencyToBin(PassbandReferenceEndHz, fftSize, sampleRate));

            var window = new double[fftSize];
            for (var i = 0; i < fftSize; i++)
            {
                window[i] = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (fftSize - 1)));
            }

            var complex = new Complex[fftSize];
            var frameDb = new double[binCount];
            var frameCutoffsHz = new List<double>();
            var blockyFrameCount = 0;
            var blockyFrameEvaluated = 0;
            for (var frame = 0; frame < frameCount; frame++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var frameStart = frame * hopSize;
                for (var i = 0; i < fftSize; i++)
                {
                    var idx = frameStart + i;
                    complex[i] = idx < pcm.Length
                        ? new Complex(pcm[idx] * window[i], 0)
                        : Complex.Zero;
                }

                FFT.Forward(complex);

                for (var bin = 0; bin < binCount; bin++)
                {
                    var power = complex[bin].Magnitude;
                    power *= power;
                    var db = 10 * Math.Log10(power + 1e-20);
                    frameDb[bin] = db;
                    var histogramIndex = (int)Math.Round((db - HistogramMinDb) / HistogramStepDb);
                    histogramIndex = Math.Clamp(histogramIndex, 0, histogramBins - 1);
                    binHistogram[(bin * histogramBins) + histogramIndex]++;
                }

                for (var band = 0; band < bandCount; band++)
                {
                    var lowBin = bandLowBins[band];
                    var highBin = bandHighBins[band];
                    double powerSum = 0;
                    for (var bin = lowBin; bin <= highBin; bin++)
                    {
                        var magnitude = complex[bin].Magnitude;
                        powerSum += magnitude * magnitude;
                    }

                    bandPowerHistory[band].Add(powerSum / (highBin - lowBin + 1));
                }

                if (frame % PerFrameMetricStride == 0)
                {
                    var frameSmoothedDb = MovingAverage(frameDb, smoothingBins);
                    var framePeakDb = frameSmoothedDb
                        .Skip(peakStartBin)
                        .Take(searchEndBin - peakStartBin + 1)
                        .Max();
                    var frameCutoffBin = FindDynamicCutoffBin(
                        frameSmoothedDb,
                        searchStartBin,
                        searchEndBin,
                        framePeakDb - OnsetDropDb,
                        fftSize,
                        sampleRate);
                    if (frameCutoffBin.HasValue)
                    {
                        var frameCutoffHz = frameCutoffBin.Value * sampleRate / (double)fftSize;
                        if (frameCutoffHz < nyquistHz - 1000.0)
                        {
                            frameCutoffsHz.Add(frameCutoffHz);
                            blockyFrameEvaluated++;
                            if (ComputeBlockiness(frameSmoothedDb, fftSize, sampleRate, frameCutoffHz))
                            {
                                blockyFrameCount++;
                            }
                        }
                    }
                }
            }

            var percentilePower = PercentilePowerFromHistogram(
                binHistogram,
                binCount,
                histogramBins,
                frameCount,
                options.EnergyPercentile);
            var peak = percentilePower.Max();
            if (peak <= 0 || double.IsNaN(peak) || double.IsInfinity(peak))
            {
                Log.Warning(
                    "FFT produced no usable energy for spectrum analysis: {AudioFilePath} Peak={Peak}",
                    audioFilePath,
                    peak);
                return SpectrumAnalysis.Empty;
            }

            var bandEnergies = new List<double>(bandCount);
            for (var band = 0; band < bandCount; band++)
            {
                bandEnergies.Add(10 * Math.Log10(Percentile(bandPowerHistory[band], options.EnergyPercentile) + 1e-20));
            }

            var dbSpectrum = ToDecibels(percentilePower);
            var smoothedDb = MovingAverage(dbSpectrum, smoothingBins);

            var kneeHz = nyquistHz;

            // Use the music peak as the reference instead of the background noise. A fixed
            // absolute threshold is easily fooled by a low noise floor above a real cutoff,
            // which leaves the apparent spectrum full-band even when the music stops at
            // 15-16 kHz. The peak-relative threshold ignores that noise cloud and the
            // smoothing above keeps isolated noise spikes from becoming a false cutoff.
            var peakDb = smoothedDb
                .Skip(peakStartBin)
                .Take(searchEndBin - peakStartBin + 1)
                .Max();
            var passbandReferenceDb = MeanLevelDb(smoothedDb, referenceLowBin, referenceHighBin);

            var onsetCutoffBin = FindDynamicCutoffBin(
                smoothedDb,
                searchStartBin,
                searchEndBin,
                peakDb - OnsetDropDb,
                fftSize,
                sampleRate);
            var wallBin = FindSteepestWallBin(
                smoothedDb,
                searchStartBin,
                searchEndBin,
                passbandReferenceDb,
                fftSize,
                sampleRate,
                out var wallSlopeDbPerKHz);

            // A real lossy wall is a short, steep drop. Refine it to the peak-relative
            // noise-floor crossing, but only when the wall is steep enough; a gradual
            // mastering rolloff falls back to its onset instead of the end of the filter.
            int? cutoffBin = null;
            if (wallBin.HasValue && wallSlopeDbPerKHz >= WallSlopeDbPerKHz)
            {
                var wallBeforeBins = Math.Max(1, (int)Math.Round(WallSlopeBeforeHz * fftSize / sampleRate));
                var wallAfterBins = Math.Max(1, (int)Math.Round(WallSlopeAfterHz * fftSize / sampleRate));
                var refineLowBin = Math.Max(searchStartBin, wallBin.Value - wallBeforeBins);
                var refineHighBin = Math.Min(searchEndBin, wallBin.Value + wallAfterBins);
                cutoffBin = FindFirstBelowThreshold(
                    smoothedDb,
                    refineLowBin,
                    refineHighBin,
                    peakDb - NoiseFloorDropDb) ?? wallBin;
            }
            else
            {
                cutoffBin = onsetCutoffBin;
            }

            var hasKnee = cutoffBin.HasValue;
            if (cutoffBin.HasValue)
            {
                kneeHz = cutoffBin.Value * sampleRate / (double)fftSize;
            }

            double energyDropDb = 0;
            double rolloffSlopeDbPerKHz = 0;
            double flatnessAfterCutoff = 0;

            if (hasKnee)
            {
                var preLowBin = FrequencyToBin(kneeHz - EnergyBeforeHz, fftSize, sampleRate);
                var preHighBin = FrequencyToBin(kneeHz - 200.0, fftSize, sampleRate);
                var postLowBin = FrequencyToBin(kneeHz + EnergyPostOffsetHz, fftSize, sampleRate);
                var postHighBin = FrequencyToBin(kneeHz + EnergyAfterHz, fftSize, sampleRate);
                preLowBin = Math.Max(1, preLowBin);
                preHighBin = Math.Min(percentilePower.Length - 1, preHighBin);
                postLowBin = Math.Max(1, postLowBin);
                postHighBin = Math.Min(percentilePower.Length - 1, postHighBin);

                if (postHighBin > postLowBin && preHighBin > preLowBin)
                {
                    var preDb = MeanDecibels(percentilePower, preLowBin, preHighBin);
                    var postDb = MeanDecibels(percentilePower, postLowBin, postHighBin);
                    energyDropDb = Math.Max(0, preDb - postDb);
                }

                // Measure the average rolloff across a wide band around the knee. Using only the
                // steepest local window overstates gentle mastering rolloffs from the 90s while
                // still saturating for the near-vertical wall of a lossy transcode.
                var wideSlopeLowBin = Math.Max(1, FrequencyToBin(kneeHz - SlopeMeasurementBeforeHz, fftSize, sampleRate));
                var wideSlopeHighBin = Math.Min(
                    percentilePower.Length - 2,
                    FrequencyToBin(kneeHz + SlopeMeasurementAfterHz, fftSize, sampleRate));
                if (wideSlopeHighBin - wideSlopeLowBin >= 8)
                {
                    rolloffSlopeDbPerKHz = Math.Abs(
                        LinearSlopeDbPerKHz(smoothedDb, wideSlopeLowBin, wideSlopeHighBin, fftSize, sampleRate));
                }

                var flatLowBin = FrequencyToBin(kneeHz + FlatnessAfterCutoffOffsetHz, fftSize, sampleRate);
                var flatHighBin = FrequencyToBin(nyquistHz - 200.0, fftSize, sampleRate);
                flatLowBin = Math.Max(1, flatLowBin);
                flatHighBin = Math.Min(percentilePower.Length - 1, flatHighBin);

                if (flatHighBin - flatLowBin >= 8)
                {
                    flatnessAfterCutoff = ComputeFlatnessAfterCutoff(smoothedDb, flatLowBin, flatHighBin);
                }
            }
            else
            {
                kneeHz = nyquistHz;
            }

            var blockyFrameRatio = blockyFrameEvaluated > 0
                ? blockyFrameCount / (double)blockyFrameEvaluated
                : 0;
            var isBlockySpectrum = kneeHz < nyquistHz - 1000.0
                && blockyFrameEvaluated > 0
                && blockyFrameRatio >= SpectrumThresholds.BlockyFrameRatioThreshold;

            double? cutoffIqrHz = null;
            double? cutoffPercentileSpreadHz = null;
            if (frameCutoffsHz.Count >= 4)
            {
                frameCutoffsHz.Sort();
                cutoffIqrHz = PercentileSorted(frameCutoffsHz, 75) - PercentileSorted(frameCutoffsHz, 25);
                cutoffPercentileSpreadHz = PercentileSorted(frameCutoffsHz, 95) - PercentileSorted(frameCutoffsHz, 50);
            }

            double? transitionWidthHz = null;
            double? aboveCutoffLevelDb = null;
            if (hasKnee)
            {
                var f6Bin = FindDynamicCutoffBin(
                    smoothedDb,
                    searchStartBin,
                    searchEndBin,
                    passbandReferenceDb - 6.0,
                    fftSize,
                    sampleRate);
                var f30Bin = FindDynamicCutoffBin(
                    smoothedDb,
                    searchStartBin,
                    searchEndBin,
                    passbandReferenceDb - 30.0,
                    fftSize,
                    sampleRate);
                if (f6Bin.HasValue && f30Bin.HasValue && f30Bin.Value > f6Bin.Value)
                {
                    transitionWidthHz = (f30Bin.Value - f6Bin.Value) * sampleRate / (double)fftSize;
                }

                var aboveLowBin = Math.Max(1, FrequencyToBin(kneeHz + 500.0, fftSize, sampleRate));
                var aboveHighBin = Math.Min(
                    smoothedDb.Length - 1,
                    FrequencyToBin(nyquistHz - 200.0, fftSize, sampleRate));
                if (aboveHighBin - aboveLowBin >= 8)
                {
                    aboveCutoffLevelDb = MeanLevelDb(smoothedDb, aboveLowBin, aboveHighBin) - passbandReferenceDb;
                }
            }

            var rawBrickwallScore = ComputeBrickwallScore(energyDropDb, rolloffSlopeDbPerKHz, flatnessAfterCutoff);
            var highCutoff = kneeHz > SpectrumThresholds.HighCutoffGuardHz
                && kneeHz >= nyquistHz - SpectrumThresholds.HighCutoffNyquistMarginHz;
            var masteringFilterDetected = highCutoff && rawBrickwallScore >= options.BrickwallThreshold;
            var brickwallScore = highCutoff
                ? rawBrickwallScore * SpectrumThresholds.HighCutoffPenaltyMultiplier
                : rawBrickwallScore;
            var isBrickwallSuspected = !masteringFilterDetected && brickwallScore >= options.BrickwallThreshold;
            var shape = ClassifyShape(
                hasKnee,
                kneeHz,
                nyquistHz,
                transitionWidthHz,
                wallSlopeDbPerKHz,
                aboveCutoffLevelDb,
                cutoffIqrHz,
                cutoffPercentileSpreadHz,
                isBrickwallSuspected);

            Log.Debug(
                "Spectrum analysis completed: {AudioFilePath} SampleRate={SampleRate} BitsPerSample={BitsPerSample} " +
                "Samples={SampleCount} Frames={FrameCount} KneeHz={KneeHz:F0} EnergyDropDb={EnergyDropDb:F1} " +
                "RolloffSlopeDbPerKHz={RolloffSlopeDbPerKHz:F1} FlatnessAfterCutoff={FlatnessAfterCutoff:F2} " +
                "RawBrickwallScore={RawBrickwallScore:F3} BrickwallScore={BrickwallScore:F3} " +
                "MasteringFilterDetected={MasteringFilterDetected} IsBlockySpectrum={IsBlockySpectrum} " +
                "BlockyFrameRatio={BlockyFrameRatio:F2} Shape={Shape} WallSlopeDbPerKHz={WallSlopeDbPerKHz:F1} " +
                "TransitionWidthHz={TransitionWidthHz} AboveCutoffLevelDb={AboveCutoffLevelDb} Bands={BandCount}",
                audioFilePath,
                sampleRate,
                bitsPerSample,
                pcm.Length,
                frameCount,
                kneeHz,
                energyDropDb,
                rolloffSlopeDbPerKHz,
                flatnessAfterCutoff,
                rawBrickwallScore,
                brickwallScore,
                masteringFilterDetected,
                isBlockySpectrum,
                blockyFrameRatio,
                shape,
                wallSlopeDbPerKHz,
                transitionWidthHz,
                aboveCutoffLevelDb,
                bandEnergies.Count);

            return new SpectrumAnalysis
            {
                NyquistCutoffHz = kneeHz,
                SampleRateHz = sampleRate,
                BitsPerSample = bitsPerSample,
                NyquistLimitHz = nyquistHz,
                IsBlockySpectrum = isBlockySpectrum,
                BrickwallScore = brickwallScore,
                RawBrickwallScore = rawBrickwallScore,
                IsBrickwallSuspected = isBrickwallSuspected,
                MasteringFilterDetected = masteringFilterDetected,
                Shape = shape,
                WallSlopeDbPerKHz = wallSlopeDbPerKHz,
                TransitionWidthHz = transitionWidthHz,
                CutoffIqrHz = cutoffIqrHz,
                CutoffPercentileSpread = cutoffPercentileSpreadHz,
                AboveCutoffLevelDb = aboveCutoffLevelDb,
                BandEnergyDb = bandEnergies,
                BandEdgesHz = bandEdges,
                Tracks = new[]
                {
                    new SpectrumTrackAnalysis
                    {
                        FilePath = audioFilePath,
                        NyquistCutoffHz = kneeHz,
                        SampleRateHz = sampleRate,
                        BitsPerSample = bitsPerSample,
                        NyquistLimitHz = nyquistHz,
                        IsBlockySpectrum = isBlockySpectrum,
                        BrickwallScore = brickwallScore,
                        RawBrickwallScore = rawBrickwallScore,
                        IsBrickwallSuspected = isBrickwallSuspected,
                        MasteringFilterDetected = masteringFilterDetected,
                        Shape = shape,
                        WallSlopeDbPerKHz = wallSlopeDbPerKHz,
                        TransitionWidthHz = transitionWidthHz,
                        CutoffIqrHz = cutoffIqrHz,
                        CutoffPercentileSpread = cutoffPercentileSpreadHz,
                        AboveCutoffLevelDb = aboveCutoffLevelDb,
                        BandEnergyDb = bandEnergies,
                        BandEdgesHz = bandEdges
                    }
                },
                SpectralFlatness = flatnessAfterCutoff,
                RolloffSlopeDbPerKHz = rolloffSlopeDbPerKHz
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Spectrum analysis failed for {AudioFilePath}", audioFilePath);
            return SpectrumAnalysis.Empty;
        }
    }

    internal static SpectralShape? ResolveAlbumShape(IReadOnlyList<SpectralShape?> shapes)
    {
        var analyzed = shapes
            .Where(shape => shape.HasValue)
            .Select(shape => shape!.Value)
            .ToList();
        if (analyzed.Count == 0)
        {
            return null;
        }

        var brickwallCount = analyzed.Count(shape => shape == SpectralShape.Brickwall);
        if (brickwallCount * 2 > analyzed.Count)
        {
            return SpectralShape.Brickwall;
        }

        var masterLimitedCount = analyzed.Count(shape => shape == SpectralShape.MasterLimited);
        if (masterLimitedCount * 2 > analyzed.Count)
        {
            return SpectralShape.MasterLimited;
        }

        var naturalRolloffCount = analyzed.Count(shape => shape == SpectralShape.NaturalRolloff);
        if (naturalRolloffCount * 2 > analyzed.Count)
        {
            return SpectralShape.NaturalRolloff;
        }

        var fullSpectrumCount = analyzed.Count(shape => shape == SpectralShape.FullSpectrum);
        if (fullSpectrumCount * 2 > analyzed.Count)
        {
            return SpectralShape.FullSpectrum;
        }

        if (brickwallCount > 0 || masterLimitedCount > 0)
        {
            return SpectralShape.MasterLimited;
        }

        if (naturalRolloffCount > 0)
        {
            return SpectralShape.NaturalRolloff;
        }

        return SpectralShape.FullSpectrum;
    }

    internal static SpectralShape ClassifyShape(
        bool hasKnee,
        double cutoffHz,
        double nyquistHz,
        double? transitionWidthHz,
        double wallSlopeDbPerKHz,
        double? aboveCutoffLevelDb,
        double? cutoffIqrHz,
        double? cutoffPercentileSpreadHz,
        bool isBrickwallSuspected)
    {
        if (!hasKnee)
        {
            return isBrickwallSuspected ? SpectralShape.Brickwall : SpectralShape.FullSpectrum;
        }

        if (cutoffHz >= nyquistHz - 500.0)
        {
            return SpectralShape.FullSpectrum;
        }

        var steepWall = wallSlopeDbPerKHz >= SpectrumThresholds.BrickwallWallSlopeDbPerKHz;
        var silentAboveCutoff = aboveCutoffLevelDb.HasValue
            && aboveCutoffLevelDb.Value <= SpectrumThresholds.BrickwallAboveCutoffLevelDb;
        var highCutoffWall = cutoffHz >= SpectrumThresholds.HighCutoffBrickwallMinHz
            && cutoffHz < nyquistHz - 500.0
            && wallSlopeDbPerKHz >= SpectrumThresholds.HighCutoffBrickwallWallSlopeDbPerKHz
            && silentAboveCutoff;
        if (highCutoffWall
            || (cutoffHz < nyquistHz - 1000.0
                && steepWall
                && silentAboveCutoff))
        {
            return SpectralShape.Brickwall;
        }

        var wideTransition = transitionWidthHz.HasValue
            && transitionWidthHz.Value >= SpectrumThresholds.NaturalRolloffTransitionWidthHz;
        var energyAboveCutoff = aboveCutoffLevelDb.HasValue
            && aboveCutoffLevelDb.Value > SpectrumThresholds.NaturalRolloffAboveCutoffLevelDb;
        var unstableCutoff = (cutoffIqrHz.HasValue
                && cutoffIqrHz.Value >= SpectrumThresholds.NaturalRolloffCutoffIqrHz)
            || (cutoffPercentileSpreadHz.HasValue
                && cutoffPercentileSpreadHz.Value >= SpectrumThresholds.NaturalRolloffCutoffSpreadHz);
        if (wideTransition || energyAboveCutoff || unstableCutoff)
        {
            return SpectralShape.NaturalRolloff;
        }

        return SpectralShape.MasterLimited;
    }

    private static double PercentileSorted(List<double> sortedValues, double percentile)
    {
        if (sortedValues.Count == 0)
        {
            return 0;
        }

        var index = (int)Math.Ceiling(Math.Clamp(percentile, 0.0, 100.0) / 100.0 * sortedValues.Count) - 1;
        return sortedValues[Math.Clamp(index, 0, sortedValues.Count - 1)];
    }

    /// <summary>
    /// Computes the raw brickwall score with the fixed three-component weighted formula:
    /// 0.50 * normalized energy drop + 0.30 * normalized rolloff slope + 0.20 * flatness after cutoff.
    /// A gradual mastering rolloff (for example 15 kHz without a vertical wall) stays well below
    /// the threshold, while a lossy-codec style wall approaches 1.0. The caller applies the
    /// high-cutoff mastering-filter penalty separately.
    /// </summary>
    /// <param name="energyDropDb">Energy difference in dB between the bands before and after the cutoff.</param>
    /// <param name="rolloffSlopeDbPerKHz">Magnitude of the rolloff slope in dB per kHz.</param>
    /// <param name="flatnessAfterCutoff">
    /// 1 - min(variance of the post-cutoff energy / 50, 1). Flat, nearly silent energy after the
    /// cutoff yields values close to 1; a gradual decline yields lower values.
    /// </param>
    internal static double ComputeBrickwallScore(double energyDropDb, double rolloffSlopeDbPerKHz, double flatnessAfterCutoff)
    {
        var normalizedEnergyDrop = Math.Min(Math.Max(energyDropDb, 0) / 40.0, 1.0);
        var slopeRatio = Math.Min(Math.Abs(rolloffSlopeDbPerKHz) / 15.0, 1.0);
        var flatness = Math.Clamp(flatnessAfterCutoff, 0.0, 1.0);

        return (0.50 * normalizedEnergyDrop) + (0.30 * slopeRatio) + (0.20 * flatness);
    }

    private static (int SampleRate, int BitsPerSample) ReadAudioProperties(string audioFilePath, int fallbackSampleRate)
    {
        try
        {
            using var file = TagLib.File.Create(audioFilePath);
            var sampleRate = file.Properties.AudioSampleRate;
            return (
                sampleRate > 0 ? sampleRate : fallbackSampleRate,
                file.Properties.BitsPerSample);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Could not read audio properties for {AudioFilePath}; using {SampleRate} Hz", audioFilePath, fallbackSampleRate);
            return (fallbackSampleRate > 0 ? fallbackSampleRate : 44100, 0);
        }
    }

    private static List<double> BuildBandEdges(IReadOnlyList<double> configured, double nyquistHz)
    {
        var edges = configured
            .Where(edge => edge > 0 && edge < nyquistHz)
            .ToList();
        for (var frequency = 8000.0; frequency < nyquistHz; frequency += 500.0)
        {
            edges.Add(frequency);
        }

        edges.Add(nyquistHz);
        return edges
            .Distinct()
            .OrderBy(edge => edge)
            .ToList();
    }

    private static double[] PercentilePowerFromHistogram(
        int[] histogram,
        int binCount,
        int histogramBins,
        int frameCount,
        double percentile)
    {
        var result = new double[binCount];
        var clampedPercentile = Math.Clamp(percentile, 0.0, 100.0);
        var target = Math.Max(1, (int)Math.Ceiling(frameCount * clampedPercentile / 100.0));
        for (var bin = 0; bin < binCount; bin++)
        {
            var offset = bin * histogramBins;
            var cumulative = 0;
            var percentileDb = HistogramMinDb;
            for (var index = 0; index < histogramBins; index++)
            {
                cumulative += histogram[offset + index];
                if (cumulative >= target)
                {
                    percentileDb = HistogramMinDb + ((index + 0.5) * HistogramStepDb);
                    break;
                }
            }

            result[bin] = Math.Pow(10, percentileDb / 10.0);
        }

        return result;
    }

    private static double Percentile(List<double> values, double percentile)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        values.Sort();
        var index = (int)Math.Ceiling(Math.Clamp(percentile, 0.0, 100.0) / 100.0 * values.Count) - 1;
        return values[Math.Clamp(index, 0, values.Count - 1)];
    }

    private static bool ComputeBlockiness(double[] db, int fftSize, int sampleRate, double kneeHz)
    {
        var lowHz = Math.Max(BlockyRegionStartHz, kneeHz - BlockyRegionBeforeKneeHz);
        var highHz = kneeHz - BlockyRegionEndOffsetHz;
        if (highHz - lowHz < 1000.0)
        {
            return false;
        }

        var sampleCount = (int)Math.Floor((highHz - lowHz) / BlockyGridStepHz) + 1;
        if (sampleCount < BlockyMedianWindow)
        {
            return false;
        }

        var values = new double[sampleCount];
        for (var index = 0; index < sampleCount; index++)
        {
            values[index] = InterpolateAtFrequency(db, lowHz + (index * BlockyGridStepHz), fftSize, sampleRate);
        }

        var smoothed = MedianFilter(values, BlockyMedianWindow);
        var runs = 1;
        var previous = Math.Round(smoothed[0] / BlockyQuantizationDb) * BlockyQuantizationDb;
        for (var index = 1; index < smoothed.Length; index++)
        {
            var current = Math.Round(smoothed[index] / BlockyQuantizationDb) * BlockyQuantizationDb;
            if (Math.Abs(current - previous) > 0.1)
            {
                runs++;
                previous = current;
            }
        }

        return runs >= BlockyMinRuns;
    }

    private static double InterpolateAtFrequency(double[] db, double frequencyHz, int fftSize, int sampleRate)
    {
        var position = frequencyHz * fftSize / sampleRate;
        var lowBin = Math.Clamp((int)Math.Floor(position), 0, db.Length - 1);
        var highBin = Math.Clamp(lowBin + 1, 0, db.Length - 1);
        var fraction = position - Math.Floor(position);
        return db[lowBin] + ((db[highBin] - db[lowBin]) * fraction);
    }

    private static double[] MedianFilter(double[] values, int window)
    {
        var result = new double[values.Length];
        var half = window / 2;
        var scratch = new double[window];
        for (var index = 0; index < values.Length; index++)
        {
            var low = Math.Max(0, index - half);
            var high = Math.Min(values.Length - 1, index + half);
            var count = high - low + 1;
            Array.Copy(values, low, scratch, 0, count);
            Array.Sort(scratch, 0, count);
            result[index] = scratch[count / 2];
        }

        return result;
    }

    private static double[] ToDecibels(double[] power)
    {
        var db = new double[power.Length];
        for (var i = 0; i < power.Length; i++)
        {
            db[i] = 10 * Math.Log10(power[i] + 1e-20);
        }

        return db;
    }

    private static double[] MovingAverage(double[] values, int window)
    {
        var result = new double[values.Length];
        var half = window / 2;
        for (var i = 0; i < values.Length; i++)
        {
            var low = Math.Max(0, i - half);
            var high = Math.Min(values.Length - 1, i + half);
            double sum = 0;
            for (var j = low; j <= high; j++)
            {
                sum += values[j];
            }

            result[i] = sum / (high - low + 1);
        }

        return result;
    }

    private static int? FindDynamicCutoffBin(
        double[] db,
        int searchStartBin,
        int searchEndBin,
        double thresholdDb,
        int fftSize,
        int sampleRate)
    {
        var holdBins = Math.Max(1, (int)Math.Round(CutoffHoldHz * fftSize / sampleRate));
        var passbandBins = Math.Max(1, (int)Math.Round(PassbandHoldHz * fftSize / sampleRate));
        var aboveRun = 0;
        var belowRun = 0;
        var dropStartBin = -1;
        var seenPassband = false;

        for (var bin = searchStartBin; bin <= searchEndBin; bin++)
        {
            if (db[bin] >= thresholdDb)
            {
                if (seenPassband && belowRun > 0)
                {
                    belowRun = 0;
                    dropStartBin = -1;
                }

                aboveRun++;
                if (aboveRun >= passbandBins)
                {
                    seenPassband = true;
                }
            }
            else if (seenPassband)
            {
                if (belowRun == 0)
                {
                    dropStartBin = bin;
                }

                belowRun++;
                if (belowRun >= holdBins)
                {
                    return dropStartBin;
                }
            }
            else
            {
                aboveRun = 0;
            }
        }

        return null;
    }

    private static int? FindSteepestWallBin(
        double[] db,
        int searchStartBin,
        int searchEndBin,
        double passbandReferenceDb,
        int fftSize,
        int sampleRate,
        out double bestSlopeDbPerKHz)
    {
        var beforeBins = Math.Max(1, (int)Math.Round(WallSlopeBeforeHz * fftSize / sampleRate));
        var afterBins = Math.Max(1, (int)Math.Round(WallSlopeAfterHz * fftSize / sampleRate));
        bestSlopeDbPerKHz = 0;
        int? bestBin = null;

        for (var bin = searchStartBin + beforeBins; bin <= searchEndBin - afterBins; bin++)
        {
            var preLowBin = Math.Max(1, bin - beforeBins);
            var preHighBin = Math.Max(preLowBin + 1, bin - 1);
            var preDb = MeanLevelDb(db, preLowBin, preHighBin);
            if (preDb < passbandReferenceDb - WallPassbandToleranceDb)
            {
                continue;
            }

            var lowBin = bin - beforeBins;
            var highBin = bin + afterBins;
            if (highBin - lowBin < 8)
            {
                continue;
            }

            var slope = Math.Abs(LinearSlopeDbPerKHz(db, lowBin, highBin, fftSize, sampleRate));
            if (slope > bestSlopeDbPerKHz)
            {
                bestSlopeDbPerKHz = slope;
                bestBin = bin;
            }
        }

        return bestBin;
    }

    private static int? FindFirstBelowThreshold(double[] db, int lowBin, int highBin, double thresholdDb)
    {
        var start = Math.Max(0, lowBin);
        var end = Math.Min(db.Length - 1, highBin);
        for (var bin = start; bin <= end; bin++)
        {
            if (db[bin] < thresholdDb)
            {
                return bin;
            }
        }

        return null;
    }

    private static double MeanLevelDb(double[] db, int lowBin, int highBin)
    {
        double sum = 0;
        for (var bin = lowBin; bin <= highBin; bin++)
        {
            sum += db[bin];
        }

        return sum / (highBin - lowBin + 1);
    }

    private static double LinearSlopeDbPerKHz(double[] db, int lowBin, int highBin, int fftSize, int sampleRate)
    {
        double sumX = 0, sumY = 0, sumXy = 0, sumXx = 0;
        int count = highBin - lowBin + 1;
        for (var bin = lowBin; bin <= highBin; bin++)
        {
            var x = bin * sampleRate / (double)fftSize / 1000.0;
            var y = db[bin];
            sumX += x;
            sumY += y;
            sumXy += x * y;
            sumXx += x * x;
        }

        var denominator = (count * sumXx) - (sumX * sumX);
        if (Math.Abs(denominator) < 1e-12)
        {
            return 0;
        }

        return ((count * sumXy) - (sumX * sumY)) / denominator;
    }

    private static double MeanDecibels(double[] power, int lowBin, int highBin)
    {
        double sum = 0;
        for (var i = lowBin; i <= highBin; i++)
        {
            sum += power[i];
        }

        var average = sum / (highBin - lowBin + 1);
        return 10 * Math.Log10(average + 1e-20);
    }

    private static double ComputeFlatnessAfterCutoff(double[] db, int lowBin, int highBin)
    {
        double sum = 0;
        var count = highBin - lowBin + 1;
        for (var i = lowBin; i <= highBin; i++)
        {
            sum += db[i];
        }

        var mean = sum / count;
        double varianceSum = 0;
        for (var i = lowBin; i <= highBin; i++)
        {
            var difference = db[i] - mean;
            varianceSum += difference * difference;
        }

        var variance = varianceSum / count;
        return 1.0 - Math.Min(variance / 50.0, 1.0);
    }

    private static int FrequencyToBin(double frequencyHz, int fftSize, int sampleRate)
        => (int)Math.Round(frequencyHz * fftSize / sampleRate);

    private static int Odd(int value) => value % 2 == 0 ? value + 1 : value;
}
