using System.Globalization;
using RipVerify.Core.Models;

namespace RipVerify.Core.Services.Classification;

/// <summary>
/// Builds the transparent evidence list shown in the UI and reports. The final
/// verdict is still decided by <see cref="VerificationClassifier"/>; this type only
/// explains which signals were observed.
/// </summary>
public static class EvidenceBuilder
{
    private static readonly HashSet<string> LosslessExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flac", ".wav", ".ape", ".wv", ".aif", ".aiff", ".alac"
    };

    public static IReadOnlyList<EvidenceItem> Build(
        VerificationResult result,
        SpectrumAnalysis spectrum,
        OriginSignals origin)
    {
        ArgumentNullException.ThrowIfNull(result);
        spectrum ??= SpectrumAnalysis.Empty;
        origin ??= OriginSignals.Empty;

        var items = new List<EvidenceItem>();
        AddContainerEvidence(items, spectrum);
        AddDatabaseEvidence(items, result);
        AddLogEvidence(items, result.Log ?? RipLogVerification.Empty);
        AddCueOriginEvidence(items, result.CueOrigin);
        AddOriginEvidence(items, origin);
        AddSpectrumEvidence(items, spectrum);
        return items;
    }

    private static void AddContainerEvidence(List<EvidenceItem> items, SpectrumAnalysis spectrum)
    {
        var extensions = spectrum.Tracks
            .Select(track => Path.GetExtension(track.FilePath))
            .Where(extension => !string.IsNullOrWhiteSpace(extension))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (extensions.Count > 0)
        {
            var lossless = extensions.All(LosslessExtensions.Contains);
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.Container,
                Strength = EvidenceStrength.Contextual,
                Direction = lossless ? EvidenceDirection.SupportsLossless : EvidenceDirection.Neutral,
                Code = "Evidence_Container",
                Detail = string.Join(
                    ", ",
                    extensions.Select(extension => extension.TrimStart('.').ToUpperInvariant()))
            });
            return;
        }

        if (spectrum.SampleRateHz > 0)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.Container,
                Strength = EvidenceStrength.Contextual,
                Direction = EvidenceDirection.SupportsLossless,
                Code = "Evidence_PcmFormat",
                Detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:0.#} kHz / {1}-bit",
                    spectrum.SampleRateHz / 1000.0,
                    spectrum.BitsPerSample)
            });
        }
    }

    private static void AddDatabaseEvidence(List<EvidenceItem> items, VerificationResult result)
    {
        var arStatus = result.AccurateRipStatus;
        var ctdbStatus = result.CtdbStatus;
        var arUnavailable = arStatus == AccurateRipStatus.Unprocessable;
        var ctdbUnavailable = ctdbStatus == CtdbStatus.Unprocessable;

        if (arUnavailable && ctdbUnavailable)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.AccurateRip,
                Strength = EvidenceStrength.Contextual,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_DatabaseUnavailable"
            });
        }

        if (!arUnavailable)
        {
            items.Add(arStatus switch
            {
                AccurateRipStatus.AccuratelyRipped => new EvidenceItem
                {
                    Kind = EvidenceKind.AccurateRip,
                    Strength = result.ConfidenceScore > 0 ? EvidenceStrength.Strong : EvidenceStrength.Moderate,
                    Direction = EvidenceDirection.SupportsLossless,
                    Code = "Evidence_AccurateRipVerified",
                    Detail = result.ConfidenceScore > 0
                        ? result.ConfidenceScore.ToString(CultureInfo.InvariantCulture)
                        : null
                },
                AccurateRipStatus.NotFound => new EvidenceItem
                {
                    Kind = EvidenceKind.AccurateRip,
                    Strength = EvidenceStrength.Contextual,
                    Direction = EvidenceDirection.Neutral,
                    Code = "Evidence_AccurateRipNotFound"
                },
                _ => new EvidenceItem
                {
                    Kind = EvidenceKind.AccurateRip,
                    Strength = EvidenceStrength.Moderate,
                    Direction = EvidenceDirection.Neutral,
                    Code = "Evidence_AccurateRipInaccurate"
                }
            });
        }

        if (!ctdbUnavailable)
        {
            items.Add(ctdbStatus switch
            {
                CtdbStatus.AccuratelyRipped => new EvidenceItem
                {
                    Kind = EvidenceKind.Ctdb,
                    Strength = result.CtdbConfidenceScore > 0 || result.CtdbMatches > 0
                        ? EvidenceStrength.Strong
                        : EvidenceStrength.Moderate,
                    Direction = EvidenceDirection.SupportsLossless,
                    Code = "Evidence_CtdbVerified",
                    Detail = result.CtdbMatches > 0
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}/{1}",
                            result.CtdbMatches,
                            result.CtdbMatches + result.CtdbMismatches)
                        : result.CtdbConfidenceScore.ToString(CultureInfo.InvariantCulture)
                },
                CtdbStatus.NotFound => new EvidenceItem
                {
                    Kind = EvidenceKind.Ctdb,
                    Strength = EvidenceStrength.Contextual,
                    Direction = EvidenceDirection.Neutral,
                    Code = "Evidence_CtdbNotFound"
                },
                _ => new EvidenceItem
                {
                    Kind = EvidenceKind.Ctdb,
                    Strength = EvidenceStrength.Moderate,
                    Direction = EvidenceDirection.Neutral,
                    Code = "Evidence_CtdbInaccurate"
                }
            });
        }

        if (result.DbPoweramp?.IsAccurate == true)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.DbPoweramp,
                Strength = EvidenceStrength.Strong,
                Direction = EvidenceDirection.SupportsLossless,
                Code = "Evidence_DbPowerampAccurate"
            });
        }
        else if (!string.IsNullOrWhiteSpace(result.DbPoweramp?.AccurateRipResult))
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.DbPoweramp,
                Strength = EvidenceStrength.Moderate,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_DbPowerampResult",
                Detail = result.DbPoweramp!.AccurateRipResult
            });
        }
    }

    private static void AddLogEvidence(List<EvidenceItem> items, RipLogVerification log)
    {
        if (!log.HasLog)
        {
            return;
        }

        if (log.AllTracksMatched)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.RipLog,
                Strength = EvidenceStrength.Strong,
                Direction = EvidenceDirection.SupportsLossless,
                Code = "Evidence_LogVerified",
                Detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}/{1}",
                    log.MatchedTracks,
                    log.ComparedTracks)
            });
        }
        else if (log.MismatchedTrackNumbers.Count > 0)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.RipLog,
                Strength = EvidenceStrength.Moderate,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_LogMismatch",
                Detail = log.MismatchedTrackNumbers.Count.ToString(CultureInfo.InvariantCulture)
            });
        }
        else if (log.ComparedTracks == 0)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.RipLog,
                Strength = EvidenceStrength.Weak,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_LogNoCrc"
            });
        }

        if (log.IsVirtualDrive)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.RipLog,
                Strength = EvidenceStrength.Contextual,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_LogVirtualDrive"
            });
        }
    }

    private static void AddCueOriginEvidence(List<EvidenceItem> items, CueOrigin cueOrigin)
    {
        items.Add(cueOrigin == CueOrigin.Original
            ? new EvidenceItem
            {
                Kind = EvidenceKind.CueOrigin,
                Strength = EvidenceStrength.Contextual,
                Direction = EvidenceDirection.SupportsLossless,
                Code = "Evidence_CueOriginOriginal"
            }
            : new EvidenceItem
            {
                Kind = EvidenceKind.CueOrigin,
                Strength = EvidenceStrength.Contextual,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_CueOriginGenerated",
                Detail = cueOrigin.ToString()
            });
    }

    private static void AddOriginEvidence(List<EvidenceItem> items, OriginSignals origin)
    {
        if (origin.HasPlatformIsrc || !string.IsNullOrWhiteSpace(origin.PlatformIsrcExample))
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.Isrc,
                Strength = EvidenceStrength.Weak,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_IsrcPlatform",
                Detail = origin.PlatformIsrcExample
            });
        }

        if (!string.IsNullOrWhiteSpace(origin.DigitalDistributor))
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.StreamingMetadata,
                Strength = EvidenceStrength.Contextual,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_Distributor",
                Detail = origin.DigitalDistributor
            });
        }

        if (origin.HasStreamingOnlyTags)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.StreamingMetadata,
                Strength = EvidenceStrength.Weak,
                Direction = EvidenceDirection.SuggestsLossy,
                Code = "Evidence_StreamingTags"
            });
        }
        else if (string.IsNullOrWhiteSpace(origin.DigitalDistributor) &&
                 origin.StreamingConfidence >= 0.5)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.StreamingMetadata,
                Strength = EvidenceStrength.Weak,
                Direction = EvidenceDirection.SuggestsLossy,
                Code = "Evidence_StreamingConfidence",
                Detail = origin.StreamingConfidence.ToString("0.00", CultureInfo.InvariantCulture)
            });
        }
    }

    private static void AddSpectrumEvidence(List<EvidenceItem> items, SpectrumAnalysis spectrum)
    {
        var hasCutoff = spectrum.NyquistCutoffHz > 0;
        var hasData = hasCutoff || spectrum.BandEnergyDb.Count > 0 || spectrum.Tracks.Count > 0;
        if (!hasData)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumAvailability,
                Strength = EvidenceStrength.Contextual,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_SpectrumUnavailable"
            });
            return;
        }

        if (hasCutoff)
        {
            var cutoffKhz = spectrum.NyquistCutoffHz / 1000.0;
            var detail = cutoffKhz.ToString("0.0", CultureInfo.InvariantCulture);
            if (spectrum.NyquistCutoffHz < SpectrumThresholds.FakeLosslessCutoffHz)
            {
                items.Add(new EvidenceItem
                {
                    Kind = EvidenceKind.SpectrumCutoff,
                    Strength = EvidenceStrength.Strong,
                    Direction = EvidenceDirection.SuggestsLossy,
                    Code = "Evidence_CutoffBelow15",
                    Detail = detail
                });
            }
            else if (spectrum.NyquistCutoffHz < SpectrumThresholds.HighCutoffGuardHz)
            {
                items.Add(new EvidenceItem
                {
                    Kind = EvidenceKind.SpectrumCutoff,
                    Strength = EvidenceStrength.Moderate,
                    Direction = EvidenceDirection.SuggestsLossy,
                    Code = "Evidence_CutoffLimited",
                    Detail = detail
                });
            }
            else
            {
                items.Add(new EvidenceItem
                {
                    Kind = EvidenceKind.SpectrumCutoff,
                    Strength = EvidenceStrength.Strong,
                    Direction = EvidenceDirection.SupportsLossless,
                    Code = "Evidence_CutoffFull",
                    Detail = detail
                });
            }
        }

        var shape = spectrum.Shape;
        if (shape == SpectralShape.Brickwall)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumShape,
                Strength = EvidenceStrength.Strong,
                Direction = EvidenceDirection.SuggestsLossy,
                Code = "Evidence_SpectrumBrickwall"
            });
        }
        else if (shape == SpectralShape.MasterLimited)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumShape,
                Strength = EvidenceStrength.Moderate,
                Direction = EvidenceDirection.SuggestsLossy,
                Code = "Evidence_SpectrumMasterLimited"
            });
        }
        else if (shape == SpectralShape.NaturalRolloff)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumShape,
                Strength = EvidenceStrength.Weak,
                Direction = EvidenceDirection.Neutral,
                Code = "Evidence_SpectrumNaturalRolloff"
            });
        }
        else if (shape == SpectralShape.FullSpectrum)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumShape,
                Strength = EvidenceStrength.Strong,
                Direction = EvidenceDirection.SupportsLossless,
                Code = "Evidence_SpectrumFull"
            });
        }
        else if (spectrum.IsBrickwallSuspected)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumShape,
                Strength = EvidenceStrength.Weak,
                Direction = EvidenceDirection.SuggestsLossy,
                Code = "Evidence_SpectrumBrickwallSuspected"
            });
        }

        if (spectrum.WallSlopeDbPerKHz >= SpectrumThresholds.BrickwallWallSlopeDbPerKHz)
        {
            const double strongWallSlopeDbPerKHz = 40.0;
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumWall,
                Strength = spectrum.WallSlopeDbPerKHz >= strongWallSlopeDbPerKHz
                    ? EvidenceStrength.Strong
                    : EvidenceStrength.Moderate,
                Direction = EvidenceDirection.SuggestsLossy,
                Code = "Evidence_SpectrumWall",
                Detail = spectrum.WallSlopeDbPerKHz.ToString("0.0", CultureInfo.InvariantCulture)
            });
        }

        var trackShapes = spectrum.Tracks
            .Select(track => track.Shape)
            .Where(trackShape => trackShape.HasValue)
            .Select(trackShape => trackShape!.Value)
            .ToList();
        if (trackShapes.Count == 0 && spectrum.Shape.HasValue)
        {
            trackShapes.Add(spectrum.Shape.Value);
        }

        if (trackShapes.Count > 0)
        {
            var brickwallCount = trackShapes.Count(trackShape => trackShape == SpectralShape.Brickwall);
            var limitedCount = trackShapes.Count(trackShape =>
                trackShape is SpectralShape.MasterLimited or SpectralShape.NaturalRolloff);
            var detail = string.Format(
                CultureInfo.InvariantCulture,
                "{0}/{1}",
                brickwallCount > limitedCount ? brickwallCount : limitedCount,
                trackShapes.Count);

            if (brickwallCount * 2 > trackShapes.Count)
            {
                items.Add(new EvidenceItem
                {
                    Kind = EvidenceKind.SpectrumConsensus,
                    Strength = EvidenceStrength.Strong,
                    Direction = EvidenceDirection.SuggestsLossy,
                    Code = "Evidence_SpectrumConsensusBrickwall",
                    Detail = detail
                });
            }
            else if (limitedCount * 2 > trackShapes.Count)
            {
                items.Add(new EvidenceItem
                {
                    Kind = EvidenceKind.SpectrumConsensus,
                    Strength = EvidenceStrength.Moderate,
                    Direction = EvidenceDirection.SuggestsLossy,
                    Code = "Evidence_SpectrumConsensusLimited",
                    Detail = detail
                });
            }
        }

        if (spectrum.IsBlockySpectrum)
        {
            items.Add(new EvidenceItem
            {
                Kind = EvidenceKind.SpectrumShape,
                Strength = EvidenceStrength.Moderate,
                Direction = EvidenceDirection.SuggestsLossy,
                Code = "Evidence_SpectrumBlocky"
            });
        }
    }
}
