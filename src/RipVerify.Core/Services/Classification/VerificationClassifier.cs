using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;

namespace RipVerify.Core.Services.Classification;

public sealed class VerificationClassifier : RipVerify.Core.Abstractions.IVerificationClassifier
{
    public static VerificationResult ClassifyStatic(VerificationResult partialResult, SpectrumAnalysis spectrum, OriginSignals origin)
    {
        return ClassifyInternal(partialResult, spectrum, origin);
    }

    public VerificationResult Classify(VerificationResult partialResult, SpectrumAnalysis spectrum, OriginSignals origin)
    {
        return ClassifyInternal(partialResult, spectrum, origin);
    }

    private static VerificationResult ClassifyInternal(VerificationResult partialResult, SpectrumAnalysis spectrum, OriginSignals origin)
    {
        var diagnostics = new List<string>(partialResult.Diagnostics ?? Array.Empty<string>());
        spectrum ??= SpectrumAnalysis.Empty;
        origin ??= OriginSignals.Empty;

        bool spectrumUnavailable = ReferenceEquals(spectrum, SpectrumAnalysis.Empty);
        if (spectrumUnavailable)
        {
            diagnostics.Add("Classifier_SpectrumUnavailable");
        }

        var hasCutoff = spectrum.NyquistCutoffHz > 0;
        var nyquistLimitHz = spectrum.NyquistLimitHz > 0
            ? spectrum.NyquistLimitHz
            : spectrum.SampleRateHz > 0
                ? spectrum.SampleRateHz / 2.0
                : 22050.0;
        bool highCutoffMasteringFilter = hasCutoff &&
                                         spectrum.NyquistCutoffHz > SpectrumThresholds.HighCutoffGuardHz &&
                                         spectrum.NyquistCutoffHz >= nyquistLimitHz - SpectrumThresholds.HighCutoffNyquistMarginHz;
        if (spectrum.IsBrickwallSuspected && highCutoffMasteringFilter)
        {
            diagnostics.Add("Classifier_HighCutoffMasteringFilter");
        }

        VerificationStatus finalStatus;
        AccurateRipStatus arStatus = partialResult.AccurateRipStatus;
        CtdbStatus ctdbStatus = partialResult.CtdbStatus;

        bool arVerified = arStatus == AccurateRipStatus.AccuratelyRipped && partialResult.ConfidenceScore > 0;
        bool ctdbVerified = ctdbStatus == CtdbStatus.AccuratelyRipped &&
                            (partialResult.CtdbConfidenceScore > 0 || partialResult.CtdbMatches > 0);
        bool databaseVerified = arVerified || ctdbVerified;
        bool dbPowerampAccurate = partialResult.DbPoweramp?.IsAccurate == true;
        bool ctdbConflict = arStatus == AccurateRipStatus.Inaccurate && ctdbVerified;
        bool tagConflict = dbPowerampAccurate &&
                           (arStatus == AccurateRipStatus.Inaccurate || ctdbStatus == CtdbStatus.Inaccurate);
        bool sourceKnown = arStatus != AccurateRipStatus.Unprocessable ||
                           ctdbStatus != CtdbStatus.Unprocessable ||
                           dbPowerampAccurate;
        bool sourceFailed = arStatus is AccurateRipStatus.NotFound or AccurateRipStatus.Inaccurate ||
                            ctdbStatus is CtdbStatus.NotFound or CtdbStatus.Inaccurate;
        bool logVerified = partialResult.Log?.AllTracksMatched == true;
        bool logVirtualDrive = partialResult.Log?.IsVirtualDrive == true;

        var isHiRes = spectrum.SampleRateHz > 44100 || spectrum.BitsPerSample > 16;
        var hasPlatformIsrc = origin.HasPlatformIsrc ||
                              !string.IsNullOrWhiteSpace(origin.PlatformIsrcExample);
        var hasStreamingEvidence = origin.HasStreamingOnlyTags ||
                                   !string.IsNullOrWhiteSpace(origin.DigitalDistributor);
        var trackShapes = spectrum.Tracks
            .Select(track => track.Shape)
            .Where(shape => shape.HasValue)
            .Select(shape => shape!.Value)
            .ToList();
        if (trackShapes.Count == 0 && spectrum.Shape.HasValue)
        {
            trackShapes.Add(spectrum.Shape.Value);
        }

        var brickwallTrackCount = trackShapes.Count(shape => shape == SpectralShape.Brickwall);
        var limitedTrackCount = trackShapes.Count(shape =>
            shape is SpectralShape.MasterLimited or SpectralShape.NaturalRolloff);
        var brickwallConsensus = trackShapes.Count > 0 && brickwallTrackCount * 2 > trackShapes.Count;
        var limitedConsensus = trackShapes.Count > 0 && limitedTrackCount * 2 > trackShapes.Count;
        var spectrumComplete = !hasCutoff ||
                               spectrum.NyquistCutoffHz >= 20000 ||
                               spectrum.NyquistCutoffHz >= nyquistLimitHz - 500 ||
                               (spectrum.MasteringFilterDetected && highCutoffMasteringFilter);
        var masterLimitedRange = hasCutoff &&
                                 spectrum.NyquistCutoffHz >= SpectrumThresholds.StreamingCutoffMinHz &&
                                 spectrum.NyquistCutoffHz <= SpectrumThresholds.StreamingCutoffMaxHz;
        var platformIsrcExtendedRange = hasPlatformIsrc &&
                                        limitedConsensus &&
                                        hasCutoff &&
                                        spectrum.NyquistCutoffHz >= SpectrumThresholds.PlatformIsrcExtendedCutoffMinHz &&
                                        spectrum.NyquistCutoffHz <= SpectrumThresholds.StreamingCutoffMaxHz;
        var platformMasterLimited = (masterLimitedRange && (hasPlatformIsrc || hasStreamingEvidence)) ||
                                    platformIsrcExtendedRange;
        var belowFakeLosslessCutoff = hasCutoff &&
                                      spectrum.NyquistCutoffHz < SpectrumThresholds.FakeLosslessCutoffHz;
        var frequencyGuard = highCutoffMasteringFilter;
        var codecBrickwallConsensus = brickwallConsensus &&
                                      !spectrum.MasteringFilterDetected;
        var verticalWallBelow15 = belowFakeLosslessCutoff && spectrum.IsBrickwallSuspected;
        var platformProtectedFromClassicLossy = hasPlatformIsrc && !brickwallConsensus;
        var classicLossy = !frequencyGuard &&
                           verticalWallBelow15 &&
                           !platformProtectedFromClassicLossy;
        var legacyBrickwallWithoutCutoff = !hasCutoff
            && spectrum.IsBrickwallSuspected
            && !databaseVerified
            && !dbPowerampAccurate
            && !logVerified;

        // Priority 1: no database produced usable information
        if (!sourceKnown)
        {
            diagnostics.Add("Classifier: unprocessable (status=Unprocessable)");
            finalStatus = VerificationStatus.Unprocessable;
        }
        // Spectrum unavailable: cannot confirm brickwall, fall back to database and log evidence
        else if (spectrumUnavailable)
        {
            if (ctdbConflict || tagConflict)
            {
                AddConflictDiagnostics(diagnostics, ctdbConflict, tagConflict);
                finalStatus = VerificationStatus.VerifiedWithWarnings;
            }
            else if (dbPowerampAccurate)
            {
                diagnostics.Add("Classifier: dBpoweramp tag accurate with unavailable spectrum (status=VerifiedCdRip)");
                finalStatus = VerificationStatus.VerifiedCdRip;
            }
            else if (databaseVerified)
            {
                diagnostics.Add(ctdbVerified && !arVerified
                    ? "Classifier: CTDB accurate with unavailable spectrum (status=VerifiedCdRip)"
                    : "Classifier: accurate rip with unavailable spectrum (status=VerifiedCdRip)");
                finalStatus = VerificationStatus.VerifiedCdRip;
            }
            else if (logVerified && logVirtualDrive)
            {
                diagnostics.Add("Classifier: log verified on virtual drive (status=UndeterminedLossless)");
                finalStatus = VerificationStatus.UndeterminedLossless;
            }
            else if (logVerified)
            {
                diagnostics.Add("Classifier: log CRC verified with unavailable spectrum (status=AuthenticRipWithLog)");
                finalStatus = VerificationStatus.AuthenticRipWithLog;
            }
            else if (sourceFailed)
            {
                diagnostics.Add("Classifier: undetermined due to unavailable spectrum (status=UndeterminedLossless)");
                finalStatus = VerificationStatus.UndeterminedLossless;
            }
            else
            {
                finalStatus = VerificationStatus.Unprocessable;
            }
        }
        // Legacy fallback: a suspected brickwall without a measured cutoff is still a transcode signal.
        else if (legacyBrickwallWithoutCutoff)
        {
            diagnostics.Add("Classifier: brickwall suspected without measured cutoff (status=FakeLossless)");
            finalStatus = VerificationStatus.FakeLossless;
        }
        // Priority 2: exclusive red condition (below 15 kHz with a vertical wall)
        else if (classicLossy)
        {
            diagnostics.Add("Classifier: cutoff below 15 kHz with vertical wall (status=FakeLossless)");
            finalStatus = VerificationStatus.FakeLossless;
        }
        // Priority 3: conflicting database evidence -> VerifiedWithWarnings
        else if (ctdbConflict || tagConflict)
        {
            AddConflictDiagnostics(diagnostics, ctdbConflict, tagConflict);
            finalStatus = VerificationStatus.VerifiedWithWarnings;
        }
        // Priority 4: dBpoweramp file tag confirmed and spectrum complete -> VerifiedCdRip
        else if (dbPowerampAccurate)
        {
            if (spectrumComplete)
            {
                diagnostics.Add("Classifier: dBpoweramp tag accurate (status=VerifiedCdRip)");
                finalStatus = VerificationStatus.VerifiedCdRip;
            }
            else
            {
                diagnostics.Add("Classifier: dBpoweramp tag accurate but spectrum is limited (status=VerifiedWithWarnings)");
                finalStatus = VerificationStatus.VerifiedWithWarnings;
            }
        }
        // Priority 5: AccurateRip or CTDB confirmed and spectrum complete -> VerifiedCdRip
        else if (databaseVerified)
        {
            if (spectrumComplete)
            {
                diagnostics.Add(ctdbVerified && !arVerified
                    ? "Classifier: CTDB accurate with complete spectrum (status=VerifiedCdRip)"
                    : "Classifier: accurate rip with complete spectrum (status=VerifiedCdRip)");
                finalStatus = VerificationStatus.VerifiedCdRip;
            }
            else
            {
                diagnostics.Add("Classifier: database accurate but spectrum is limited (status=VerifiedWithWarnings)");
                finalStatus = VerificationStatus.VerifiedWithWarnings;
            }
        }
        // Priority 6: matching EAC/dBpoweramp log and physical drive
        else if (logVerified && logVirtualDrive)
        {
            diagnostics.Add("Classifier: log verified on virtual drive (status=UndeterminedLossless)");
            finalStatus = VerificationStatus.UndeterminedLossless;
        }
        else if (logVerified)
        {
            diagnostics.Add("Classifier: log CRC verified (status=AuthenticRipWithLog)");
            finalStatus = VerificationStatus.AuthenticRipWithLog;
        }
        // Priority 7: most tracks show a codec brickwall and no database/log protects the album
        else if (codecBrickwallConsensus)
        {
            diagnostics.Add("Classifier: brickwall consensus without database/log evidence (status=FakeLossless)");
            finalStatus = VerificationStatus.FakeLossless;
        }
        // Priority 8: Hi-Res lossless without a database match -> platform lossless
        else if (isHiRes)
        {
            diagnostics.Add("Classifier: hi-res lossless without database match (status=LikelyStreaming)");
            finalStatus = VerificationStatus.LikelyStreaming;
        }
        // Priority 9: master-limited lossless with platform metadata
        else if (platformMasterLimited)
        {
            diagnostics.Add("Classifier: master-limited streaming lossless (status=LikelyStreaming)");
            finalStatus = VerificationStatus.LikelyStreaming;
        }
        // Priority 10: master-limited/natural rolloff without platform evidence
        else if (limitedConsensus)
        {
            diagnostics.Add("Classifier: master-limited/natural rolloff without platform evidence (status=UndeterminedLossless)");
            finalStatus = VerificationStatus.UndeterminedLossless;
        }
        // Priority 11: NotFound/Inaccurate without usable origin evidence
        else if (sourceFailed)
        {
            diagnostics.Add("Classifier: undetermined origin (status=UndeterminedLossless)");
            finalStatus = VerificationStatus.UndeterminedLossless;
        }
        else
        {
            finalStatus = VerificationStatus.Unprocessable;
        }

        if (frequencyGuard &&
            spectrum.IsBrickwallSuspected &&
            finalStatus != VerificationStatus.FakeLossless)
        {
            diagnostics.Add("Classifier: cutoff above 19.5 kHz prevents FakeLossless");
        }

        return partialResult with
        {
            Status = finalStatus,
            StatusIsPreliminary = false,
            Diagnostics = diagnostics,
            Spectrum = spectrum,
            Origin = origin,
            Evidence = EvidenceBuilder.Build(partialResult, spectrum, origin)
        };
    }

    private static void AddConflictDiagnostics(List<string> diagnostics, bool ctdbConflict, bool tagConflict)
    {
        if (ctdbConflict)
        {
            diagnostics.Add("Classifier_CtdbVerifiedWithArMismatch");
        }

        if (tagConflict)
        {
            diagnostics.Add("Classifier_DbPowerampAccurateWithArMismatch");
        }

        diagnostics.Add("Classifier: verified with warnings (status=VerifiedWithWarnings)");
    }
}
