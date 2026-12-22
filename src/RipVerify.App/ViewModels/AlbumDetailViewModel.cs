using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RipVerify.App.Converters;
using RipVerify.App.Styles;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using RipVerify.Core.Services;
using RipVerify.Infrastructure.Cue;
using Serilog;

namespace RipVerify.App.ViewModels;

public partial class AlbumDetailViewModel : ViewModelBase
{
    private readonly ICueToolsRunner _cueToolsRunner;
    private readonly ISettingsService _settingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IVerificationPreflightService _preflightService;
    private IReadOnlyList<VerificationPreflightIssue> _preflightIssues =
        Array.Empty<VerificationPreflightIssue>();
    private readonly object _verificationSync = new();
    private CancellationTokenSource? _verificationCts;
    private Task? _verificationTask;
    private bool _suppressDetailRefresh;
    private bool _coverImageInitialized;
    private byte[]? _coverArtBytes;
    private string? _coverArtSourcePath;
    private string _extraTextBase = string.Empty;
    private static readonly char[] LineSeparators = ['\r', '\n'];

    [ObservableProperty] private AlbumMetadata? _album;
    [ObservableProperty] private CueSheet? _cueSheet;
    [ObservableProperty] private VerificationResult? _result;

    [ObservableProperty] private string _titleText = string.Empty;
    [ObservableProperty] private string _subtitleText = string.Empty;
    [ObservableProperty] private IImage? _coverImage;
    [ObservableProperty] private bool _hasCoverImage;
    [ObservableProperty] private string _coverToolTipText = string.Empty;
    [ObservableProperty] private string _trackCountText = string.Empty;
    [ObservableProperty] private bool _hasHeaderSummary;
    [ObservableProperty] private string _headerSummaryText = string.Empty;
    [ObservableProperty] private string _headerSummaryPrefixText = string.Empty;
    [ObservableProperty] private bool _hasHeaderSummaryPrefix;
    [ObservableProperty] private IBrush _headerSummaryBrush = Brushes.Transparent;
    [ObservableProperty] private IBrush _headerSummaryPrefixBrush = Brushes.Transparent;
    [ObservableProperty] private bool _hasResultBanner;
    [ObservableProperty] private bool _hasWarnings;
    [ObservableProperty] private IReadOnlyList<string> _warnings = Array.Empty<string>();

    [ObservableProperty] private string _cueToolsCardTitle = string.Empty;
    [ObservableProperty] private string _tracksCardTitle = string.Empty;
    [ObservableProperty] private string _diagnosticsTitle = string.Empty;
    [ObservableProperty] private string _accurateRipMatchesSummaryText = string.Empty;
    [ObservableProperty] private string _accurateRipConfidenceSummaryText = string.Empty;
    [ObservableProperty] private string _accurateRipIdSecondaryText = string.Empty;
    [ObservableProperty] private string _ctdbMatchesSummaryText = string.Empty;
    [ObservableProperty] private string _ctdbConfidenceSummaryText = string.Empty;
    [ObservableProperty] private string _ctdbTocIdSecondaryText = string.Empty;
    [ObservableProperty] private string _cueDiscCardLabel = string.Empty;
    [ObservableProperty] private string _ctdbDiscIdSecondaryText = string.Empty;
    [ObservableProperty] private string _discCrcSecondaryText = string.Empty;
    [ObservableProperty] private string _statusLabelText = string.Empty;
    [ObservableProperty] private string _tracksLabelText = string.Empty;
    [ObservableProperty] private string _confidenceLabelText = string.Empty;
    [ObservableProperty] private string _originLabelText = string.Empty;
    [ObservableProperty] private string _crc32LabelText = string.Empty;
    [ObservableProperty] private string _withoutNullLabelText = string.Empty;
    [ObservableProperty] private string _noDataValueText = string.Empty;
    [ObservableProperty] private string _accurateRipMatchesValueText = string.Empty;
    [ObservableProperty] private string _accurateRipConfidenceValueText = string.Empty;
    [ObservableProperty] private string _accurateRipIdValueText = string.Empty;
    [ObservableProperty] private string _ctdbMatchesValueText = string.Empty;
    [ObservableProperty] private string _ctdbConfidenceValueText = string.Empty;
    [ObservableProperty] private string _ctdbIdValueText = string.Empty;
    [ObservableProperty] private string _accurateRipCardToolTipText = string.Empty;
    [ObservableProperty] private string _ctdbCardToolTipText = string.Empty;
    [ObservableProperty] private string _cueOriginCardValueText = string.Empty;
    [ObservableProperty] private string _discCrcValueText = string.Empty;
    [ObservableProperty] private string _discCrcWithoutNullValueText = string.Empty;
    [ObservableProperty] private string _discLogCrcValueText = string.Empty;
    [ObservableProperty] private string _logCrcSummaryValueText = string.Empty;
    [ObservableProperty] private string _logCrcDetailToolTipText = string.Empty;

    [ObservableProperty] private AccurateRipStatus _accurateRipStatusValue = AccurateRipStatus.Unprocessable;
    [ObservableProperty] private CtdbStatus _ctdbStatusValue = CtdbStatus.Unprocessable;
    [ObservableProperty] private AccurateRipStatus _overallStatusValue = AccurateRipStatus.Unprocessable;
    [ObservableProperty] private string _accurateRipStatusDisplay = string.Empty;
    [ObservableProperty] private string _ctdbStatusDisplay = string.Empty;
    [ObservableProperty] private string _overallStatusDisplay = string.Empty;

    [ObservableProperty] private string _accurateRipLabel = string.Empty;
    [ObservableProperty] private string _ctdbLabel = string.Empty;

    [ObservableProperty] private string _confidenceText = string.Empty;
    [ObservableProperty] private string _confidenceValueText = string.Empty;
    [ObservableProperty] private string _ctdbDetailText = string.Empty;
    [ObservableProperty] private string _driveOffsetText = string.Empty;
    [ObservableProperty] private string _driveOffsetValueText = string.Empty;
    [ObservableProperty] private string _ctdbParityText = string.Empty;
    [ObservableProperty] private string _ctdbParityValueText = string.Empty;

    [ObservableProperty] private string _cueOriginText = string.Empty;
    [ObservableProperty] private string _cueOriginValueText = string.Empty;
    [ObservableProperty] private bool _hasCueOriginWarning;
    [ObservableProperty] private string _cueOriginWarningText = string.Empty;
    [ObservableProperty] private bool _hasDbPowerampVerified;
    [ObservableProperty] private string _dbPowerampText = string.Empty;

    [ObservableProperty] private IReadOnlyList<string> _cueWarnings = Array.Empty<string>();
    [ObservableProperty] private IReadOnlyList<string> _displayCueWarnings = Array.Empty<string>();
    [ObservableProperty] private bool _hasCueWarnings;
    [ObservableProperty] private string _cueWarningsCountText = string.Empty;
    [ObservableProperty] private string _cueCardToolTipText = string.Empty;

    [ObservableProperty] private IReadOnlyList<string> _parserWarnings = Array.Empty<string>();
    [ObservableProperty] private bool _hasParserWarnings;
    [ObservableProperty] private string _warningsTitle = string.Empty;
    [ObservableProperty] private string _unparsedTitle = string.Empty;

    [ObservableProperty] private IReadOnlyList<CtdbDiscRowViewModel> _ctdbDiscRows = Array.Empty<CtdbDiscRowViewModel>();
    [ObservableProperty] private bool _hasCtdbDiscRows;
    [ObservableProperty] private string _ctdbDiscTitle = string.Empty;

    [ObservableProperty] private string _logTitle = string.Empty;
    [ObservableProperty] private string _copyLogText = string.Empty;
    [ObservableProperty] private string _rawLogText = string.Empty;
    [ObservableProperty] private bool _hasRawLog;
    [ObservableProperty] private string _appliedOverridesText = string.Empty;
    [ObservableProperty] private bool _hasAppliedOverrides;

    [ObservableProperty] private string _tabTracksTitle = string.Empty;
    [ObservableProperty] private string _tabOffsetsTitle = string.Empty;
    [ObservableProperty] private string _tabLogTitle = string.Empty;
    [ObservableProperty] private string _noLogDataText = string.Empty;
    [ObservableProperty] private string _discCrcTitle = string.Empty;
    [ObservableProperty] private string _discCrcText = string.Empty;
    [ObservableProperty] private string _discCrcSummaryText = string.Empty;
    [ObservableProperty] private string _discCrcWithoutNullText = string.Empty;
    [ObservableProperty] private string _discLogCrcText = string.Empty;
    [ObservableProperty] private bool _hasDiscCrc;

    [ObservableProperty] private IReadOnlyList<string> _diagnostics = Array.Empty<string>();
    [ObservableProperty] private bool _hasDiagnostics;

    [ObservableProperty] private IReadOnlyList<TrackRowViewModel> _trackRows = Array.Empty<TrackRowViewModel>();
    [ObservableProperty] private bool _hasTracks;
    [ObservableProperty] private bool _hasTrackEvidence;
    [ObservableProperty] private string _trackNumberColumnText = string.Empty;
    [ObservableProperty] private string _trackTitleColumnText = string.Empty;
    [ObservableProperty] private string _trackDurationColumnText = string.Empty;
    [ObservableProperty] private string _accurateRipColumnText = string.Empty;
    [ObservableProperty] private string _ctdbColumnText = string.Empty;
    [ObservableProperty] private string _peakColumnText = string.Empty;
    [ObservableProperty] private string _crc32ColumnText = string.Empty;
    [ObservableProperty] private string _trackDifferenceLabel = string.Empty;
    [ObservableProperty] private string _trackHashesLabel = string.Empty;
    [ObservableProperty] private string _trackOffsetsLabel = string.Empty;

    [ObservableProperty] private bool _hasMetadataWarning;
    [ObservableProperty] private string _metadataWarningText = string.Empty;

    [ObservableProperty] private string _albumPathText = string.Empty;
    [ObservableProperty] private bool _hasAlbumPath;
    [ObservableProperty] private string _cuePathText = string.Empty;
    [ObservableProperty] private bool _hasCuePath;

    [ObservableProperty] private string _verifyAgainText = string.Empty;
    [ObservableProperty] private string _closeText = string.Empty;
    [ObservableProperty] private string _backToolTip = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = string.Empty;
    [ObservableProperty] private string _verificationNoticeText = string.Empty;
    [ObservableProperty] private bool _hasVerificationNotice;

    [ObservableProperty] private string _extraText = string.Empty;
    [ObservableProperty] private string _extraPregapLabel = string.Empty;
    [ObservableProperty] private string _extraDataTrackLabel = string.Empty;
    [ObservableProperty] private string _extraOffsetLabel = string.Empty;
    [ObservableProperty] private string _extraHintText = string.Empty;
    [ObservableProperty] private string _extraInvalidText = string.Empty;
    [ObservableProperty] private bool _hasExtraError;
    [ObservableProperty] private string _extraPregapText = string.Empty;
    [ObservableProperty] private string _extraDataTrackText = string.Empty;
    [ObservableProperty] private int _extraOffsetSamples;

    [ObservableProperty] private string _confidenceLabel = string.Empty;
    [ObservableProperty] private string _driveOffsetLabel = string.Empty;
    [ObservableProperty] private string _ctdbParityLabel = string.Empty;
    [ObservableProperty] private string _cueOriginLabel = string.Empty;

    [ObservableProperty] private string _explanationTitle = string.Empty;
    [ObservableProperty] private string _nextStepsTitle = string.Empty;
    [ObservableProperty] private string _explanationText = string.Empty;
    [ObservableProperty] private string _explanationCauseText = string.Empty;
    [ObservableProperty] private string _explanationNextText = string.Empty;
    [ObservableProperty] private bool _hasExplanation;
    [ObservableProperty] private bool _hasExplanationCause;
    [ObservableProperty] private bool _hasExplanationNext;

    public event EventHandler? CloseRequested;

    public AlbumDetailViewModel(
        ICueToolsRunner cueToolsRunner,
        ISettingsService settingsService,
        ILocalizationService localizationService,
        IVerificationPreflightService preflightService)
    {
        _cueToolsRunner = cueToolsRunner;
        _settingsService = settingsService;
        _localizationService = localizationService;
        _preflightService = preflightService;

        UpdateStrings();
        UpdateResultTexts();
        _localizationService.LanguageChanged += (_, _) =>
        {
            UpdateStrings();
            UpdateResultTexts();
        };
    }

    public void Load(
        VerificationResult result,
        AlbumMetadata album,
        CueSheet cueSheet,
        IReadOnlyList<string>? cueWarnings = null)
    {
        _suppressDetailRefresh = true;
        try
        {
            Album = album;
            CueSheet = cueSheet;
            CueWarnings = cueWarnings ?? Array.Empty<string>();
            ResetExtra();
            ApplyPreflightIssues(Array.Empty<VerificationPreflightIssue>());

            var enrichOrigin = cueSheet.WasGenerated || (result.CueOrigin == CueOrigin.Original && cueSheet.Origin != CueOrigin.Original);
            var enrichedCueOrigin = enrichOrigin
                ? cueSheet.Origin == CueOrigin.Original && cueSheet.WasGenerated ? CueOrigin.GeneratedFromMetadata : cueSheet.Origin
                : result.CueOrigin;
            var enrichDbPoweramp = !HasDbPowerampEvidence(result.DbPoweramp) && HasDbPowerampEvidence(album.DbPoweramp);
            Result = result with
            {
                CueOrigin = enrichedCueOrigin,
                DbPoweramp = enrichDbPoweramp ? album.DbPoweramp : result.DbPoweramp
            };
        }
        finally
        {
            _suppressDetailRefresh = false;
        }

        UpdateResultTexts();
    }

    partial void OnResultChanged(VerificationResult? value)
    {
        if (!_suppressDetailRefresh) UpdateResultTexts();
    }

    partial void OnAlbumChanged(AlbumMetadata? value)
    {
        if (!_suppressDetailRefresh) UpdateResultTexts();
    }

    partial void OnCueWarningsChanged(IReadOnlyList<string> value)
    {
        if (!_suppressDetailRefresh) UpdateCueWarningsDisplay();
    }

    private void UpdateStrings()
    {
        CueToolsCardTitle = _localizationService.GetString("AlbumDetail_CueToolsCard");
        TracksCardTitle = _localizationService.GetString("AlbumDetail_TracksCard");
        DiagnosticsTitle = _localizationService.GetString("AlbumDetail_Diagnostics");
        CueDiscCardLabel = _localizationService.GetString("AlbumDetail_CueDiscCard");
        StatusLabelText = _localizationService.GetString("AlbumDetail_LabelStatus");
        TracksLabelText = _localizationService.GetString("AlbumDetail_LabelTracks");
        ConfidenceLabelText = _localizationService.GetString("AlbumDetail_LabelConfidence");
        OriginLabelText = _localizationService.GetString("AlbumDetail_LabelOrigin");
        Crc32LabelText = _localizationService.GetString("AlbumDetail_LabelCrc32");
        WithoutNullLabelText = _localizationService.GetString("AlbumDetail_LabelWithoutNull");
        NoDataValueText = _localizationService.GetString("AlbumDetail_NoDataValue");
        VerifyAgainText = _localizationService.GetString("AlbumDetail_VerifyAgain");
        _extraTextBase = _localizationService.GetString("AlbumDetail_Extra");
        ExtraPregapLabel = _localizationService.GetString("AlbumDetail_ExtraPregap");
        ExtraDataTrackLabel = _localizationService.GetString("AlbumDetail_ExtraDataTrack");
        ExtraOffsetLabel = _localizationService.GetString("AlbumDetail_ExtraOffset");
        ExtraHintText = _localizationService.GetString("AlbumDetail_ExtraHint");
        UpdateExtraState();
        CloseText = _localizationService.GetString("AlbumDetail_Close");
        BackToolTip = _localizationService.GetString("Tooltip_Back");
        TrackNumberColumnText = _localizationService.GetString("AlbumDetail_ColumnNumber");
        TrackTitleColumnText = _localizationService.GetString("AlbumDetail_ColumnTitle");
        TrackDurationColumnText = _localizationService.GetString("AlbumDetail_ColumnDuration");
        AccurateRipColumnText = _localizationService.GetString("AlbumDetail_ColumnAccurateRip");
        CtdbColumnText = _localizationService.GetString("AlbumDetail_ColumnCtdb");
        PeakColumnText = _localizationService.GetString("AlbumDetail_ColumnPeak");
        Crc32ColumnText = _localizationService.GetString("AlbumDetail_ColumnCrc32");
        TrackDifferenceLabel = _localizationService.GetString("AlbumDetail_TrackDifferenceLabel");
        TrackHashesLabel = _localizationService.GetString("AlbumDetail_TrackHashesLabel");
        TrackOffsetsLabel = _localizationService.GetString("AlbumDetail_TrackOffsetsLabel");
        WarningsTitle = _localizationService.GetString("AlbumDetail_WarningsTitle");
        UnparsedTitle = _localizationService.GetString("AlbumDetail_UnparsedTitle");
        CtdbDiscTitle = _localizationService.GetString("AlbumDetail_CtdbDiscTitle");
        LogTitle = _localizationService.GetString("AlbumDetail_LogTitle");
        CopyLogText = _localizationService.GetString("AlbumDetail_CopyLog");
        TabTracksTitle = _localizationService.GetString("AlbumDetail_TabTracks");
        TabOffsetsTitle = _localizationService.GetString("AlbumDetail_TabOffsets");
        TabLogTitle = _localizationService.GetString("AlbumDetail_TabLog");
        DiscCrcTitle = _localizationService.GetString("AlbumDetail_DiscCrcTitle");
        NoLogDataText = _localizationService.GetString("AlbumDetail_NoLogData");
        AccurateRipLabel = _localizationService.GetString("Report_AccurateRip");
        CtdbLabel = _localizationService.GetString("Report_Ctdb");
        ConfidenceLabel = _localizationService.GetString("Report_Confidence");
        DriveOffsetLabel = _localizationService.GetString("Report_DriveOffset");
        CtdbParityLabel = _localizationService.GetString("Report_CtdbParity");
        CueOriginLabel = _localizationService.GetString("Report_CueOrigin");
        ExplanationTitle = _localizationService.GetString("AlbumDetail_ExplanationTitle");
        NextStepsTitle = _localizationService.GetString("AlbumDetail_NextStepsTitle");
        ApplyPreflightIssues(_preflightIssues);
    }

    partial void OnExtraPregapTextChanged(string value)
    {
        HasExtraError = false;
        UpdateExtraState();
    }

    partial void OnExtraDataTrackTextChanged(string value)
    {
        HasExtraError = false;
        UpdateExtraState();
    }

    partial void OnExtraOffsetSamplesChanged(int value)
    {
        HasExtraError = false;
        UpdateExtraState();
    }

    private void ResetExtra()
    {
        ExtraPregapText = string.Empty;
        ExtraDataTrackText = string.Empty;
        ExtraOffsetSamples = 0;
        ExtraInvalidText = string.Empty;
        HasExtraError = false;
        UpdateExtraState();
    }

    private void UpdateExtraState()
    {
        var hasValue = ExtraOffsetSamples != 0 ||
                       !string.IsNullOrWhiteSpace(ExtraPregapText) ||
                       !string.IsNullOrWhiteSpace(ExtraDataTrackText);
        ExtraText = hasValue ? _extraTextBase + " •" : _extraTextBase;
    }

    private VerificationOverrides BuildOverrides()
    {
        if (!VerificationOverrides.TryParseMsf(ExtraPregapText, out var pregap) ||
            !VerificationOverrides.TryParseMsf(ExtraDataTrackText, out var dataTrackLength))
        {
            ExtraInvalidText = _localizationService.GetString("AlbumDetail_ExtraInvalid");
            HasExtraError = true;
            return new VerificationOverrides();
        }

        ExtraInvalidText = string.Empty;
        HasExtraError = false;
        return new VerificationOverrides
        {
            OffsetSamples = ExtraOffsetSamples,
            Pregap = pregap,
            DataTrackLength = dataTrackLength
        };
    }

    private void UpdateResultTexts()
    {
        var tracks = Album?.Tracks ?? Array.Empty<TrackMetadata>();
        var trackCount = tracks.Count;
        TrackCountText = trackCount > 0
            ? string.Format(CultureInfo.CurrentCulture, "{0} {1}", trackCount, _localizationService.GetString("Unit_count"))
            : string.Empty;

        TitleText = Album?.Album ?? string.Empty;
        SubtitleText = Album?.Artist ?? string.Empty;
        if (string.IsNullOrWhiteSpace(TitleText))
        {
            TitleText = _localizationService.GetString("AlbumDetail_CueToolsCard");
            SubtitleText = string.Empty;
        }
        UpdateCoverImage();

        if (Result is null)
        {
            AccurateRipStatusValue = AccurateRipStatus.Unprocessable;
            CtdbStatusValue = CtdbStatus.Unprocessable;
            OverallStatusValue = AccurateRipStatus.Unprocessable;
            AccurateRipStatusDisplay = string.Empty;
            CtdbStatusDisplay = string.Empty;
            OverallStatusDisplay = string.Empty;
            ConfidenceText = string.Empty;
            ConfidenceValueText = string.Empty;
            AccurateRipMatchesSummaryText = string.Empty;
            AccurateRipConfidenceSummaryText = string.Empty;
            AccurateRipIdSecondaryText = string.Empty;
            CtdbMatchesSummaryText = string.Empty;
            CtdbConfidenceSummaryText = string.Empty;
            CtdbTocIdSecondaryText = string.Empty;
            CtdbDiscIdSecondaryText = string.Empty;
            DiscCrcSecondaryText = string.Empty;
            AccurateRipMatchesValueText = NoDataValueText;
            AccurateRipConfidenceValueText = NoDataValueText;
            AccurateRipIdValueText = NoDataValueText;
            CtdbMatchesValueText = NoDataValueText;
            CtdbConfidenceValueText = NoDataValueText;
            CtdbIdValueText = NoDataValueText;
            CueOriginCardValueText = NoDataValueText;
            DiscCrcValueText = NoDataValueText;
            DiscCrcWithoutNullValueText = NoDataValueText;
            DiscLogCrcValueText = NoDataValueText;
            LogCrcSummaryValueText = NoDataValueText;
            LogCrcDetailToolTipText = NoDataValueText;
            AccurateRipCardToolTipText = string.Empty;
            CtdbCardToolTipText = string.Empty;
            CtdbDetailText = string.Empty;
            DriveOffsetText = string.Empty;
            DriveOffsetValueText = string.Empty;
            CtdbParityText = string.Empty;
            CtdbParityValueText = string.Empty;
            CueOriginText = string.Empty;
            CueOriginValueText = string.Empty;
            HasCueOriginWarning = false;
            CueOriginWarningText = string.Empty;
            CueWarningsCountText = string.Empty;
            CueCardToolTipText = string.Empty;
            HasDbPowerampVerified = false;
            DbPowerampText = string.Empty;
            ParserWarnings = Array.Empty<string>();
            HasParserWarnings = false;
            CtdbDiscRows = Array.Empty<CtdbDiscRowViewModel>();
            HasCtdbDiscRows = false;
            DiscCrcText = string.Empty;
            DiscCrcSummaryText = string.Empty;
            DiscCrcWithoutNullText = string.Empty;
            DiscLogCrcText = string.Empty;
            HasDiscCrc = false;
            RawLogText = string.Empty;
            HasRawLog = false;
            AppliedOverridesText = string.Empty;
            HasAppliedOverrides = false;
            Diagnostics = Array.Empty<string>();
            HasDiagnostics = false;
            AlbumPathText = string.Empty;
            HasAlbumPath = false;
            CuePathText = string.Empty;
            HasCuePath = false;
            ExplanationText = string.Empty;
            ExplanationCauseText = string.Empty;
            ExplanationNextText = string.Empty;
            HasExplanation = false;
            HasExplanationCause = false;
            HasExplanationNext = false;
        }
        else
        {
            AccurateRipStatusValue = Result.AccurateRipStatus;
            CtdbStatusValue = Result.CtdbStatus;
            var overallOutcome = VerificationPresentation.Overall(Result);
            OverallStatusValue = overallOutcome switch
            {
                VerificationOutcome.Verified => AccurateRipStatus.AccuratelyRipped,
                VerificationOutcome.Partial or VerificationOutcome.Mismatch => AccurateRipStatus.Inaccurate,
                VerificationOutcome.NotFound => AccurateRipStatus.NotFound,
                _ => AccurateRipStatus.Unprocessable
            };
            AccurateRipStatusDisplay = Result.AccurateRipStatus == AccurateRipStatus.NotFound
                ? _localizationService.GetString("AlbumDetail_NotInDatabase")
                : _localizationService.GetString($"AccurateRip_{Result.AccurateRipStatus}");
            CtdbStatusDisplay = Result.CtdbStatus == CtdbStatus.NotFound
                ? _localizationService.GetString("AlbumDetail_NotInDatabase")
                : _localizationService.GetString($"Ctdb_{Result.CtdbStatus}");
            OverallStatusDisplay = _localizationService.GetString(overallOutcome switch
            {
                VerificationOutcome.Verified => "Result_StatusOk",
                VerificationOutcome.Partial => "Result_StatusPartial",
                VerificationOutcome.Mismatch => "Result_StatusMismatch",
                VerificationOutcome.NotFound => "Result_StatusNotFound",
                _ => "Result_StatusNoData"
            });

            ConfidenceText = string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_Confidence"), Result.ConfidenceScore);
            ConfidenceValueText = string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("Report_Users"), Result.ConfidenceScore);
            var accurateRipTotal = Result.AccurateRipMatches + Result.AccurateRipMismatches;
            AccurateRipMatchesSummaryText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_CardMatches"),
                Result.AccurateRipMatches,
                accurateRipTotal);
            AccurateRipConfidenceSummaryText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("Report_Users"),
                Result.ConfidenceScore);
            AccurateRipMatchesValueText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_CardMatchesValue"),
                Result.AccurateRipMatches,
                accurateRipTotal);
            AccurateRipConfidenceValueText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("Report_Users"),
                Result.ConfidenceScore);
            AccurateRipIdValueText = string.IsNullOrWhiteSpace(Result.AccurateRipId)
                ? NoDataValueText
                : Result.AccurateRipId;
            AccurateRipIdSecondaryText = string.IsNullOrWhiteSpace(Result.AccurateRipId)
                ? string.Empty
                : string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_AccurateRipIdSecondary"),
                    Result.AccurateRipId);
            if (Result.AccurateRipStatus == AccurateRipStatus.NotFound)
            {
                AccurateRipMatchesValueText = NoDataValueText;
                AccurateRipConfidenceValueText = NoDataValueText;
            }
            var ctdbTotal = Result.CtdbMatches + Result.CtdbMismatches;
            CtdbMatchesSummaryText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_CardMatches"),
                Result.CtdbMatches,
                ctdbTotal);
            CtdbConfidenceSummaryText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("Report_Users"),
                Result.CtdbConfidenceScore);
            CtdbMatchesValueText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_CardMatchesValue"),
                Result.CtdbMatches,
                ctdbTotal);
            CtdbConfidenceValueText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("Report_Users"),
                Result.CtdbConfidenceScore);
            if (Result.CtdbStatus == CtdbStatus.NotFound)
            {
                CtdbMatchesValueText = NoDataValueText;
                CtdbConfidenceValueText = NoDataValueText;
            }
            if (Result.AccurateRipStatus == AccurateRipStatus.NotFound)
            {
                AccurateRipMatchesSummaryText = string.Empty;
                AccurateRipConfidenceSummaryText = string.Empty;
            }
            if (Result.CtdbStatus == CtdbStatus.NotFound)
            {
                CtdbMatchesSummaryText = string.Empty;
                CtdbConfidenceSummaryText = string.Empty;
            }
            var driveOffsetText = Result.DriveOffset?.ToString(CultureInfo.CurrentCulture) ?? NoDataValueText;
            DriveOffsetValueText = driveOffsetText;
            DriveOffsetText = string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_DriveOffset"), driveOffsetText);
            CtdbParityValueText = _localizationService.GetString(Result.CtdbParityAvailable ? "AlbumDetail_CtdbParityAvailable" : "AlbumDetail_CtdbParityUnavailable");
            CtdbParityText = string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CtdbParity"), CtdbParityValueText);
            CtdbDetailText = BuildCtdbDetail(Result, trackCount, CtdbParityValueText);

            var cueOrigin = Result.CueOrigin;
            if (CueSheet is not null)
            {
                if (CueSheet.WasGenerated)
                    cueOrigin = CueSheet.Origin == CueOrigin.Original ? CueOrigin.GeneratedFromMetadata : CueSheet.Origin;
                else if (cueOrigin == CueOrigin.Original)
                    cueOrigin = CueSheet.Origin;
            }
            CueOriginValueText = _localizationService.GetString($"CueOrigin_{cueOrigin}");
            CueOriginText = string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CueOrigin"), CueOriginValueText);
            HasCueOriginWarning = cueOrigin != CueOrigin.Original;
            CueOriginWarningText = HasCueOriginWarning ? _localizationService.GetString("AlbumDetail_CueOriginWarning") : string.Empty;
            CueWarningsCountText = CueWarnings.Count > 0
                ? string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CueWarningsCount"), CueWarnings.Count)
                : _localizationService.GetString("AlbumDetail_CueNoWarnings");

            HasDbPowerampVerified = Result.DbPoweramp.IsAccurate;
            DbPowerampText = HasDbPowerampVerified ? _localizationService.GetString("AlbumDetail_DbPowerampVerified") : string.Empty;

            ParserWarnings = Result.ParserWarnings ?? Array.Empty<string>();
            HasParserWarnings = ParserWarnings.Count > 0;
            CtdbDiscRows = (Result.CtdbDiscComparisons ?? Array.Empty<CtdbDiscComparison>())
                .Select(BuildCtdbDiscRow)
                .ToList();
            HasCtdbDiscRows = CtdbDiscRows.Count > 0;
            CtdbTocIdSecondaryText = string.IsNullOrWhiteSpace(Result.CtdbTocId)
                ? string.Empty
                : string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_CtdbTocIdSecondary"),
                    Result.CtdbTocId);
            var ctdbDiscComparisons = Result.CtdbDiscComparisons ?? Array.Empty<CtdbDiscComparison>();
            var primaryCtdbDisc = ctdbDiscComparisons.Count > 0 ? ctdbDiscComparisons[0] : null;
            CtdbIdValueText = !string.IsNullOrWhiteSpace(primaryCtdbDisc?.CtdbId)
                ? primaryCtdbDisc!.CtdbId
                : !string.IsNullOrWhiteSpace(Result.CtdbTocId)
                    ? Result.CtdbTocId
                    : NoDataValueText;
            CtdbDiscIdSecondaryText = primaryCtdbDisc is null
                ? CtdbTocIdSecondaryText
                : string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_CtdbIdSecondary"),
                    primaryCtdbDisc.CtdbId);
            DiscCrcText = Result.DiscCrc32;
            DiscCrcWithoutNullText = Result.DiscCrc32WithoutNull;
            DiscLogCrcText = Result.DiscLogCrc32;
            HasDiscCrc = !string.IsNullOrWhiteSpace(DiscCrcText) ||
                         !string.IsNullOrWhiteSpace(DiscCrcWithoutNullText) ||
                         !string.IsNullOrWhiteSpace(DiscLogCrcText);
            DiscCrcSecondaryText = HasDiscCrc
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_DiscCrcSecondary"),
                    DiscCrcText,
                    DiscCrcWithoutNullText)
                : string.Empty;
            CueOriginCardValueText = string.IsNullOrWhiteSpace(CueOriginValueText)
                ? NoDataValueText
                : CueOriginValueText;
            DiscCrcValueText = string.IsNullOrWhiteSpace(DiscCrcText) ? NoDataValueText : DiscCrcText;
            DiscCrcWithoutNullValueText = string.IsNullOrWhiteSpace(DiscCrcWithoutNullText)
                ? NoDataValueText
                : DiscCrcWithoutNullText;
            DiscLogCrcValueText = string.IsNullOrWhiteSpace(DiscLogCrcText)
                ? NoDataValueText
                : DiscLogCrcText;
            var logCrcTracks = (Result.TrackResults ?? Array.Empty<TrackVerificationResult>())
                .Where(track => !string.IsNullOrWhiteSpace(track.LogCrc32))
                .OrderBy(track => track.TrackNumber)
                .ToList();
            LogCrcSummaryValueText = logCrcTracks.Count switch
            {
                0 => NoDataValueText,
                1 => string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_LogCrcTrack"),
                    logCrcTracks[0].TrackNumber,
                    logCrcTracks[0].LogCrc32),
                _ => string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_LogCrcCount"),
                    logCrcTracks.Count)
            };
            LogCrcDetailToolTipText = logCrcTracks.Count == 0
                ? NoDataValueText
                : string.Join(
                    Environment.NewLine,
                    logCrcTracks.Select(track => string.Format(
                        CultureInfo.CurrentCulture,
                        _localizationService.GetString("AlbumDetail_LogCrcTrack"),
                        track.TrackNumber,
                        track.LogCrc32)));
            var discCrcParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(DiscCrcText) || !string.IsNullOrWhiteSpace(DiscCrcWithoutNullText))
            {
                discCrcParts.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_HashCrcDetail"),
                    DiscCrcText,
                    DiscCrcWithoutNullText));
            }
            if (!string.IsNullOrWhiteSpace(DiscLogCrcText))
            {
                discCrcParts.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_HashLogCrc"),
                    DiscLogCrcText));
            }
            DiscCrcSummaryText = string.Join(Environment.NewLine, discCrcParts);
            RawLogText = Result.RawLog ?? string.Empty;
            HasRawLog = !string.IsNullOrWhiteSpace(RawLogText);
            AppliedOverridesText = BuildAppliedOverridesText(Result);
            HasAppliedOverrides = !string.IsNullOrWhiteSpace(AppliedOverridesText);

            Diagnostics = (Result.Diagnostics ?? Array.Empty<string>()).ToList();
            HasDiagnostics = Diagnostics.Count > 0;

            var albumPath = ResolveAlbumFolder(Result, CueSheet);
            HasAlbumPath = !string.IsNullOrWhiteSpace(albumPath);
            AlbumPathText = HasAlbumPath ? string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_AlbumPath"), albumPath) : string.Empty;
            var cuePath = Result.CuePath ?? CueSheet?.FilePath;
            HasCuePath = !string.IsNullOrWhiteSpace(cuePath);
            CuePathText = HasCuePath ? string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CuePath"), cuePath) : string.Empty;
            AccurateRipCardToolTipText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_ToolTipAccurateRipId"),
                AccurateRipIdValueText);
            CtdbCardToolTipText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_ToolTipCtdbId"),
                CtdbIdValueText);
            var cueToolTipParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(HasCuePath ? CuePathText : CueOriginValueText))
            {
                cueToolTipParts.Add(HasCuePath ? CuePathText : CueOriginValueText);
            }
            if (logCrcTracks.Count > 0)
            {
                cueToolTipParts.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_ToolTipLogCrc"),
                    LogCrcDetailToolTipText));
            }
            CueCardToolTipText = string.Join(Environment.NewLine, cueToolTipParts);

            UpdateExplanation(Result, OverallStatusValue);
        }

        UpdateCueWarningsDisplay();

        TrackRows = BuildTrackRows(tracks);
        HasTracks = TrackRows.Count > 0;
        HasTrackEvidence = Result?.TrackResults?.Count > 0;

        var metadataMissing = Album is null || Album.Tracks.Count == 0 || string.IsNullOrWhiteSpace(Album.Album);
        var metadataFallback = Album?.MetadataFallbackUsed == true;
        HasMetadataWarning = metadataMissing || metadataFallback;
        MetadataWarningText = metadataMissing
            ? _localizationService.GetString("AlbumDetail_MetadataMissing")
            : metadataFallback
                ? _localizationService.GetString("AlbumDetail_MetadataFallback")
                : string.Empty;

        UpdateHeaderPresentation();
    }

    private void UpdateHeaderPresentation()
    {
        if (Result is null)
        {
            HasHeaderSummary = false;
            HeaderSummaryText = string.Empty;
            HeaderSummaryPrefixText = string.Empty;
            HasHeaderSummaryPrefix = false;
            HeaderSummaryBrush = Brushes.Transparent;
            HeaderSummaryPrefixBrush = Brushes.Transparent;
            HasResultBanner = false;
            HasWarnings = false;
            Warnings = Array.Empty<string>();
            return;
        }

        var outcome = VerificationPresentation.Overall(Result);
        HasHeaderSummary = true;
        HeaderSummaryText = OverallStatusDisplay;

        if (outcome == VerificationOutcome.Verified)
        {
            var arFull = VerificationPresentation.IsFullMatch(Result.AccurateRipStatus, Result.AccurateRipMatches, Result.AccurateRipMismatches);
            var ctdbFull = VerificationPresentation.IsFullMatch(Result.CtdbStatus, Result.CtdbMatches, Result.CtdbMismatches);
            HeaderSummaryPrefixText = arFull && ctdbFull ? "AR+CTDB" : arFull ? "AR" : "CTDB";
            HasHeaderSummaryPrefix = true;

            var verifiedBrush = VerificationPresentation.BrushForVerifiedOutcome(Result);
            HeaderSummaryBrush = verifiedBrush;
            HeaderSummaryPrefixBrush = verifiedBrush;
        }
        else
        {
            HeaderSummaryBrush = VerificationPresentation.BrushFor(outcome);
            HeaderSummaryPrefixText = string.Empty;
            HasHeaderSummaryPrefix = false;
            HeaderSummaryPrefixBrush = Brushes.Transparent;
        }

        var warnings = new List<string>();
        void AddWarning(string? text)
        {
            if (!string.IsNullOrWhiteSpace(text) && !warnings.Contains(text, StringComparer.CurrentCultureIgnoreCase))
                warnings.Add(text);
        }

        if (HasParserWarnings)
            AddWarning(FormatHeaderWarning("AlbumDetail_HeaderUnknownWarnings", ParserWarnings.Count));
        if (HasCueWarnings)
        {
            foreach (var warning in DisplayCueWarnings)
                AddWarning(warning);
        }
        if (HasCueOriginWarning)
            AddWarning(CueOriginWarningText);
        if (HasMetadataWarning)
            AddWarning(MetadataWarningText);
        if (!string.IsNullOrWhiteSpace(ExplanationCauseText))
            AddWarning(ExplanationCauseText);

        HasWarnings = warnings.Count > 0;
        Warnings = warnings;
        HasResultBanner = HasHeaderSummary || HasWarnings;
    }

    private string FormatHeaderWarning(string key, int count) =>
        string.Format(CultureInfo.CurrentCulture, _localizationService.GetString(key), count);

    private string BuildCtdbDetail(VerificationResult result, int trackCount, string parityText)
    {
        var total = result.CtdbMatches + result.CtdbMismatches;
        if (total > 0)
            return string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CtdbMatches"), result.CtdbMatches, total, parityText);
        if (trackCount > 0)
            return string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CtdbMatches"), trackCount, trackCount, parityText);
        return string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CtdbParity"), parityText);
    }

    public static AccurateRipStatus ComputeOverallStatus(AccurateRipStatus ar, CtdbStatus ct)
    {
        if (ar == AccurateRipStatus.Inaccurate || ct == CtdbStatus.Inaccurate)
            return AccurateRipStatus.Inaccurate;
        if (ar == AccurateRipStatus.AccuratelyRipped || ct == CtdbStatus.AccuratelyRipped)
            return AccurateRipStatus.AccuratelyRipped;
        if (ar == AccurateRipStatus.NotFound || ct == CtdbStatus.NotFound)
            return AccurateRipStatus.NotFound;
        return AccurateRipStatus.Unprocessable;
    }

    private static bool HasDbPowerampEvidence(DbPowerampEvidence evidence)
        => evidence.IsAccurate ||
           !string.IsNullOrWhiteSpace(evidence.AccurateRipDiscId) ||
           !string.IsNullOrWhiteSpace(evidence.AccurateRipResult) ||
           evidence.Tracks.Count > 0;

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return "--:--";
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private void UpdateCoverImage()
    {
        var bytes = Album?.CoverArtBytes;
        var sourcePath = Album?.CoverArtSourcePath;
        if (_coverImageInitialized &&
            ReferenceEquals(_coverArtBytes, bytes) &&
            string.Equals(_coverArtSourcePath, sourcePath, StringComparison.Ordinal))
        {
            return;
        }

        _coverImageInitialized = true;
        _coverArtBytes = bytes;
        _coverArtSourcePath = sourcePath;

        var previous = CoverImage;
        IImage? next = null;
        try
        {
            if (bytes is { Length: > 0 })
            {
                using var stream = new MemoryStream(bytes);
                next = new Bitmap(stream);
            }
        }
        catch
        {
            next = null;
        }

        CoverImage = next;
        HasCoverImage = next is not null;
        CoverToolTipText = next is not null && !string.IsNullOrWhiteSpace(sourcePath)
            ? string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_CoverToolTip"),
                sourcePath)
            : _localizationService.GetString("AlbumDetail_NoCoverToolTip");

        if (!ReferenceEquals(previous, next) && previous is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private void UpdateCueWarningsDisplay()
    {
        DisplayCueWarnings = CueWarnings.Select(w => UserMessageLocalizer.Localize(_localizationService, w)).ToList();
        HasCueWarnings = CueWarnings.Count > 0;
    }

    private void UpdateExplanation(VerificationResult result, AccurateRipStatus overallStatus)
    {
        string? summaryKey = null;
        string? causeKey = null;
        string? nextKey = null;

        switch (overallStatus)
        {
            case AccurateRipStatus.NotFound:
                summaryKey = "AlbumDetail_Explain_NotFound";
                causeKey = "AlbumDetail_Explain_NotFoundCause";
                nextKey = "AlbumDetail_Explain_NotFoundNext";
                break;
            case AccurateRipStatus.Inaccurate:
                summaryKey = "AlbumDetail_Explain_Mismatch";
                causeKey = "AlbumDetail_Explain_MismatchCause";
                nextKey = "AlbumDetail_Explain_MismatchNext";
                break;
            case AccurateRipStatus.Unprocessable:
                summaryKey = "AlbumDetail_Explain_Unprocessable";
                causeKey = "AlbumDetail_Explain_UnprocessableCause";
                nextKey = "AlbumDetail_Explain_UnprocessableNext";
                break;
            default:
                ExplanationText = string.Empty;
                ExplanationCauseText = string.Empty;
                ExplanationNextText = string.Empty;
                HasExplanation = false;
                HasExplanationCause = false;
                HasExplanationNext = false;
                return;
        }

        ExplanationText = _localizationService.GetString(summaryKey);

        var cause = _localizationService.GetString(causeKey);
        if (overallStatus is AccurateRipStatus.Inaccurate or AccurateRipStatus.Unprocessable
            && result.DriveOffset is int driveOffset)
        {
            var offsetText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_Explain_Offset"),
                driveOffset.ToString(CultureInfo.CurrentCulture));
            cause = string.Concat(cause, " ", offsetText);
        }
        ExplanationCauseText = cause;

        var next = _localizationService.GetString(nextKey);
        if (overallStatus == AccurateRipStatus.NotFound && result.ConfidenceScore <= 0)
        {
            next = string.Concat(next, " ", _localizationService.GetString("AlbumDetail_Explain_Confidence"));
        }
        ExplanationNextText = next;

        HasExplanation = !string.IsNullOrWhiteSpace(ExplanationText);
        HasExplanationCause = !string.IsNullOrWhiteSpace(ExplanationCauseText);
        HasExplanationNext = !string.IsNullOrWhiteSpace(ExplanationNextText);
    }

    private string BuildAppliedOverridesText(VerificationResult result)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.AppliedPregap))
        {
            parts.Add(string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_AppliedPregap"),
                result.AppliedPregap));
        }

        if (!string.IsNullOrWhiteSpace(result.AppliedDataTrackLength))
        {
            parts.Add(string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_AppliedDataTrack"),
                result.AppliedDataTrackLength));
        }

        if (result.AppliedOffsetSamples is int offset && offset != 0)
        {
            parts.Add(string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_AppliedOffset"),
                offset.ToString("+0;-0;0", CultureInfo.InvariantCulture)));
        }

        return parts.Count == 0
            ? string.Empty
            : string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_AppliedOverrides"),
                string.Join(" · ", parts));
    }

    private List<TrackRowViewModel> BuildTrackRows(IReadOnlyList<TrackMetadata> tracks)
    {
        var evidenceByNumber = (Result?.TrackResults ?? Array.Empty<TrackVerificationResult>())
            .GroupBy(result => result.TrackNumber)
            .ToDictionary(group => group.Key, group => group.First());
        var trackByNumber = tracks
            .GroupBy(track => track.Number)
            .ToDictionary(group => group.Key, group => group.First());
        var numbers = trackByNumber.Keys.Concat(evidenceByNumber.Keys).Distinct().OrderBy(number => number);

        return numbers.Select(number =>
        {
            trackByNumber.TryGetValue(number, out var track);
            evidenceByNumber.TryGetValue(number, out var evidence);
            var accurateRipStatus = evidence?.AccurateRipStatus ?? AccurateRipStatus.Unprocessable;
            var ctdbStatus = evidence?.CtdbStatus ?? CtdbStatus.Unprocessable;
            var rawLines = new[]
            {
                evidence?.RawAccurateRipLine ?? string.Empty,
                evidence?.RawCtdbLine ?? string.Empty
            }.Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
            var noDataText = _localizationService.GetString("AlbumDetail_NoDataValue");
            var noTrackDataToolTip = _localizationService.GetString("AlbumDetail_NoTrackDataToolTip");
            var accurateRipText = string.IsNullOrWhiteSpace(evidence?.AccurateRipStatusText)
                ? accurateRipStatus == AccurateRipStatus.Unprocessable
                    ? noDataText
                    : _localizationService.GetString($"AccurateRip_{accurateRipStatus}")
                : evidence!.AccurateRipStatusText;
            if (evidence is { AccurateRipStatus: AccurateRipStatus.AccuratelyRipped, AccurateRipTotal: > 0 } &&
                !accurateRipText.Contains('('))
            {
                accurateRipText += string.Format(
                    CultureInfo.InvariantCulture,
                    " ({0})",
                    evidence.AccurateRipTotal);
            }

            var ctdbFullText = string.IsNullOrWhiteSpace(evidence?.CtdbStatusText)
                ? ctdbStatus == CtdbStatus.Unprocessable
                    ? noDataText
                    : _localizationService.GetString($"Ctdb_{ctdbStatus}")
                : evidence!.CtdbStatusText;
            var atIndex = ctdbFullText.IndexOf('@');
            var ctdbText = atIndex > 0
                ? ctdbFullText[..atIndex].Trim().TrimEnd(',')
                : ctdbFullText;
            if (evidence is { CtdbConfidence: > 0, CtdbTotal: > 0 })
            {
                var confidenceSuffix = string.Format(
                    CultureInfo.InvariantCulture,
                    " ({0}/{1})",
                    evidence.CtdbConfidence,
                    evidence.CtdbTotal);
                ctdbText += confidenceSuffix;
                ctdbFullText += confidenceSuffix;
            }

            var hasArData = !string.Equals(accurateRipText, noDataText, StringComparison.Ordinal);
            var hasCtdbData = !string.Equals(ctdbText, noDataText, StringComparison.Ordinal) && !string.Equals(ctdbFullText, noDataText, StringComparison.Ordinal);
            var rawLinesText = string.Join(Environment.NewLine, rawLines);

            return new TrackRowViewModel(
                number,
                number.ToString("00", CultureInfo.InvariantCulture),
                track is null
                    ? string.Empty
                    : string.IsNullOrWhiteSpace(track.Title)
                        ? Path.GetFileName(track.FilePath) ?? string.Empty
                        : track.Title,
                track is null ? "--:--" : FormatDuration(track.Duration),
                accurateRipText,
                hasArData ? accurateRipText : noTrackDataToolTip,
                VerificationPresentation.BrushFor(accurateRipStatus),
                ctdbText,
                hasCtdbData ? ctdbFullText : noTrackDataToolTip,
                VerificationPresentation.BrushFor(ctdbStatus),
                evidence?.Peak is double peak
                    ? string.Format(CultureInfo.CurrentCulture, "{0:F1}%", peak)
                    : "--",
                string.IsNullOrWhiteSpace(evidence?.Crc32) ? "--" : evidence!.Crc32,
                string.IsNullOrWhiteSpace(rawLinesText) ? noTrackDataToolTip : rawLinesText);
        }).ToList();
    }

    private string FormatSampleDetail(int samples, IReadOnlyList<string> ranges, string formatKey)
    {
        var sampleText = samples.ToString("N0", CultureInfo.CurrentCulture);
        if (ranges.Count == 0)
            return string.Format(CultureInfo.CurrentCulture, _localizationService.GetString(formatKey), sampleText, string.Empty);

        var preview = ranges[0];
        if (ranges.Count > 1)
        {
            preview = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_MoreRanges"),
                preview,
                ranges.Count - 1);
        }

        return string.Format(CultureInfo.CurrentCulture, _localizationService.GetString(formatKey), sampleText, preview);
    }

    private CtdbDiscRowViewModel BuildCtdbDiscRow(CtdbDiscComparison comparison)
    {
        var status = comparison.StatusText;
        var atIndex = status.IndexOf('@');
        if (atIndex > 0)
        {
            status = status[..atIndex].Trim().TrimEnd(',');
        }

        var samples = comparison.SampleCount is int count
            ? string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.GetString("AlbumDetail_CtdbDiscSamples"),
                count.ToString("N0", CultureInfo.CurrentCulture))
            : string.Empty;
        var preview = comparison.SampleRanges.Count == 0
            ? string.Empty
            : comparison.SampleRanges.Count == 1
                ? comparison.SampleRanges[0]
                : string.Format(
                    CultureInfo.CurrentCulture,
                    _localizationService.GetString("AlbumDetail_MoreRanges"),
                    comparison.SampleRanges[0],
                    comparison.SampleRanges.Count - 1);

        return new CtdbDiscRowViewModel(
            string.Format(CultureInfo.CurrentCulture, _localizationService.GetString("AlbumDetail_CtdbDiscId"), comparison.CtdbId),
            string.Format(CultureInfo.CurrentCulture, "{0}/{1}", comparison.Confidence, comparison.Total),
            samples,
            status,
            preview,
            comparison.RawLine);
    }

    private void ApplyPreflightIssues(IReadOnlyList<VerificationPreflightIssue> issues)
    {
        _preflightIssues = issues;
        var texts = issues.Select(LocalizePreflightIssue).ToArray();
        VerificationNoticeText = string.Join(Environment.NewLine, texts);
        HasVerificationNotice = texts.Length > 0;
    }

    private string LocalizePreflightIssue(VerificationPreflightIssue issue)
    {
        var text = _localizationService.GetString(issue.Key);
        return string.IsNullOrWhiteSpace(issue.Argument)
            ? text
            : string.Format(CultureInfo.CurrentCulture, text, issue.Argument);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task VerifyAgainAsync(CancellationToken cancellationToken)
    {
        var cueSheet = CueSheet;
        if (cueSheet is null || string.IsNullOrEmpty(cueSheet.FilePath)) return;

        var preflight = await _preflightService.CheckAsync(new[] { cueSheet.FilePath }, cancellationToken).ConfigureAwait(true);
        ApplyPreflightIssues(preflight.Issues);
        if (preflight.HasErrors) return;

        var overrides = BuildOverrides();
        if (!string.IsNullOrEmpty(ExtraInvalidText)) return;

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_verificationSync) { _verificationCts = linkedCts; }

        IsBusy = true;
        BusyText = _localizationService.GetString("AlbumDetail_Verifying");

        Task<VerificationResult>? verificationTask = null;
        try
        {
            verificationTask = Task.Run(() => RunVerificationAsync(cueSheet, overrides, linkedCts.Token), linkedCts.Token);
            lock (_verificationSync) { _verificationTask = verificationTask; }
            Result = await verificationTask;
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("CueVerifyOverlay_", StringComparison.Ordinal))
        {
            ExtraInvalidText = _localizationService.GetString("AlbumDetail_ExtraOverlayFailed");
            HasExtraError = true;
            Log.Warning(ex, "CUETools verification overlay could not be created");
        }
        finally
        {
            lock (_verificationSync)
            {
                if (ReferenceEquals(_verificationTask, verificationTask)) _verificationTask = null;
                if (ReferenceEquals(_verificationCts, linkedCts)) _verificationCts = null;
            }
            linkedCts.Dispose();
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    private async Task<VerificationResult> RunVerificationAsync(
        CueSheet cueSheet,
        VerificationOverrides overrides,
        CancellationToken cancellationToken)
    {
        var audioDir = Path.GetDirectoryName(cueSheet.FilePath) ?? string.Empty;
        var runResult = await _cueToolsRunner.RunAsync(cueSheet, audioDir, cancellationToken, overrides).ConfigureAwait(false);

        if (runResult.Process.WasCancelled)
            throw new OperationCanceledException(cancellationToken);

        if (!runResult.Succeeded)
        {
            var detail = (runResult.Process.StandardError + "\n" + runResult.Process.StandardOutput)
                .Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .FirstOrDefault(line => line.Length > 0);
            VerificationNoticeText = string.IsNullOrWhiteSpace(detail)
                ? _localizationService.GetString("CueTools_VerificationFailed")
                : detail;
            HasVerificationNotice = true;
            return CueToolsOutputParser.Parse(runResult, cueSheet, _settingsService.Current);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var parsed = CueToolsOutputParser.Parse(runResult, cueSheet, _settingsService.Current);
        return parsed with
        {
            CueOrigin = cueSheet.WasGenerated && cueSheet.Origin == CueOrigin.Original
                ? CueOrigin.GeneratedFromMetadata
                : cueSheet.Origin,
            DbPoweramp = Album?.DbPoweramp ?? parsed.DbPoweramp
        };
    }

    public void CancelRunningVerification()
    {
        CancellationTokenSource? cts;
        lock (_verificationSync) { cts = _verificationCts; }
        if (cts is null) return;
        _ = Task.Run(() =>
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (AggregateException ex) { Log.Warning(ex, "Verification cancel callbacks failed"); }
        }, CancellationToken.None);
    }

    public async Task StopAsync()
    {
        CancelRunningVerification();
        Task? task;
        lock (_verificationSync) { task = _verificationTask; }
        if (task is null) return;
        try { await task.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { Log.Warning("Timed out waiting for album verification to stop during shutdown"); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warning(ex, "Failed while stopping album verification during shutdown"); }
    }

    private static string ResolveAlbumFolder(VerificationResult result, CueSheet? cueSheet)
    {
        if (!string.IsNullOrWhiteSpace(result.AlbumPath))
            return result.AlbumPath;
        if (cueSheet is not null && !string.IsNullOrWhiteSpace(cueSheet.FilePath))
            return Path.GetDirectoryName(cueSheet.FilePath) ?? string.Empty;
        return result.AlbumPath ?? string.Empty;
    }

    [RelayCommand]
    private void Close()
    {
        CancelRunningVerification();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}

public sealed record TrackRowViewModel(
    int Number,
    string NumberText,
    string Title,
    string DurationText,
    string AccurateRipText,
    string AccurateRipToolTip,
    IBrush AccurateRipBrush,
    string CtdbText,
    string CtdbToolTip,
    IBrush CtdbBrush,
    string PeakText,
    string Crc32Text,
    string RawLines);

public sealed record CtdbDiscRowViewModel(
    string IdText,
    string ConfidenceText,
    string SamplesText,
    string StatusText,
    string RangesPreviewText,
    string RawLine);

