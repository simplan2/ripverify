# Calibration Corpus

## Purpose
Document the manual calibration procedure for the brickwall detection threshold used by `FftSpectrumAnalyzer`, including the per-track aggregation and the explicit `BrickwallScore` formula.

## Status
- **State:** Provisional, with real validation cases (Salserin, José José, Alex Bueno, Luno James, Zar)
- **Default BrickwallThreshold:** 0.65 (in `SpectrumAnalysisOptions`)
- **Default EnergyPercentile:** 50 (was 95; see cutoff detection below)
- **Action required:** Collect a larger real corpus before publishing
- **Last review:** 2026-11-14
- **Recalibration pending:** yes. Required missing files include more physical CDs with natural mastering rolloff and confirmed lossy transcodes of the same material.

## Manifest schema
Location: `tools/calibration-corpus/manifest.json`

```json
{
  "OriginCategories": [
    "cd",
    "cd-natural-rolloff",
    "streaming",
    "vinyl",
    "transcode",
    "unknown"
  ],
  "Entries": [
    {
      "FilePath": "audio/cd_verified_01.flac",
      "ExpectedOrigin": "cd",
      "ObservedBrickwallScore": 0.12,
      "ObservedNyquistCutoffHz": 22050,
      "ObservedRolloffSlopeDbPerKHz": 0.4,
      "ObservedSpectralFlatness": 0.2,
      "ObservedShape": "FullSpectrum",
      "ObservedWallSlopeDbPerKHz": 6.0,
      "ObservedTransitionWidthHz": null,
      "ObservedCutoffIqrHz": 1200.0,
      "ObservedCutoffPercentileSpread": 1800.0,
      "ObservedAboveCutoffLevelDb": null,
      "Notes": "Verified with AccurateRip",
      "TaggedAt": "2026-10-30T00:00:00Z"
    }
  ],
  "CalibratedBrickwallThreshold": 0.65,
  "LastCalibratedAt": "2026-10-30T00:00:00Z"
}
```

### ExpectedOrigin values

| Value | Meaning | Counts as transcode |
|-------|---------|---------------------|
| `cd` | Physical CD verified in AccurateRip, full spectrum. | No |
| `cd-natural-rolloff` | Physical CD with natural mastering filter: gradual rolloff (typically 15-16 kHz, without a vertical wall). Must NOT be flagged as transcode. | No |
| `streaming` | Lossless from a platform (Qobuz/Tidal), full spectrum. | No |
| `vinyl` | Vinyl rip, natural gradual rolloff. | No |
| `transcode` | Lossy source (MP3/AAC) re-encoded to FLAC, vertical brickwall. | Yes |
| `unknown` | Not tagged; excluded from calibration. | N/A (excluded) |

Unknown or invalid categories are logged as `Calibration_UnknownOriginCategory` and excluded from the calculation without deleting the entry from the manifest.

### Canonical case: Salsa Kids - Serie Millennium 21, Disc 1
This physical CD has some tracks with full spectrum up to 22 kHz and other tracks with a gradual mastering rolloff around 15-16 kHz and no vertical wall. It is therefore tagged `cd-natural-rolloff`. Tagging it as `transcode` would create a false-positive reference and skew the calibrator. The analyzer must aggregate the whole album (worst track) instead of analyzing a single track, otherwise the gradual tracks are hidden behind the full-spectrum track.

Real measurement (2026-11-02, 11 tracks, CTDB bit-perfect virtual-drive rip): per-track analysis found cutoffs in tracks 1, 3, 9, 10 and 11; tracks 2, 4, 5, 6, 7 and 8 are full spectrum at 22050 Hz. Before the slope measurement fix the aggregate score was `0.455`, which was too high for a natural rolloff. After measuring the average rolloff over 3 kHz on each side of the knee, the final aggregate is:

- `nyquistCutoffHz = 15089` (track 11, `A Cada Momento`, the lowest cutoff)
- `brickwallScore = 0.285` (maximum across tracks; the maximum belongs to track 9, `Nena`, at 15256 Hz)
- `rolloffSlopeDbPerKHz = 5.58`, `spectralFlatness = 0`
- `worstTrackFilePath = ...\11 Salsa Kids - A Cada Momento.wav`

The album remains `VerifiedCdRip` because `isBrickwallSuspected` is false and CTDB matches 11/11 tracks. The JSON intentionally reports the maximum score together with the track that produced the minimum cutoff so the lowest Nyquist value can always be traced back to a specific file.

### Tagging procedure
1. Decode each candidate file and run `FftSpectrumAnalyzer.AnalyzeAlbumAsync` (or `AnalyzeAsync` for a single track).
2. Record `nyquistCutoffHz`, `brickwallScore`, `rolloffSlopeDbPerKHz`, `spectralFlatness`, `shape`, `wallSlopeDbPerKHz`, `transitionWidthHz`, `cutoffIqrHz`, `cutoffPercentileSpread` and `aboveCutoffLevelDb` (for multi-track albums, record the worst track values).
3. Assign `ExpectedOrigin` using the table above. When a physical CD shows a gradual rolloff without a vertical wall, use `cd-natural-rolloff`. A full-spectrum entry must use `ObservedShape: "FullSpectrum"` so it is excluded from rolloff/shape calibration.
4. Run the calibration tests. `BrickwallCalibrator.CalibrateWithMetrics` returns `FalsePositivesCount`, `FalseNegativesCount` and `F1Score`; a threshold is accepted only when `FalsePositivesCount == 0`.
5. Update `SpectrumAnalysisOptions.BrickwallThreshold` only with an accepted threshold and document the date here.

## BrickwallScore formula (fixed structure)
`FftSpectrumAnalyzer.ComputeBrickwallScore` uses exactly three weighted components:

```text
BrickwallScore = 0.50 * EnergyDropDb_normalized
               + 0.30 * SlopeRatio
               + 0.20 * FlatnessAfterCutoff
```

- `EnergyDropDb_normalized = min(max(EnergyDropDb, 0) / 40, 1)`
- `SlopeRatio = min(abs(RolloffSlopeDbPerKHz) / 15, 1)`
- `FlatnessAfterCutoff = 1 - min(variance_of_post_cutoff_energy_db / 50, 1)`

Interpretation:
- A typical MP3 brickwall has a 30-60 dB drop, a steep transition and flat near-silent energy after the cutoff, producing a score above 0.85.
- A natural mastering rolloff has a 5-15 dB drop, a gradual slope and non-flat post-cutoff energy, producing a score below 0.40.
- The weights and the three-component structure must not change during calibration; only the provisional threshold (0.65) is expected to change.

Cutoff detection uses a peak-relative threshold instead of an absolute noise floor:
1. Build the per-bin `EnergyPercentile` spectrum (default 50) and smooth it with a 300 Hz moving average. The median was chosen because the 95th percentile is dominated by transient frames and masks a real high-frequency wall, as observed in the José José MP3 corpus.
2. Measure the music peak from 1 kHz up to Nyquist-500 Hz.
3. Find the onset as the first sustained 500 Hz drop to peak-10 dB after 8 kHz.
4. Find the steepest wall using a 500 Hz-before/500 Hz-after window, gated by the 6-12 kHz passband reference minus 50 dB.
5. If the wall slope is at least 12 dB/kHz, refine the cutoff to the first bin below peak-35 dB within 500 Hz of the wall; otherwise keep the onset. This ignores a low noise cloud above a real 15-16 kHz cutoff while preserving gradual mastering rolloffs. If neither onset nor wall is found, the material is treated as full spectrum: cutoff = Nyquist and score = 0.

The energy drop compares the 1 kHz-200 Hz band before the cutoff with the 1 kHz-2 kHz band after it, and flatness is measured from 2 kHz after the cutoff up to Nyquist-200 Hz. The reported `RolloffSlopeDbPerKHz` is measured over 3 kHz on each side of the knee: a narrow "steepest local slope" overstates gentle 1990s mastering rolloffs, while the wide-window average still saturates for a near-vertical lossy-codec wall.

## Spectral shape classification
`SpectrumAnalysis.Shape` and `SpectrumTrackAnalysis.Shape` are nullable; `null` means legacy or unavailable data.

- `FullSpectrum`: no knee, or the cutoff is within 500 Hz of Nyquist.
- `Brickwall`: steep wall (>= 24 dB/kHz) and above-cutoff level <= -35 dB, with the cutoff at least 1 kHz below Nyquist. Transition width and blockiness are not required: a codec wall can show a wide f6-to-f30 transition when the source rolls off before the cutoff. A high-cutoff wall also qualifies when cutoff >= 20 kHz, wall slope >= 13 dB/kHz and above-cutoff level <= -35 dB.
- `NaturalRolloff`: wide transition (>= 1500 Hz), above-cutoff level > -30 dB, or unstable cutoff (IQR or 95th-minus-50th spread >= 500 Hz), evaluated only after the Brickwall test.
- `MasterLimited`: remaining limited spectra that do not meet the natural-rolloff criteria.

Album shape is the majority shape across tracks when more than 50% agree.

Classifier consequences:
- More than 50% `Brickwall` tracks without database/log evidence and without a detected mastering filter -> `FakeLossless`.
- Any cutoff below 15 kHz with a suspected wall -> `FakeLossless`, even with database/log evidence, unless the album has platform ISRC and no Brickwall consensus.
- More than 50% `MasterLimited`/`NaturalRolloff` tracks without platform evidence -> `UndeterminedLossless` (orange), displayed as “Lossless de Origen Desconocido (Máster Limitado / Rolloff Natural)”.
- Platform ISRC plus limited consensus is `LikelyStreaming` (yellow) down to 14 kHz, but ISRC does not protect an album when most tracks show a codec Brickwall.
- The high-cutoff guard applies only when the cutoff is both above 19.5 kHz and within 2.5 kHz of Nyquist. A 48 kHz source with a 19.9 kHz codec wall is therefore not hidden as a 44.1 kHz mastering filter.

## Per-track aggregation
`ISpectrumAnalyzer.AnalyzeAlbumAsync` analyzes every track and aggregates the worst case:
- `BrickwallScore` = maximum across tracks (the most suspicious track is never hidden).
- `NyquistCutoffHz` = minimum across tracks.
- `RolloffSlopeDbPerKHz` and `SpectralFlatness` = values from the track with the lowest cutoff (highest score on ties).
- `BandEnergyDb` = per-band average across tracks.
- `IsBrickwallSuspected` = true when any track is suspected.
- `WorstTrackFilePath` = path of the track with the lowest cutoff, so the reported Nyquist value can always be traced back to a specific track; `null` for a single-track analysis or `SpectrumAnalysis.Empty`.
- A corrupt or unreadable track is logged and skipped; the remaining tracks are still analyzed. If all tracks fail, the result is `SpectrumAnalysis.Empty` with a warning.

## Current validation cases (2026-11-15)

| Corpus | Expected | Observed |
|--------|----------|----------|
| Salserin - Orquesta Salserin [1993-WAV] | Orange (`UndeterminedLossless`) | 10/11 tracks `NaturalRolloff`, cutoff 17.0–17.2 kHz, no ISRC |
| José José - El Príncipe de la Canción, CD1 (MP3) | Red (`FakeLossless`) | `01` and `03` both `Brickwall` at 20.5 kHz; track 12 has a 9.97 kHz wall |
| José José - El Príncipe de la Canción, CD1 (WAV) | Red (`FakeLossless`) | Track 12 cutoff 9.6 kHz with a vertical wall; track 03 high-cutoff wall |
| Alex Bueno - Los Años Dorados | Red (`FakeLossless`) | 12/12 `Brickwall` (wall 34.7–63.0 dB/kHz), platform ISRC; track 11 cutoff 14.4 kHz |
| Luno James - Chapter33 | Red (`FakeLossless`) | 5/5 `Brickwall` (wall 34.5–78.7 dB/kHz), platform ISRC; cutoff 17.4–18.2 kHz |
| Zar - Por Favor (1997), WAV | Red (`FakeLossless`) | 3/4 tracks `Brickwall`; track 01 cutoff 15.7 kHz, wall 28.7 dB/kHz |
| Zar - Por Favor (1997), MP3 | Red (`FakeLossless`) | 4/4 tracks `Brickwall`; 48 kHz tracks at 19.9 kHz are not treated as mastering filters |

The MP3 decoder is required for the José José case. The bundled FFmpeg build must include `mp3` demuxer, `mp3`/`mp3float` decoders and the `mpegaudio` parser.

## Procedure (real corpus)
1. Collect ~20 files: >=5 verified CDs (AccurateRip), >=5 `cd-natural-rolloff`, >=5 Qobuz/Tidal, >=5 known transcodes, >=5 vinyl/analog.
2. Tag each entry in the manifest with `ExpectedOrigin` and the observed metrics.
3. Run calibration (tests or tool). Accept only a threshold with zero false positives.
4. Update `SpectrumAnalysisOptions.BrickwallThreshold` and document the date.
5. Mark calibration tests with `[Trait("Category","Calibration")]` to exclude them in CI without a corpus.

## Last calibrated
Not yet calibrated with real corpus. `BrickwallThreshold` remains **0.65 provisional** (updated 2026-11-02). The structure of the formula is final; only the threshold and, if strictly required by the real corpus, the weights may be adjusted later with a documented date.
