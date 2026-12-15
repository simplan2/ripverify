using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RipVerify.App.Converters;
using RipVerify.App.Styles;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using RipVerify.Core.Services;
using RipVerify.Infrastructure.Audio;
using Serilog;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;

namespace RipVerify.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly ILocalizationService _localizationService;
    private readonly IBatchCoordinator _coordinator;
    private readonly AlbumDetailViewModel _albumDetailViewModel;
    private readonly ISettingsService _settingsService;
    private readonly IVerificationPreflightService _preflightService;
    private IReadOnlyList<VerificationPreflightIssue> _preflightIssues =
        Array.Empty<VerificationPreflightIssue>();

    public event EventHandler? OpenSettingsRequested;

    public SpectrumViewModel Spectrum { get; }

    private static readonly HashSet<string> SupportedAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flac",
        ".wav",
        ".ape",
        ".wv"
    };

    private const string CueExtension = ".cue";

    private long _activeGeneration = -1;
    private bool _runCompleted;
    private readonly object _pendingProgressLock = new();
    private BatchProgress? _pendingProgress;
    private int _progressScheduled;
    private bool _pendingVerificationMode = true;
    private int _modeChangeScheduled;
    private Dictionary<string, BatchItemViewModel> _itemsByPath =
        new(StringComparer.OrdinalIgnoreCase);

    private static Action<Action, DispatcherPriority> PostToUi =
        static (action, priority) => Dispatcher.UIThread.Post(action, priority);

    [ObservableProperty]
    private string _title = "RipVerify";

    [ObservableProperty]
    private string _dragDropHint = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _verificationTitleText = string.Empty;

    [ObservableProperty]
    private string _verificationDescriptionText = string.Empty;

    [ObservableProperty]
    private string _queueHeaderItemText = string.Empty;

    [ObservableProperty]
    private string _modeVerificationText = string.Empty;

    [ObservableProperty]
    private string _modeSpectrumText = string.Empty;

    [ObservableProperty]
    private bool _isVerificationMode = true;

    [ObservableProperty]
    private string _verificationSummaryText = string.Empty;

    [ObservableProperty]
    private string _moreActionsText = string.Empty;

    [ObservableProperty]
    private string _statusLabelText = string.Empty;

    [ObservableProperty]
    private string _dropZoneTitle = string.Empty;

    [ObservableProperty]
    private string _dropZoneSubtitle = string.Empty;

    [ObservableProperty]
    private string _queueTitle = string.Empty;

    [ObservableProperty]
    private string _queueEmptyText = string.Empty;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private string _itemsReceivedText = string.Empty;

    [ObservableProperty]
    private string _openSettingsText = string.Empty;

    [ObservableProperty]
    private string _aboutText = string.Empty;

    [ObservableProperty]
    private string _cancelBatchText = string.Empty;

    [ObservableProperty]
    private string _startBatchText = string.Empty;

    [ObservableProperty]
    private string _detailsText = string.Empty;

    [ObservableProperty]
    private string _clearQueueText = string.Empty;

    [ObservableProperty]
    private string _clearQueueToolTip = string.Empty;

    [ObservableProperty]
    private string _removeItemText = string.Empty;

    [ObservableProperty]
    private string _removeItemToolTip = string.Empty;

    [ObservableProperty]
    private bool _canEditQueue;

    [ObservableProperty]
    private string _openFolderText = string.Empty;

    [ObservableProperty]
    private string _batchListAutomationName = string.Empty;

    [ObservableProperty]
    private string _openFolderToolTip = string.Empty;

    [ObservableProperty]
    private string _optionsToolTip = string.Empty;

    [ObservableProperty]
    private string _startBatchToolTip = string.Empty;

    [ObservableProperty]
    private string _cancelBatchToolTip = string.Empty;

    [ObservableProperty]
    private string _detailsToolTip = string.Empty;

    [ObservableProperty]
    private string _verifyToolTip = string.Empty;

    [ObservableProperty]
    private string _backToolTip = string.Empty;

    [ObservableProperty]
    private string _preflightText = string.Empty;

    [ObservableProperty]
    private bool _hasPreflightMessage;

    [ObservableProperty]
    private bool _hasPreflightError;

    [ObservableProperty]
    private bool _canOpenSettingsFromPreflight;

    [ObservableProperty]
    private string _preflightOpenSettingsText = string.Empty;


    [ObservableProperty]
    private ObservableCollection<BatchItemViewModel> _items = new();

    [ObservableProperty]
    private bool _isBatchRunning;

    [ObservableProperty]
    private bool _isBatchCancelRequested;

    public bool ShowBatchProgress => IsBatchRunning && !IsBatchCancelRequested;

    public bool CanStartBatch => !_coordinator.IsBusy && Items.Any(i => i.State != BatchItemState.Completed);

    public bool CanCancelBatch => _coordinator.IsBusy && !IsBatchCancelRequested;

    [ObservableProperty]
    private string _statusText = string.Empty;



    [ObservableProperty]
    private int _batchTotal;

    [ObservableProperty]
    private int _batchCompleted;

    [ObservableProperty]
    private int _batchFailed;

    [ObservableProperty]
    private int _batchCancelled;

    public int BatchProcessed => BatchCompleted + BatchFailed + BatchCancelled;

    partial void OnBatchCompletedChanged(int value) => OnPropertyChanged(nameof(BatchProcessed));
    partial void OnBatchFailedChanged(int value) => OnPropertyChanged(nameof(BatchProcessed));
    partial void OnBatchCancelledChanged(int value) => OnPropertyChanged(nameof(BatchProcessed));

    [ObservableProperty]
    private AlbumDetailViewModel? _detail;

    [ObservableProperty]
    private bool _isDetailVisible;

    [ObservableProperty]
    private BatchItemViewModel? _selectedItem;

    partial void OnIsBatchRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowBatchProgress));
        UpdateBatchActionText();
        StartBatchCommand.NotifyCanExecuteChanged();
        CancelBatchCommand.NotifyCanExecuteChanged();
        RemoveItemCommand.NotifyCanExecuteChanged();
        if (value) ApplyPreflightIssues(Array.Empty<VerificationPreflightIssue>());
    }

    partial void OnIsBatchCancelRequestedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowBatchProgress));
        CancelBatchCommand.NotifyCanExecuteChanged();
    }

    public bool IsSpectrumMode => !IsVerificationMode;

    partial void OnIsVerificationModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSpectrumMode));
        Spectrum.IsActive = !value;
        PersistLastMode();
    }

    private void PersistLastMode()
    {
        var mode = IsVerificationMode ? "verification" : "spectrum";
        if (_settingsService.Current.LastMode == mode) return;
        _settingsService.Current.LastMode = mode;
        _ = Task.Run(async () =>
        {
            try
            {
                var settings = _settingsService.Current;
                settings.LastMode = mode;
                await _settingsService.SaveAsync(settings).ConfigureAwait(false);
            }
            catch (Exception ex) { Log.Warning(ex, "Failed to persist last mode {Mode}", mode); }
        }, CancellationToken.None);
    }

    [RelayCommand]
    private void SetVerificationMode() => RequestMode(true);

    [RelayCommand]
    private void SetSpectrumMode() => RequestMode(false);

    private void RequestMode(bool verificationMode)
    {
        if (!_coordinator.IsBusy && !IsBatchCancelRequested)
        {
            IsVerificationMode = verificationMode;
            return;
        }

        Volatile.Write(ref _pendingVerificationMode, verificationMode);
        if (Interlocked.CompareExchange(ref _modeChangeScheduled, 1, 0) != 0) return;
        PostToUi(() =>
        {
            var mode = Volatile.Read(ref _pendingVerificationMode);
            Interlocked.Exchange(ref _modeChangeScheduled, 0);
            IsVerificationMode = mode;
        }, DispatcherPriority.Background);
    }

    public MainWindowViewModel(
        ILocalizationService localizationService,
        IBatchCoordinator coordinator,
        AlbumDetailViewModel albumDetailViewModel,
        SpectrumViewModel spectrumViewModel,
        ISettingsService settingsService,
        IVerificationPreflightService preflightService)
    {
        _localizationService = localizationService;
        _coordinator = coordinator;
        _albumDetailViewModel = albumDetailViewModel;
        _settingsService = settingsService;
        _preflightService = preflightService;
        Spectrum = spectrumViewModel;
        _isVerificationMode = _settingsService.Current.LastMode != "spectrum";
        Spectrum.IsActive = !_isVerificationMode;
        OnPropertyChanged(nameof(IsVerificationMode));
        OnPropertyChanged(nameof(IsSpectrumMode));

        _coordinator.Progress += OnCoordinatorProgress;
        _albumDetailViewModel.CloseRequested += (_, _) => IsDetailVisible = false;

        UpdateStrings();
        _localizationService.LanguageChanged += (_, _) => UpdateStrings();
        _ = RefreshPreflightAsync();
    }

    public void UpdateStrings()
    {
        Title = _localizationService.GetString("AppTitle");
        DragDropHint = _localizationService.GetString("MainDragDropHint");
        Subtitle = string.Empty;
        VerificationTitleText = _localizationService.GetString("MainVerificationTitle");
        VerificationDescriptionText = _localizationService.GetString("MainVerificationDescription");
        ModeVerificationText = _localizationService.GetString("Mode_Verification");
        ModeSpectrumText = _localizationService.GetString("Mode_Spectrum");
        DropZoneTitle = _localizationService.GetString("MainDropZoneTitle");
        DropZoneSubtitle = _localizationService.GetString("MainDropZoneSubtitle");
        QueueTitle = _localizationService.GetString("MainQueueTitle");
        QueueHeaderItemText = _localizationService.GetString("MainQueueHeaderItem");
        QueueEmptyText = _localizationService.GetString("MainQueueEmpty");
        OpenSettingsText = _localizationService.GetString("MainOpenSettings");
        AboutText = _localizationService.GetString("MainAbout");
        PreflightOpenSettingsText = _localizationService.GetString("MainOpenSettings");
        CancelBatchText = _localizationService.GetString("MainCancelBatch");
        StartBatchText = _localizationService.GetString("MainStartBatch");
        DetailsText = _localizationService.GetString("Batch_Details");
        ClearQueueText = _localizationService.GetString("MainClearQueue");
        ClearQueueToolTip = _localizationService.GetString("MainClearQueue");
        RemoveItemText = _localizationService.GetString("MainRemoveItem");
        RemoveItemToolTip = _localizationService.GetString("MainRemoveItem");
        OpenFolderText = _localizationService.GetString("MainOpenFolder");
        OpenFolderToolTip = _localizationService.GetString("Tooltip_OpenFolder");
        OptionsToolTip = _localizationService.GetString("MainOptionsToolTip");
        StartBatchToolTip = _localizationService.GetString("Tooltip_StartBatch");
        CancelBatchToolTip = _localizationService.GetString("Tooltip_CancelBatch");
        DetailsToolTip = _localizationService.GetString("Tooltip_Details");
        VerifyToolTip = _localizationService.GetString("Tooltip_Verify");
        BackToolTip = _localizationService.GetString("Tooltip_Back");
        MoreActionsText = _localizationService.GetString("Spectrum_MoreActions");
        StatusLabelText = _localizationService.GetString("Batch_StatusLabel");
        UpdateVerificationSummary();
        UpdateBatchActionText();
        ApplyPreflightIssues(_preflightIssues);

        foreach (var item in Items)
        {
            item.DetailsText = DetailsText;
            item.DetailsToolTip = DetailsToolTip;
            item.RemoveText = RemoveItemText;
            item.RemoveToolTip = RemoveItemToolTip;
            item.StateText = _localizationService.GetString($"Batch_State_{item.State}");
            UpdateResultPresentation(item, item.Result);
            item.SetErrors(
                item.Errors,
                message => UserMessageLocalizer.Localize(_localizationService, message));
        }


    }

    private string FormatBatchSummary(int completed, int failed, int cancelled)
    {
        static string Key(string baseKey, int count) => count == 1 ? baseKey + "_Singular" : baseKey + "_Plural";

        var parts = new List<string>
        {
            string.Format(CultureInfo.CurrentCulture, _localizationService.GetString(Key("Batch_SummaryCompleted", completed)), completed),
            string.Format(CultureInfo.CurrentCulture, _localizationService.GetString(Key("Batch_SummaryFailed", failed)), failed)
        };

        if (cancelled > 0)
            parts.Add(string.Format(CultureInfo.CurrentCulture, _localizationService.GetString(Key("Batch_SummaryCancelled", cancelled)), cancelled));

        return string.Join(" · ", parts);
    }

    private void UpdateResultPresentation(BatchItemViewModel item, VerificationResult? result)
    {
        item.Result = result;
        item.HasResult = result is not null;
        if (result is null)
        {
            item.ResultBrush = null;
            item.ResultBorderBrush = null;
            item.ResultBackgroundBrush = null;
            item.AccurateRipBrush = null;
            item.CtdbBrush = null;
            item.ResultToolTip = string.Empty;
            item.ResultSummaryText = string.Empty;
            return;
        }

        item.AccurateRipBrush = VerificationPresentation.BrushFor(result.AccurateRipStatus);
        item.CtdbBrush = VerificationPresentation.BrushFor(result.CtdbStatus);
        item.ResultToolTip = $"{_localizationService.GetString("Result_SourceAccurateRip")}: {GetSourceStatusText(result.AccurateRipStatus)}\n{_localizationService.GetString("Result_SourceCtdb")}: {GetSourceStatusText(result.CtdbStatus)}";

        var overall = VerificationPresentation.Overall(result);
        item.ResultBrush = VerificationPresentation.BrushFor(overall);
        item.ResultBorderBrush = AppBrushes.Get("RvBorderBrush");
        item.ResultBackgroundBrush = AppBrushes.Get("RvNeutralSurfaceBrush");
        item.ResultSummaryText = _localizationService.GetString(overall switch
        {
            VerificationOutcome.Verified => "Result_SummaryVerified",
            VerificationOutcome.Partial => "Result_SummaryPartial",
            VerificationOutcome.Mismatch => "Result_SummaryMismatch",
            VerificationOutcome.NotFound => "Result_SummaryNotFound",
            _ => "Result_SummaryNoData"
        });
    }

    private string GetSourceStatusText(AccurateRipStatus status) =>
        _localizationService.GetString(status switch
        {
            AccurateRipStatus.AccuratelyRipped => "Result_StatusOk",
            AccurateRipStatus.Inaccurate => "Result_StatusMismatch",
            AccurateRipStatus.NotFound => "Result_StatusNotFound",
            _ => "Result_StatusNoData"
        });

    private string GetSourceStatusText(CtdbStatus status) =>
        _localizationService.GetString(status switch
        {
            CtdbStatus.AccuratelyRipped => "Result_StatusOk",
            CtdbStatus.Inaccurate => "Result_StatusMismatch",
            CtdbStatus.NotFound => "Result_StatusNotFound",
            _ => "Result_StatusNoData"
        });

    public void AddDroppedPaths(IReadOnlyList<string> paths) =>
        _ = AddDroppedPathsAsync(paths);

    public async Task AddDroppedPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0) return;

        var pathArray = paths.ToArray();
        var existingPaths = new HashSet<string>(
            Items.SelectMany(i => i.InputPaths is { Count: > 0 } ? i.InputPaths : new[] { i.InputPath }),
            StringComparer.OrdinalIgnoreCase);

        var drafts = await Task.Run(() => PrepareDroppedItems(pathArray, existingPaths)).ConfigureAwait(false);
        if (drafts.Count == 0) return;
        PostToUi(() => ApplyPreparedItems(drafts), DispatcherPriority.Background);
    }

    private static List<PendingItemDraft> PrepareDroppedItems(IReadOnlyList<string> paths, HashSet<string> existingPaths)
    {
        var drafts = new List<PendingItemDraft>();
        var directories = new List<string>();
        var cueFiles = new List<string>();
        var audioFiles = new List<string>();

        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (Directory.Exists(path))
            {
                if (!existingPaths.Contains(path))
                {
                    directories.Add(path);
                }
            }
            else if (File.Exists(path))
            {
                var extension = Path.GetExtension(path);
                if (string.Equals(extension, CueExtension, StringComparison.OrdinalIgnoreCase))
                {
                    if (!existingPaths.Contains(path))
                    {
                        cueFiles.Add(path);
                    }
                }
                else if (SupportedAudioExtensions.Contains(extension))
                {
                    if (!existingPaths.Contains(path))
                    {
                        audioFiles.Add(path);
                    }
                }
            }
        }

        foreach (var cue in cueFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (existingPaths.Contains(cue)) continue;
            var displayName = Path.GetFileNameWithoutExtension(cue);
            if (string.IsNullOrWhiteSpace(displayName)) displayName = Path.GetFileName(cue) ?? cue;
            var inputPaths = new[] { cue };
            drafts.Add(new PendingItemDraft(cue, displayName, inputPaths));
            existingPaths.Add(cue);
        }

        foreach (var dir in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (existingPaths.Contains(dir)) continue;
            var inputPaths = new[] { dir };
            drafts.Add(new PendingItemDraft(dir, new DirectoryInfo(dir).Name, inputPaths));
            existingPaths.Add(dir);
        }

        var fileInfos = audioFiles
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(ReadLooseFileInfo)
            .ToList();

        var groups = fileInfos
            .GroupBy(f => new AlbumGroupKey(f.Directory.ToUpperInvariant(), f.AlbumKey, f.Disc))
            .ToList();

        foreach (var group in groups)
        {
            var ordered = group
                .OrderBy(f => f.TrackNumber > 0 ? 0 : 1)
                .ThenBy(f => f.TrackNumber)
                .ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
                .Select(f => f.Path)
                .ToList();

            if (ordered.Count == 0 || ordered.Any(p => existingPaths.Contains(p))) continue;

            var keyPath = ordered[0];
            var first = group.First();
            var displayName = !string.IsNullOrWhiteSpace(first.AlbumDisplay)
                ? first.AlbumDisplay
                : first.DirectoryName;
            if (string.IsNullOrWhiteSpace(displayName))
                displayName = Path.GetFileNameWithoutExtension(keyPath) ?? keyPath;

            drafts.Add(new PendingItemDraft(keyPath, displayName, ordered));
            foreach (var p in ordered) existingPaths.Add(p);
        }

        return drafts;
    }

    private void ApplyPreparedItems(IReadOnlyList<PendingItemDraft> drafts)
    {
        var existingPaths = new HashSet<string>(
            Items.SelectMany(i => i.InputPaths is { Count: > 0 } ? i.InputPaths : new[] { i.InputPath }),
            StringComparer.OrdinalIgnoreCase);
        var accepted = new List<PendingItemDraft>();
        foreach (var draft in drafts)
        {
            if (draft.InputPaths.Any(existingPaths.Contains)) continue;
            accepted.Add(draft);
            foreach (var path in draft.InputPaths) existingPaths.Add(path);
        }

        if (accepted.Count == 0) return;

        void AddChunk(int index)
        {
            const int chunkSize = 6;
            var end = Math.Min(index + chunkSize, accepted.Count);
            for (var i = index; i < end; i++)
            {
                var draft = accepted[i];
                Items.Add(CreatePendingItem(draft.InputPath, draft.DisplayName, draft.InputPaths));
            }

            if (end < accepted.Count)
            {
                PostToUi(() => AddChunk(end), DispatcherPriority.Background);
                return;
            }

            HasItems = Items.Count > 0;
            CanEditQueue = true;
            UpdateVerificationSummary();
            StartBatchCommand.NotifyCanExecuteChanged();
            OnItemsDropped(accepted.Count);
            _ = RefreshPreflightAsync();
        }

        AddChunk(0);
    }

    private BatchItemViewModel CreatePendingItem(string inputPath, string displayName, IReadOnlyList<string> inputPaths)
        => new()
        {
            InputPath = inputPath,
            DisplayName = displayName,
            InputPaths = inputPaths,
            DetailsText = DetailsText,
            DetailsToolTip = DetailsToolTip,
            RemoveText = RemoveItemText,
            RemoveToolTip = RemoveItemToolTip,
            IsRemovable = true,
            StateText = _localizationService.GetString("Batch_State_Pending"),
            OpenDetailsCommand = OpenDetailCommand,
            RemoveCommand = RemoveItemCommand
        };

    private static LooseFileInfo ReadLooseFileInfo(string path)
    {
        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var directoryName = MetadataFallback.GetFolderName(path);
        var fileName = Path.GetFileName(path);
        string albumRaw = string.Empty;
        string artist = string.Empty;
        uint disc = 0;
        uint track = 0;

        try
        {
            using var file = TagLib.File.Create(path);
            albumRaw = file.Tag.Album ?? string.Empty;
            artist = file.Tag.FirstAlbumArtist ?? file.Tag.FirstPerformer ?? string.Empty;
            disc = file.Tag.Disc;
            track = file.Tag.Track;
        }
        catch
        {
        }

        var albumResolved = MetadataFallback.ResolveAlbum(albumRaw, path);
        var albumDisplay = albumResolved;
        var albumKey = (albumResolved ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(albumKey))
        {
            albumKey = directoryName;
        }

        var groupingAlbum = albumKey.ToUpperInvariant();
        if (!MetadataFallback.IsGenericAlbum(albumRaw) && !string.IsNullOrWhiteSpace(artist))
        {
            groupingAlbum = groupingAlbum + "|" + artist.Trim().ToUpperInvariant();
        }

        return new LooseFileInfo(path, directory, directoryName, fileName, groupingAlbum, albumDisplay, disc, track);
    }

    private sealed record PendingItemDraft(string InputPath, string DisplayName, IReadOnlyList<string> InputPaths);

    private sealed record LooseFileInfo(
        string Path,
        string Directory,
        string DirectoryName,
        string FileName,
        string AlbumKey,
        string AlbumDisplay,
        uint Disc,
        uint TrackNumber);

    private readonly record struct AlbumGroupKey(string Directory, string Album, uint Disc);

    public void OnItemsDropped(int count)
    {
        UpdateVerificationSummary();
    }

    [RelayCommand]
    private void ClearQueue()
    {
        if (IsBatchRunning || Items.Count == 0)
        {
            return;
        }

        Items.Clear();
        SelectedItem = null;
        StatusText = string.Empty;
        BatchTotal = 0;
        BatchCompleted = 0;
        BatchFailed = 0;
        BatchCancelled = 0;
        HasItems = false;
        CanEditQueue = true;
        VerificationSummaryText = _localizationService.GetString("MainVerificationReady");
        StartBatchCommand.NotifyCanExecuteChanged();
        _ = RefreshPreflightAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveItem))]
    private void RemoveItem(BatchItemViewModel? item)
    {
        if (item is null || !Items.Contains(item) || item.IsCancelling)
            return;

        if (IsBatchRunning || _coordinator.IsBusy)
        {
            if (item.State == BatchItemState.Pending)
            {
                item.State = BatchItemState.Cancelled;
                item.StateText = _localizationService.GetString("Batch_State_Cancelled");
                item.IsCancelling = false;
                item.IsRemovable = false;
                _ = _coordinator.CancelItemAsync(item.InputPath);
                return;
            }

            if (item.State is BatchItemState.Scanning or BatchItemState.FixingCue or BatchItemState.VerifyingCueTools)
            {
                item.IsCancelling = true;
                item.IsRemovable = false;
                item.StateText = _localizationService.GetString("Batch_State_Cancelling");
                _ = _coordinator.CancelItemAsync(item.InputPath);
            }
            return;
        }

        Items.Remove(item);
        if (ReferenceEquals(SelectedItem, item)) SelectedItem = null;
        HasItems = Items.Count > 0;
        if (!HasItems) { StatusText = string.Empty; VerificationSummaryText = _localizationService.GetString("MainVerificationReady"); }
        else UpdateVerificationSummary();
        StartBatchCommand.NotifyCanExecuteChanged();
        _ = RefreshPreflightAsync();
    }

    private bool CanRemoveItem(BatchItemViewModel? item)
    {
        if (item is null || !Items.Contains(item) || item.IsCancelling) return false;
        if (!IsBatchRunning) return true;
        return item.State is BatchItemState.Pending or BatchItemState.Scanning or BatchItemState.FixingCue or BatchItemState.VerifyingCueTools;
    }

    private void RefreshQueueState()
    {
        HasItems = Items.Count > 0;
        CanEditQueue = true;
        foreach (var item in Items)
            item.IsRemovable = CanRemoveItem(item);
        UpdateVerificationSummary();
    }

    private void UpdateVerificationSummary()
    {
        var completed = 0; var failed = 0; var cancelled = 0;
        foreach (var i in Items)
        {
            switch (i.State)
            {
                case BatchItemState.Completed: completed++; break;
                case BatchItemState.Failed: failed++; break;
                case BatchItemState.Cancelled: cancelled++; break;
            }
        }

        if (!HasItems)
        {
            VerificationSummaryText = _localizationService.GetString("MainVerificationReady");
            StatusText = string.Empty;
            return;
        }

        VerificationSummaryText = string.Empty;
        StatusText = (completed + failed + cancelled) > 0
            ? FormatBatchSummary(completed, failed, cancelled)
            : string.Empty;
    }

    private void UpdateBatchActionText()
    {
        StartBatchText = IsBatchRunning
            ? _localizationService.GetString("Batch_Verifying")
            : _localizationService.GetString("Batch_Start");
    }

    private static bool IsTerminalState(BatchItemState state) =>
        state is BatchItemState.Completed or BatchItemState.Failed or BatchItemState.Cancelled;

    [RelayCommand]
    private void OpenDetail(BatchItemViewModel? item)
    {
        if (item?.Result is null) return;

        if (_coordinator.IsBusy || IsBatchCancelRequested)
        {
            PostToUi(() => OpenDetailCore(item), DispatcherPriority.Background);
            return;
        }

        OpenDetailCore(item);
    }

    private void OpenDetailCore(BatchItemViewModel item)
    {
        _albumDetailViewModel.Load(
            item.Result!,
            item.Album ?? new AlbumMetadata(),
            item.CueSheet ?? new CueSheet(),
            item.CueWarnings);
        Detail = _albumDetailViewModel;
        IsDetailVisible = true;
    }

    public async Task<VerificationPreflight> RefreshPreflightAsync()
    {
        if (IsBatchRunning) return new VerificationPreflight();

        var paths = Items
            .Where(item => item.State != BatchItemState.Completed)
            .SelectMany(item => item.InputPaths is { Count: > 0 } ? item.InputPaths : new[] { item.InputPath })
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var preflight = await _preflightService.CheckAsync(paths).ConfigureAwait(true);
        PostToUi(() => ApplyPreflightIssues(preflight.Issues), DispatcherPriority.Background);
        return preflight;
    }

    private void ApplyPreflightIssues(IReadOnlyList<VerificationPreflightIssue> issues)
    {
        _preflightIssues = issues;
        var texts = issues.Select(LocalizePreflightIssue).ToArray();
        PreflightText = string.Join(Environment.NewLine, texts);
        HasPreflightMessage = texts.Length > 0;
        HasPreflightError = issues.Any(i => i.Severity == VerificationPreflightSeverity.Error);
        CanOpenSettingsFromPreflight = issues.Any(i => i.OpenSettings);
    }

    private string LocalizePreflightIssue(VerificationPreflightIssue issue)
    {
        var text = _localizationService.GetString(issue.Key);
        return string.IsNullOrWhiteSpace(issue.Argument)
            ? text
            : string.Format(CultureInfo.CurrentCulture, text, issue.Argument);
    }

    [RelayCommand]
    private void OpenPreflightSettings() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand(CanExecute = nameof(CanStartBatch))]
    public async Task StartBatchAsync()
    {
        if (!CanStartBatch) return;

        var pendingText = _localizationService.GetString("Batch_State_Pending");
        foreach (var item in Items)
        {
            if (item.State == BatchItemState.Cancelled)
            {
                item.State = BatchItemState.Pending;
                if (item.StateText != pendingText) item.StateText = pendingText;
                if (item.Result is not null) item.Result = null;
                if (item.HasResult) item.HasResult = false;
                if (item.Album is not null) item.Album = null;
                if (item.CueSheet is not null) item.CueSheet = null;
                if (item.CueWarnings.Count > 0) item.CueWarnings = Array.Empty<string>();
                if (item.ResultBrush is not null) item.ResultBrush = null;
                if (item.ResultBorderBrush is not null) item.ResultBorderBrush = null;
                if (item.ResultBackgroundBrush is not null) item.ResultBackgroundBrush = null;
                if (item.AccurateRipBrush is not null) item.AccurateRipBrush = null;
                if (item.CtdbBrush is not null) item.CtdbBrush = null;
                if (!string.IsNullOrEmpty(item.ResultToolTip)) item.ResultToolTip = string.Empty;
                if (!string.IsNullOrEmpty(item.ResultSummaryText)) item.ResultSummaryText = string.Empty;
                if (item.HasError || item.Errors.Count > 0) item.SetErrors(Array.Empty<string>());
            }
            if (item.IsCancelling) item.IsCancelling = false;
            if (!item.IsRemovable) item.IsRemovable = true;
        }

        var pending = Items.Where(item => item.State != BatchItemState.Completed).ToList();
        if (pending.Count == 0) return;

        var preflight = await RefreshPreflightAsync().ConfigureAwait(true);
        if (preflight.HasErrors)
        {
            var firstError = preflight.Issues.First(i => i.Severity == VerificationPreflightSeverity.Error);
            StatusText = LocalizePreflightIssue(firstError);
            return;
        }

        _itemsByPath = Items.ToDictionary(i => i.InputPath, StringComparer.OrdinalIgnoreCase);
        Interlocked.Exchange(ref _activeGeneration, -1L);
        Volatile.Write(ref _runCompleted, false);
        lock (_pendingProgressLock) Volatile.Write(ref _pendingProgress, null);
        IsBatchCancelRequested = false;
        IsBatchRunning = true;
        BatchCompleted = 0;
        BatchFailed = 0;
        BatchCancelled = 0;
        BatchTotal = pending.Count;
        StatusText = _localizationService.GetString("Batch_Running");
        UpdateBatchActionText();

        var startItems = pending
            .Select(item => new BatchStartItem(
                item.InputPath,
                new ScanInput { Paths = (item.InputPaths is { Count: > 0 } ? item.InputPaths : new[] { item.InputPath }).ToList() }))
            .ToArray();

        var result = await _coordinator.StartAsync(startItems).ConfigureAwait(true);
        if (!result.Accepted)
        {
            IsBatchRunning = false;
            IsBatchCancelRequested = false;
            StatusText = result.Error ?? string.Empty;
            UpdateBatchActionText();
            return;
        }

        Volatile.Write(ref _activeGeneration, result.Generation);
        StartBatchCommand.NotifyCanExecuteChanged();
        CancelBatchCommand.NotifyCanExecuteChanged();
    }

    private void OnCoordinatorProgress(BatchProgress progress)
    {
        var generation = Interlocked.Read(ref _activeGeneration);
        if (generation < 0 || progress.Generation != generation) return;

        if (progress.IsFinished)
        {
            Volatile.Write(ref _runCompleted, true);
            lock (_pendingProgressLock) Volatile.Write(ref _pendingProgress, null);
            PostToUi(() => ApplyFinishedProgress(progress), DispatcherPriority.Background);
            return;
        }

        if (Volatile.Read(ref _runCompleted)) return;
        lock (_pendingProgressLock)
        {
            if (Volatile.Read(ref _runCompleted)) return;
            _pendingProgress = MergePendingProgress(_pendingProgress, progress);
        }
        if (Interlocked.CompareExchange(ref _progressScheduled, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(50).ConfigureAwait(false);
            PostToUi(() =>
            {
                BatchProgress? snap;
                lock (_pendingProgressLock)
                {
                    snap = _pendingProgress;
                    Volatile.Write(ref _pendingProgress, null);
                }
                Interlocked.Exchange(ref _progressScheduled, 0);
                if (snap is { IsFinished: false } && !Volatile.Read(ref _runCompleted))
                    ApplyProgress(snap);
            }, DispatcherPriority.Background);
        });
    }

    private static BatchProgress MergePendingProgress(BatchProgress? pending, BatchProgress incoming)
    {
        var changes = new Dictionary<string, BatchItem>(StringComparer.OrdinalIgnoreCase);
        if (pending is not null && pending.Generation == incoming.Generation)
        {
            MergeChangedItems(changes, pending.ChangedItems);
            if (pending.CurrentItem is not null) MergeChangedItem(changes, pending.CurrentItem);
        }
        MergeChangedItems(changes, incoming.ChangedItems);
        if (incoming.CurrentItem is not null) MergeChangedItem(changes, incoming.CurrentItem);

        return new BatchProgress
        {
            Generation = incoming.Generation,
            Sequence = incoming.Sequence,
            Total = incoming.Total,
            Completed = incoming.Completed,
            Failed = incoming.Failed,
            Cancelled = incoming.Cancelled,
            CurrentItem = incoming.CurrentItem,
            ChangedItems = changes.Values.ToArray(),
            Phase = incoming.Phase,
            IsFinished = false
        };
    }

    private static void MergeChangedItems(Dictionary<string, BatchItem> target, IReadOnlyList<BatchItem> items)
    {
        for (var i = 0; i < items.Count; i++) MergeChangedItem(target, items[i]);
    }

    private static void MergeChangedItem(Dictionary<string, BatchItem> target, BatchItem item)
    {
        if (string.IsNullOrEmpty(item.InputPath)) return;
        if (!target.TryGetValue(item.InputPath, out var existing))
        {
            target[item.InputPath] = item;
            return;
        }
        if (IsTerminalState(existing.State) && !IsTerminalState(item.State)) return;
        target[item.InputPath] = item;
    }

    private void ApplyProgress(BatchProgress p)
    {
        if (Interlocked.Read(ref _activeGeneration) < 0 || p.Generation != Interlocked.Read(ref _activeGeneration) || Volatile.Read(ref _runCompleted)) return;
        if (p.Total != BatchTotal) BatchTotal = p.Total;
        if (BatchCompleted != p.Completed) BatchCompleted = p.Completed;
        if (BatchFailed != p.Failed) BatchFailed = p.Failed;
        if (BatchCancelled != p.Cancelled) BatchCancelled = p.Cancelled;
        ApplyChanges(p);
    }

    private void ApplyFinishedProgress(BatchProgress p)
    {
        if (Interlocked.Read(ref _activeGeneration) < 0 || p.Generation != Interlocked.Read(ref _activeGeneration)) return;

        BatchTotal = p.Total;
        BatchCompleted = p.Completed;
        BatchFailed = p.Failed;
        BatchCancelled = p.Cancelled;
        IsBatchRunning = false;
        IsBatchCancelRequested = false;
        StatusText = FormatBatchSummary(p.Completed, p.Failed, p.Cancelled);
        UpdateBatchActionText();
        StartBatchCommand.NotifyCanExecuteChanged();
        CancelBatchCommand.NotifyCanExecuteChanged();

        var changes = p.ChangedItems.Where(NeedsFinalApply).ToArray();
        void ApplyChunk(int index)
        {
            if (Interlocked.Read(ref _activeGeneration) < 0 || p.Generation != Interlocked.Read(ref _activeGeneration)) return;
            const int chunkSize = 8;
            var end = Math.Min(index + chunkSize, changes.Length);
            for (var i = index; i < end; i++)
                ApplyOne(changes[i], batchRunning: false);
            if (end < changes.Length)
            {
                PostToUi(() => ApplyChunk(end), DispatcherPriority.Background);
                return;
            }
            UpdateVerificationSummary();
            StartBatchCommand.NotifyCanExecuteChanged();
            _ = RefreshPreflightAsync();
        }

        if (changes.Length == 0)
        {
            UpdateVerificationSummary();
            _ = RefreshPreflightAsync();
        }
        else PostToUi(() => ApplyChunk(0), DispatcherPriority.Background);
    }

    private void ApplyChanges(BatchProgress p)
    {
        var items = p.ChangedItems.Count > 0
            ? p.ChangedItems
            : p.CurrentItem is not null ? new[] { p.CurrentItem } : Array.Empty<BatchItem>();
        for (var i = 0; i < items.Count; i++)
            ApplyOne(items[i], batchRunning: true);
    }

    private bool NeedsFinalApply(BatchItem change)
    {
        if (!_itemsByPath.TryGetValue(change.InputPath, out var vm)) return false;
        if (vm.State != change.State || vm.IsCancelling || !vm.IsRemovable) return true;
        return IsTerminalState(change.State) && !vm.HasResult && change.Result is not null;
    }

    private void ApplyOne(BatchItem change, bool batchRunning)
    {
        if (!_itemsByPath.TryGetValue(change.InputPath, out var vm)) return;

        var terminal = IsTerminalState(change.State);
        if (vm.State != change.State) vm.State = change.State;
        var cancelling = vm.IsCancelling && !terminal;
        if (vm.IsCancelling != cancelling) vm.IsCancelling = cancelling;
        var removable = !batchRunning || (!terminal && !cancelling);
        if (vm.IsRemovable != removable) vm.IsRemovable = removable;
        var stateText = cancelling
            ? _localizationService.GetString("Batch_State_Cancelling")
            : _localizationService.GetString($"Batch_State_{change.State}");
        if (vm.StateText != stateText) vm.StateText = stateText;

        if (!terminal) return;
        if (!ReferenceEquals(vm.Result, change.Result)) UpdateResultPresentation(vm, change.Result);
        if (!ReferenceEquals(vm.Album, change.Scan?.Album)) vm.Album = change.Scan?.Album;
        if (!ReferenceEquals(vm.CueSheet, change.CueFix?.Cue)) vm.CueSheet = change.CueFix?.Cue;
        var warnings = change.CueFix?.Warnings ?? Array.Empty<string>();
        if (!ReferenceEquals(vm.CueWarnings, warnings)) vm.CueWarnings = warnings;
        var errors = change.Errors ?? Array.Empty<string>();
        if (!ReferenceEquals(vm.Errors, errors) || vm.HasError != errors.Count > 0)
            vm.SetErrors(errors, message => UserMessageLocalizer.Localize(_localizationService, message));
    }

    [RelayCommand(CanExecute = nameof(CanCancelBatch))]
    private async Task CancelBatchAsync()
    {
        if (!CanCancelBatch) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();

        IsBatchCancelRequested = true;
        CancelBatchCommand.NotifyCanExecuteChanged();

        var cancellingText = _localizationService.GetString("Batch_State_Cancelling");
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (item.State is BatchItemState.Scanning or BatchItemState.FixingCue or BatchItemState.VerifyingCueTools && !item.IsCancelling)
            {
                item.IsCancelling = true;
                item.IsRemovable = false;
                item.StateText = cancellingText;
                break;
            }
        }

        var result = await _coordinator.CancelAllAsync().ConfigureAwait(true);
        Log.Debug(
            "CancelBatch confirmed={Confirmed} gen={Generation} in {ElapsedMs}ms",
            result.Confirmed,
            result.Generation,
            sw.ElapsedMilliseconds);

        if (result.Confirmed) return;

        if (_coordinator.IsBusy)
        {
            IsBatchCancelRequested = false;
            StatusText = _localizationService.GetString("Batch_Running");
            CancelBatchCommand.NotifyCanExecuteChanged();
            return;
        }

        IsBatchRunning = false;
        IsBatchCancelRequested = false;
        StatusText = string.Empty;
        UpdateBatchActionText();
        StartBatchCommand.NotifyCanExecuteChanged();
        CancelBatchCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task ReverifySelectedAsync()
    {
        if (SelectedItem?.Result is null)
        {
            return;
        }

        OpenDetail(SelectedItem);
        await _albumDetailViewModel.VerifyAgainAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [RelayCommand]
    private void BackToDashboard()
    {
        IsDetailVisible = false;
    }

    public bool HasRunningWork =>
        _coordinator.IsBusy || _albumDetailViewModel.IsBusy;

    public async Task StopAsync()
    {
        var batchStop = _coordinator.StopAsync();
        var detailStop = _albumDetailViewModel.StopAsync();
        await Task.WhenAll(batchStop, detailStop).ConfigureAwait(true);
    }

    public void Dispose()
    {
        _coordinator.Progress -= OnCoordinatorProgress;
        _ = _coordinator.StopAsync();
        _albumDetailViewModel.CancelRunningVerification();
        GC.SuppressFinalize(this);
    }
}

public partial class BatchItemViewModel : ViewModelBase
{
    public string InputPath { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public IReadOnlyList<string> InputPaths { get; set; } = Array.Empty<string>();

    [ObservableProperty]
    private BatchItemState _state;

    [ObservableProperty]
    private VerificationResult? _result;

    [ObservableProperty]
    private bool _hasResult;

    partial void OnResultChanged(VerificationResult? value)
    {
        HasResult = value is not null;
    }

    partial void OnStateChanged(BatchItemState value) =>
        OnPropertyChanged(nameof(CanOpenDetails));

    partial void OnHasResultChanged(bool value) =>
        OnPropertyChanged(nameof(CanOpenDetails));

    public bool CanOpenDetails => HasResult && State == BatchItemState.Completed;

    [ObservableProperty]
    private AlbumMetadata? _album;

    [ObservableProperty]
    private CueSheet? _cueSheet;

    public IReadOnlyList<string> CueWarnings { get; set; } = Array.Empty<string>();

    [ObservableProperty]
    private string _detailsText = string.Empty;

    [ObservableProperty]
    private string _detailsToolTip = string.Empty;

    [ObservableProperty]
    private string _removeText = string.Empty;

    [ObservableProperty]
    private string _removeToolTip = string.Empty;

    [ObservableProperty]
    private bool _isRemovable;

    [ObservableProperty]
    private bool _isCancelling;



    [ObservableProperty]
    private string _stateText = string.Empty;

    [ObservableProperty]
    private string _resultSummaryText = string.Empty;

    [ObservableProperty]
    private Avalonia.Media.IBrush? _resultBrush;

    [ObservableProperty]
    private Avalonia.Media.IBrush? _resultBorderBrush;

    [ObservableProperty]
    private Avalonia.Media.IBrush? _resultBackgroundBrush;

    [ObservableProperty]
    private Avalonia.Media.IBrush? _accurateRipBrush;

    [ObservableProperty]
    private Avalonia.Media.IBrush? _ctdbBrush;

    [ObservableProperty]
    private string _resultToolTip = string.Empty;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private string _errorTooltip = string.Empty;

    public IReadOnlyList<string> Errors { get; private set; } = Array.Empty<string>();

    public void SetErrors(IReadOnlyList<string> errors, Func<string, string>? localize = null)
    {
        Errors = errors ?? Array.Empty<string>();
        var localized = (localize is null ? Errors : Errors.Select(localize)).ToArray();
        ErrorTooltip = string.Join(Environment.NewLine, localized);
        var inline = localized.Select(e => e.Replace(Environment.NewLine, " ").Replace("\n", " ").Replace("\r", " ").Trim()).Where(e => e.Length > 0).ToArray();
        ErrorMessage = inline.Length == 0 ? string.Empty : inline[0];
        HasError = Errors.Count > 0;
    }

    public IRelayCommand? OpenDetailsCommand { get; set; }

    public IRelayCommand<BatchItemViewModel?>? RemoveCommand { get; set; }
}







