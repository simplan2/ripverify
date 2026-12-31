using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using RipVerify.Core.Services;

namespace RipVerify.App.ViewModels;

public partial class SpectrumViewModel : ViewModelBase, IDisposable
{
    private static readonly string[] SupportedExtensions = [".flac", ".wav", ".ape", ".wv", ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".webm", ".weba"];

    private readonly ISpectrumAnalysisService _spectrumService;
    private readonly ILocalizationService _localizationService;
    private readonly ISettingsService _settingsService;
    private CancellationTokenSource? _analysisCts;
    private CancellationTokenSource? _computeCts;
    private readonly object _computeLock = new();
    private string _currentFilePath = string.Empty;
    private bool _suppressOptionRecompute;
    private SpectrumChannelMode _preferredChannelMode = SpectrumChannelMode.Left;

    [ObservableProperty] private string _titleText = string.Empty;
    [ObservableProperty] private string _dropHintTitle = string.Empty;
    [ObservableProperty] private string _dropHintSubtitle = string.Empty;
    [ObservableProperty] private string _emptyStateHint = string.Empty;
    [ObservableProperty] private string _emptyStateFormats = string.Empty;
    [ObservableProperty] private string _openFileText = string.Empty;
    [ObservableProperty] private string _openFileToolTip = string.Empty;
    [ObservableProperty] private string _cancelText = string.Empty;
    [ObservableProperty] private string _cancelToolTip = string.Empty;
    [ObservableProperty] private string _fftWindowToolTip = string.Empty;
    [ObservableProperty] private string _windowFunctionToolTip = string.Empty;
    [ObservableProperty] private string _channelToolTip = string.Empty;
    [ObservableProperty] private string _rangeToolTip = string.Empty;
    [ObservableProperty] private string _gammaToolTip = string.Empty;
    [ObservableProperty] private string _fileNameText = string.Empty;
    [ObservableProperty] private string _filePathText = string.Empty;
    [ObservableProperty] private string _formatText = string.Empty;
    [ObservableProperty] private string _analysisParamsText = string.Empty;
    [ObservableProperty] private string _fftParamsText = string.Empty;
    [ObservableProperty] private string _codecText = "-";
    [ObservableProperty] private string _sampleRateText = "-";
    [ObservableProperty] private string _bitDepthText = "-";
    [ObservableProperty] private string _bitrateText = "-";
    [ObservableProperty] private string _channelsText = "-";
    [ObservableProperty] private string _durationText = "-";
    [ObservableProperty] private string _codecLabel = string.Empty;
    [ObservableProperty] private string _sampleRateLabel = string.Empty;
    [ObservableProperty] private string _bitDepthLabel = string.Empty;
    [ObservableProperty] private string _bitrateLabel = string.Empty;
    [ObservableProperty] private string _channelsLabel = string.Empty;
    [ObservableProperty] private string _durationLabel = string.Empty;
    [ObservableProperty] private string _fileNameLabel = string.Empty;
    [ObservableProperty] private string _moreActionsText = string.Empty;
    [ObservableProperty] private string _exportImageText = string.Empty;
    [ObservableProperty] private string _copyImageText = string.Empty;
    [ObservableProperty] private string _saveImageText = string.Empty;
    [ObservableProperty] private string _frequencyAxisLabel = string.Empty;
    [ObservableProperty] private string _timeAxisLabel = string.Empty;
    [ObservableProperty] private string _levelAxisLabel = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _errorText = string.Empty;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasResult;
    [ObservableProperty] private bool _hasFileLoaded;
    [ObservableProperty] private bool _isActive = true;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isIndeterminateProgress;
    [ObservableProperty] private WriteableBitmap? _spectrogramImage;
    [ObservableProperty] private string _freqTopLabel = string.Empty;
    [ObservableProperty] private string _freqBottomLabel = string.Empty;
    [ObservableProperty] private double _spectrogramMaxFrequency;
    [ObservableProperty] private string _timeStartLabel = "0:00";
    [ObservableProperty] private string _timeEndLabel = string.Empty;
    [ObservableProperty] private double _spectrogramDurationSeconds;
    [ObservableProperty] private string _dbMaxLabel = "0 dB";
    [ObservableProperty] private string _dbMinLabel = "-90 dB";
    [ObservableProperty] private string _fftSizeLabel = "W";
    [ObservableProperty] private string _channelLabel = "Canal";
    [ObservableProperty] private string _channelMixText = "Mix";
    [ObservableProperty] private string _channelLeftText = "L";
    [ObservableProperty] private string _channelRightText = "R";
    [ObservableProperty] private int _selectedFftSize = 2048;
    [ObservableProperty] private SpectrumChannelMode _selectedChannelMode = SpectrumChannelMode.Left;
    [ObservableProperty] private double _selectedMinDb = -90.0;
    [ObservableProperty] private double _selectedGamma = 1.0;
    [ObservableProperty] private SpectrumPalette _selectedPalette = SpectrumPalette.Phoenix;
    [ObservableProperty] private string _paletteToolTip = string.Empty;
    [ObservableProperty] private string _paletteAuroraText = string.Empty;
    [ObservableProperty] private string _paletteMakoText = string.Empty;
    [ObservableProperty] private string _palettePhoenixText = string.Empty;
    [ObservableProperty] private string _paletteInfernoText = string.Empty;
    [ObservableProperty] private IBrush? _selectedPaletteBrush;
    [ObservableProperty] private IBrush? _levelLegendBrush;
    [ObservableProperty] private bool _isStereoSource;
    [ObservableProperty] private string _exportNoticeText = string.Empty;
    [ObservableProperty] private bool _hasExportNotice;
    [ObservableProperty] private bool _isExportNoticeError;
    [ObservableProperty] private string _imageCopiedText = string.Empty;
    [ObservableProperty] private string _copyImageFailedText = string.Empty;
    [ObservableProperty] private string _imageSavedText = string.Empty;
    [ObservableProperty] private string _saveImageFailedText = string.Empty;

    private enum SpectrumViewModePreset { Normal, Detailed, Fast, Custom }
    private SpectrumViewModePreset _selectedModePreset = SpectrumViewModePreset.Custom;
    private bool _suppressModeTracking;
    [ObservableProperty] private string _selectedModeDisplayText = "Personalizado";
    [ObservableProperty] private string _modeToolTip = string.Empty;
    [ObservableProperty] private string _modeNormalText = "Normal";
    [ObservableProperty] private string _modeDetailedText = "Detallado";
    [ObservableProperty] private string _modeFastText = "Rápido";
    [ObservableProperty] private string _modeCustomText = "Personalizado";

    public IReadOnlyList<int> AvailableFftSizes { get; } = SpectrumAnalysisOptions.SupportedFftSizes;
    public IReadOnlyList<double> AvailableMinDbValues { get; } = SpectrumAnalysisOptions.SupportedMinDbValues;
    public IReadOnlyList<double> AvailableGammaValues { get; } = SpectrumAnalysisOptions.SupportedGammaValues;
    public bool CanSelectLeftRight => IsStereoSource;
    public string SelectedRangeDisplayText => FormatDb(SelectedMinDb) + " dB";
    public string SelectedGammaDisplayText => FormatGamma(SelectedGamma);

    public SpectrumViewModel(ISpectrumAnalysisService spectrumService, ILocalizationService localizationService, ISettingsService settingsService)
    {
        _spectrumService = spectrumService;
        _localizationService = localizationService;
        _settingsService = settingsService;
        ApplyDefaultsFromSettings(_settingsService.Current);
        UpdateStrings();
        LevelLegendBrush = BuildPaletteGradient(SelectedPalette);
        SelectedPaletteBrush = BuildPaletteSwatchBrush(SelectedPalette);
        SyncModePresetFromCurrentValues();
        _localizationService.LanguageChanged += (_, _) => UpdateStrings();
        _settingsService.SettingsChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.UIThread.Post(() => ApplyDefaultsFromSettings(settings));
    }

    private void ApplyDefaultsFromSettings(AppSettings settings)
    {
        var changed = false;
        _suppressOptionRecompute = true;
        try
        {
            if (Enum.TryParse<SpectrumPalette>(settings.SpectrumPalette, ignoreCase: true, out var palette) &&
                Array.Exists(SpectrumPalettes.Supported, p => p == palette) &&
                SelectedPalette != palette)
            {
                SelectedPalette = palette;
                changed = true;
            }

            var mode = settings.SpectrumMode switch
            {
                "Normal" => SpectrumViewModePreset.Normal,
                "Detailed" => SpectrumViewModePreset.Detailed,
                "Fast" => SpectrumViewModePreset.Fast,
                _ => SpectrumViewModePreset.Normal
            };
            var (minDb, gamma) = GetModePresetValues(mode);
            if (_selectedModePreset != mode ||
                Math.Abs(SelectedMinDb - minDb) > 0.001 ||
                Math.Abs(SelectedGamma - gamma) > 0.001)
            {
                changed = true;
            }
            ApplyModePreset(mode);
        }
        finally
        {
            _suppressOptionRecompute = false;
        }

        LevelLegendBrush = BuildPaletteGradient(SelectedPalette);
        SelectedPaletteBrush = BuildPaletteSwatchBrush(SelectedPalette);
        UpdateModeDisplayText();
        UpdateFftParamsText();

        if (changed && HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            _ = RecomputeAsync();
        }
    }

    public static bool IsSupportedAudioFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var ext = Path.GetExtension(path);
        foreach (var supported in SupportedExtensions)
        {
            if (string.Equals(ext, supported, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public void UpdateStrings()
    {
        TitleText = _localizationService.GetString("Spectrum_Title");
        DropHintTitle = _localizationService.GetString("Spectrum_DropTitle");
        DropHintSubtitle = _localizationService.GetString("Spectrum_DropSubtitle");
        EmptyStateHint = _localizationService.GetString("Spectrum_EmptyHint");
        EmptyStateFormats = _localizationService.GetString("Spectrum_EmptyFormats");
        OpenFileText = _localizationService.GetString("Spectrum_OpenFile");
        OpenFileToolTip = _localizationService.GetString("Spectrum_OpenFileTooltip");
        CancelText = _localizationService.GetString("Spectrum_Cancel");
        CancelToolTip = _localizationService.GetString("Spectrum_CancelTooltip");
        FftWindowToolTip = _localizationService.GetString("Spectrum_FftWindowTooltip");
        WindowFunctionToolTip = _localizationService.GetString("Spectrum_WindowFunctionTooltip");
        ChannelToolTip = _localizationService.GetString("Spectrum_ChannelTooltip");
        RangeToolTip = _localizationService.GetString("Spectrum_RangeTooltip");
        GammaToolTip = _localizationService.GetString("Spectrum_GammaTooltip");
        PaletteToolTip = _localizationService.GetString("Spectrum_PaletteTooltip");
        PaletteAuroraText = GetPaletteDisplayName(SpectrumPalette.Aurora);
        PaletteMakoText = GetPaletteDisplayName(SpectrumPalette.Mako);
        PalettePhoenixText = GetPaletteDisplayName(SpectrumPalette.Phoenix);
        PaletteInfernoText = GetPaletteDisplayName(SpectrumPalette.Inferno);
        CodecLabel = _localizationService.GetString("Spectrum_Codec");
        SampleRateLabel = _localizationService.GetString("Spectrum_SampleRate");
        BitDepthLabel = _localizationService.GetString("Spectrum_BitDepth");
        BitrateLabel = _localizationService.GetString("Spectrum_Bitrate");
        ChannelsLabel = _localizationService.GetString("Spectrum_Channels");
        DurationLabel = _localizationService.GetString("Spectrum_Duration");
        FileNameLabel = _localizationService.GetString("Spectrum_FileName");
        MoreActionsText = _localizationService.GetString("Spectrum_MoreActions");
        ExportImageText = _localizationService.GetString("Spectrum_ExportImage");
        CopyImageText = _localizationService.GetString("Spectrum_CopyImage");
        SaveImageText = _localizationService.GetString("Spectrum_SaveImage");
        FrequencyAxisLabel = _localizationService.GetString("Spectrum_Frequency");
        TimeAxisLabel = _localizationService.GetString("Spectrum_Time");
        LevelAxisLabel = _localizationService.GetString("Spectrum_Level");
        FftSizeLabel = _localizationService.GetString("Spectrum_FftWindow");
        ChannelLabel = _localizationService.GetString("Spectrum_Channel");
        ChannelMixText = _localizationService.GetString("Spectrum_ChannelMix");
        ChannelLeftText = _localizationService.GetString("Spectrum_ChannelLeft");
        ChannelRightText = _localizationService.GetString("Spectrum_ChannelRight");
        ImageCopiedText = _localizationService.GetString("Spectrum_ImageCopied");
        CopyImageFailedText = _localizationService.GetString("Spectrum_CopyImageFailed");
        ImageSavedText = _localizationService.GetString("Spectrum_ImageSaved");
        SaveImageFailedText = _localizationService.GetString("Spectrum_SaveImageFailed");
        ModeNormalText = _localizationService.GetString("Spectrum_ModeNormal");
        ModeDetailedText = _localizationService.GetString("Spectrum_ModeDetailed");
        ModeFastText = _localizationService.GetString("Spectrum_ModeFast");
        ModeCustomText = _localizationService.GetString("Spectrum_ModeCustom");
        ModeToolTip = _localizationService.GetString("Spectrum_ModeTooltip");
        OnPropertyChanged(nameof(SelectedChannelDisplayText));
        OnPropertyChanged(nameof(SelectedRangeDisplayText));
        OnPropertyChanged(nameof(SelectedGammaDisplayText));
        UpdateModeDisplayText();
        UpdateFftParamsText();
        if (IsBusy)
        {
            StatusText = _localizationService.GetString("Spectrum_Analyzing");
        }
        else if (!HasResult && !HasError)
        {
            StatusText = string.Empty;
        }
    }

    partial void OnSelectedFftSizeChanged(int value)
    {
        UpdateFftParamsText();
        if (_suppressOptionRecompute) return;
        if (HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            _ = RecomputeAsync();
        }
    }

    partial void OnSelectedChannelModeChanged(SpectrumChannelMode value)
    {
        OnPropertyChanged(nameof(SelectedChannelDisplayText));
        UpdateFftParamsText();
        if (_suppressOptionRecompute) return;
        _preferredChannelMode = value;
        if (HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            _ = RecomputeAsync();
        }
    }

    partial void OnSelectedMinDbChanged(double value)
    {
        OnPropertyChanged(nameof(SelectedRangeDisplayText));
        DbMinLabel = FormatDb(value) + " dB";
        UpdateFftParamsText();
        if (!_suppressModeTracking) SyncModePresetFromCurrentValues();
        if (_suppressOptionRecompute) return;
        if (HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            _ = RecomputeAsync();
        }
    }

    partial void OnSelectedGammaChanged(double value)
    {
        OnPropertyChanged(nameof(SelectedGammaDisplayText));
        UpdateFftParamsText();
        if (!_suppressModeTracking) SyncModePresetFromCurrentValues();
        if (_suppressOptionRecompute) return;
        if (HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            _ = RecomputeAsync();
        }
    }

    partial void OnSelectedPaletteChanged(SpectrumPalette value)
    {
        LevelLegendBrush = BuildPaletteGradient(value);
        SelectedPaletteBrush = BuildPaletteSwatchBrush(value);
        UpdateFftParamsText();
        if (_suppressOptionRecompute) return;
        if (HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            _ = RecomputeAsync();
        }
    }

    private static LinearGradientBrush BuildPaletteGradient(SpectrumPalette palette)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative)
        };
        var stops = SpectrumPalettes.GetStops(palette);
        for (var i = stops.Count - 1; i >= 0; i--)
        {
            var stop = stops[i];
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(stop.R, stop.G, stop.B), 1.0 - stop.Offset));
        }
        return brush;
    }

    private void UpdateModeDisplayText() => SelectedModeDisplayText = GetModeDisplayName(_selectedModePreset);

    private string GetModeDisplayName(SpectrumViewModePreset preset) => preset switch
    {
        SpectrumViewModePreset.Normal => ModeNormalText,
        SpectrumViewModePreset.Detailed => ModeDetailedText,
        SpectrumViewModePreset.Fast => ModeFastText,
        _ => ModeCustomText
    };

    private static (double MinDb, double Gamma) GetModePresetValues(SpectrumViewModePreset preset) => preset switch
    {
        SpectrumViewModePreset.Normal => (-90.0, 1.0),
        SpectrumViewModePreset.Detailed => (-120.0, 1.5),
        SpectrumViewModePreset.Fast => (-80.0, 1.0),
        _ => (-100.0, 1.0)
    };

    private static bool TryParseModePreset(object? value, out SpectrumViewModePreset preset)
    {
        if (value is SpectrumViewModePreset p) { preset = p; return true; }
        return Enum.TryParse(value?.ToString(), ignoreCase: true, out preset);
    }

    private void SyncModePresetFromCurrentValues()
    {
        if (MatchesModePreset(SpectrumViewModePreset.Normal, SelectedMinDb, SelectedGamma)) _selectedModePreset = SpectrumViewModePreset.Normal;
        else if (MatchesModePreset(SpectrumViewModePreset.Detailed, SelectedMinDb, SelectedGamma)) _selectedModePreset = SpectrumViewModePreset.Detailed;
        else if (MatchesModePreset(SpectrumViewModePreset.Fast, SelectedMinDb, SelectedGamma)) _selectedModePreset = SpectrumViewModePreset.Fast;
        else _selectedModePreset = SpectrumViewModePreset.Custom;
        UpdateModeDisplayText();
    }

    private static bool MatchesModePreset(SpectrumViewModePreset preset, double minDb, double gamma)
    {
        var (pMinDb, pGamma) = GetModePresetValues(preset);
        return Math.Abs(minDb - pMinDb) < 0.001 && Math.Abs(gamma - pGamma) < 0.001;
    }

    private void ApplyModePreset(SpectrumViewModePreset preset)
    {
        var (minDb, gamma) = GetModePresetValues(preset);
        var minChanged = Math.Abs(SelectedMinDb - minDb) > 0.001;
        var gammaChanged = Math.Abs(SelectedGamma - gamma) > 0.001;
        _suppressModeTracking = true;
        _suppressOptionRecompute = true;
        try
        {
            if (minChanged) SelectedMinDb = minDb;
            if (gammaChanged) SelectedGamma = gamma;
            _selectedModePreset = preset;
            UpdateModeDisplayText();
        }
        finally
        {
            _suppressOptionRecompute = false;
            _suppressModeTracking = false;
        }
        if ((minChanged || gammaChanged) && HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            _ = RecomputeAsync();
        }
    }

    private static LinearGradientBrush BuildPaletteSwatchBrush(SpectrumPalette palette)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative)
        };
        foreach (var stop in SpectrumPalettes.GetStops(palette))
        {
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(stop.R, stop.G, stop.B), stop.Offset));
        }
        return brush;
    }

    private string GetPaletteDisplayName(SpectrumPalette palette)
        => _localizationService.GetString(palette switch
        {
            SpectrumPalette.Mako => "Spectrum_PaletteMako",
            SpectrumPalette.Phoenix => "Spectrum_PalettePhoenix",
            SpectrumPalette.Inferno => "Spectrum_PaletteInferno",
            _ => "Spectrum_PaletteAurora"
        });

    partial void OnIsStereoSourceChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSelectLeftRight));
        SetChannelCommand.NotifyCanExecuteChanged();
        CycleChannelCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasFileLoadedChanged(bool value)
    {
        SetFftSizeCommand.NotifyCanExecuteChanged();
        SetChannelCommand.NotifyCanExecuteChanged();
        SetMinDbCommand.NotifyCanExecuteChanged();
        SetGammaCommand.NotifyCanExecuteChanged();
        SetPaletteCommand.NotifyCanExecuteChanged();
        SetModeCommand.NotifyCanExecuteChanged();
        CycleFftSizeCommand.NotifyCanExecuteChanged();
        CycleChannelCommand.NotifyCanExecuteChanged();
        CycleMinDbCommand.NotifyCanExecuteChanged();
        CycleGammaCommand.NotifyCanExecuteChanged();
        CycleModeCommand.NotifyCanExecuteChanged();
        CyclePaletteCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Cancel()
    {
        var cts = _computeCts;
        if (cts is null) return;
        _ = Task.Run(() =>
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }, CancellationToken.None);
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task SetFftSizeAsync(object? size)
    {
        var parsed = size switch
        {
            int i => i,
            string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) => i,
            _ => 0
        };
        if (Array.IndexOf(SpectrumAnalysisOptions.SupportedFftSizes, parsed) < 0) return Task.CompletedTask;
        if (SelectedFftSize == parsed) return Task.CompletedTask;
        SelectedFftSize = parsed; // triggers recompute via OnSelectedFftSizeChanged
        return Task.CompletedTask;
    }

    private bool CanRecompute() => HasFileLoaded && !string.IsNullOrWhiteSpace(_currentFilePath);

    [RelayCommand(CanExecute = nameof(CanSetChannel))]
    private Task SetChannelAsync(object? mode)
    {
        var modeStr = mode?.ToString();
        if (!Enum.TryParse<SpectrumChannelMode>(modeStr, ignoreCase: true, out var parsed)) return Task.CompletedTask;
        if (parsed != SpectrumChannelMode.Mix && !IsStereoSource) return Task.CompletedTask;
        if (SelectedChannelMode == parsed) return Task.CompletedTask;
        SelectedChannelMode = parsed; // triggers recompute via OnSelectedChannelModeChanged
        return Task.CompletedTask;
    }

    private bool CanSetChannel(object? mode) => HasFileLoaded;

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task SetMinDbAsync(object? value)
    {
        var parsed = value switch
        {
            double d => d,
            float f => f,
            int i => i,
            string s when double.TryParse(s, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d) => d,
            _ => double.NaN
        };
        if (double.IsNaN(parsed) || Array.IndexOf(SpectrumAnalysisOptions.SupportedMinDbValues, parsed) < 0) return Task.CompletedTask;
        if (Math.Abs(SelectedMinDb - parsed) < 0.001) return Task.CompletedTask;
        SelectedMinDb = parsed; // triggers recompute via OnSelectedMinDbChanged
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task SetGammaAsync(object? value)
    {
        var parsed = value switch
        {
            double d => d,
            float f => f,
            string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => double.NaN
        };
        if (double.IsNaN(parsed) || Array.IndexOf(SpectrumAnalysisOptions.SupportedGammaValues, parsed) < 0) return Task.CompletedTask;
        if (Math.Abs(SelectedGamma - parsed) < 0.001) return Task.CompletedTask;
        SelectedGamma = parsed; // triggers recompute via OnSelectedGammaChanged
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task SetPaletteAsync(object? value)
    {
        if (!Enum.TryParse<SpectrumPalette>(value?.ToString(), ignoreCase: true, out var parsed)) return Task.CompletedTask;
        if (Array.IndexOf(SpectrumPalettes.Supported, parsed) < 0) return Task.CompletedTask;
        if (SelectedPalette == parsed) return Task.CompletedTask;
        SelectedPalette = parsed; // triggers recompute via OnSelectedPaletteChanged
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task CycleFftSizeAsync()
    {
        var sizes = SpectrumAnalysisOptions.SupportedFftSizes;
        var idx = Array.IndexOf(sizes, SelectedFftSize);
        var next = sizes[(idx + 1 + sizes.Length) % sizes.Length];
        SelectedFftSize = next;
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task CycleChannelAsync()
    {
        if (!IsStereoSource)
        {
            if (SelectedChannelMode != SpectrumChannelMode.Mix)
            {
                SelectedChannelMode = SpectrumChannelMode.Mix;
            }
            return Task.CompletedTask;
        }

        SelectedChannelMode = SelectedChannelMode switch
        {
            SpectrumChannelMode.Mix => SpectrumChannelMode.Left,
            SpectrumChannelMode.Left => SpectrumChannelMode.Right,
            _ => SpectrumChannelMode.Mix
        };
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task CycleMinDbAsync()
    {
        var values = SpectrumAnalysisOptions.SupportedMinDbValues;
        var idx = Array.IndexOf(values, SelectedMinDb);
        SelectedMinDb = values[(idx + 1 + values.Length) % values.Length];
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task CycleGammaAsync()
    {
        var values = SpectrumAnalysisOptions.SupportedGammaValues;
        var idx = Array.IndexOf(values, SelectedGamma);
        SelectedGamma = values[(idx + 1 + values.Length) % values.Length];
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task SetModeAsync(object? mode)
    {
        if (!TryParseModePreset(mode, out var preset)) return Task.CompletedTask;
        if (preset == SpectrumViewModePreset.Custom) { _selectedModePreset = SpectrumViewModePreset.Custom; UpdateModeDisplayText(); return Task.CompletedTask; }
        ApplyModePreset(preset);
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task CycleModeAsync()
    {
        var next = _selectedModePreset switch
        {
            SpectrumViewModePreset.Normal => SpectrumViewModePreset.Detailed,
            SpectrumViewModePreset.Detailed => SpectrumViewModePreset.Fast,
            SpectrumViewModePreset.Fast => SpectrumViewModePreset.Normal,
            _ => SpectrumViewModePreset.Normal
        };
        ApplyModePreset(next);
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRecompute))]
    private Task CyclePaletteAsync()
    {
        var palettes = SpectrumPalettes.Supported;
        var idx = Array.IndexOf(palettes, SelectedPalette);
        SelectedPalette = palettes[(idx + 1 + palettes.Length) % palettes.Length];
        return Task.CompletedTask;
    }

    public void RequestOpenFile(Action<string> onPicked) => _openFileRequested = onPicked;
    private Action<string>? _openFileRequested;

    public void NotifyFilePicked(string path) => _openFileRequested?.Invoke(path);

    public void SetExportNotice(string message, bool isError)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        Dispatcher.UIThread.Post(async () =>
        {
            ExportNoticeText = message;
            IsExportNoticeError = isError;
            HasExportNotice = true;
            try
            {
                await Task.Delay(2600);
            }
            catch
            {
                return;
            }

            if (ExportNoticeText == message)
            {
                HasExportNotice = false;
                ExportNoticeText = string.Empty;
                IsExportNoticeError = false;
            }
        });
    }

    public async Task AnalyzeFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !IsSupportedAudioFile(filePath) || !File.Exists(filePath))
        {
            return;
        }

        Cancel();
        _analysisCts?.Dispose();
        _analysisCts = new CancellationTokenSource();
        var ct = _analysisCts.Token;
        _currentFilePath = filePath;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsBusy = true;
            HasError = false;
            ErrorText = string.Empty;
            HasExportNotice = false;
            ExportNoticeText = string.Empty;
            IsExportNoticeError = false;
            HasFileLoaded = true;
            Progress = 0;
            IsIndeterminateProgress = false;
            StatusText = _localizationService.GetString("Spectrum_Analyzing");
            DbMaxLabel = FormatDb(0.0) + " dB";
            DbMinLabel = FormatDb(SelectedMinDb) + " dB";
            UpdateFftParamsText();
        });

        await RunAnalysisAsync(filePath, fullDecode: true, ct);
    }

    private async Task RecomputeAsync()
    {
        if (string.IsNullOrWhiteSpace(_currentFilePath)) return;
        var token = _analysisCts?.Token ?? CancellationToken.None;
        if (token.IsCancellationRequested) token = CancellationToken.None;
        await RunAnalysisAsync(_currentFilePath, fullDecode: false, token);
    }

    private async Task RunAnalysisAsync(string filePath, bool fullDecode, CancellationToken outerCt)
    {
        CancellationTokenSource computeCts;
        lock (_computeLock)
        {
            try { _computeCts?.Cancel(); } catch (ObjectDisposedException) { }
            _computeCts?.Dispose();
            _computeCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            computeCts = _computeCts;
        }

        var ct = computeCts.Token;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsBusy = true;
            HasError = false;
            ErrorText = string.Empty;
            Progress = fullDecode ? 0 : 0.55;
            StatusText = _localizationService.GetString("Spectrum_Analyzing");
        });

        try
        {
            var options = new SpectrumAnalysisOptions
            {
                FftSize = SelectedFftSize,
                WindowFunction = "Hann",
                Channel = SelectedChannelMode,
                MinDb = SelectedMinDb,
                MaxDb = 0.0,
                Gamma = SelectedGamma,
                Palette = SelectedPalette
            };

            var progress = new Progress<double>(p =>
            {
                if (!IsActive) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!IsActive) return;
                    Progress = Math.Clamp(p, 0, 1);
                });
            });

            var result = await _spectrumService.AnalyzeAsync(filePath, options, progress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (result.IsCancelled)
                {
                    StatusText = _localizationService.GetString("Spectrum_Cancelled");
                    HasResult = SpectrogramImage is not null;
                    return;
                }

                if (!string.IsNullOrEmpty(result.ErrorKey) || result.Spectrogram is null)
                {
                    HasError = true;
                    var msg = !string.IsNullOrEmpty(result.ErrorKey)
                        ? _localizationService.GetString(result.ErrorKey)
                        : _localizationService.GetString("Spectrum_ErrorAnalysisFailed");
                    if (!string.IsNullOrWhiteSpace(result.ErrorDetail))
                    {
                        msg = msg + " " + result.ErrorDetail;
                    }
                    ErrorText = msg;
                    StatusText = string.Empty;
                    HasResult = false;
                    if (result.FileInfo is not null)
                    {
                        ApplyFileInfo(result.FileInfo);
                    }
                    return;
                }

                if (result.FileInfo is not null)
                {
                    ApplyFileInfo(result.FileInfo);
                }

                var applied = result.AppliedOptions ?? options.Normalize(result.FileInfo?.Channels ?? 1);

                SpectrogramImage = CreateBitmap(result.Spectrogram);
                ApplyAxisLabels(result.Spectrogram, result.FileInfo);
                AnalysisParamsText = BuildParamsText(applied);
                HasResult = true;
                StatusText = string.Empty;
                Progress = 1;
                UpdateFftParamsText();
                SetFftSizeCommand.NotifyCanExecuteChanged();
                SetChannelCommand.NotifyCanExecuteChanged();
                SetMinDbCommand.NotifyCanExecuteChanged();
                SetGammaCommand.NotifyCanExecuteChanged();
                SetModeCommand.NotifyCanExecuteChanged();
                CycleFftSizeCommand.NotifyCanExecuteChanged();
                CycleChannelCommand.NotifyCanExecuteChanged();
                CycleMinDbCommand.NotifyCanExecuteChanged();
                CycleGammaCommand.NotifyCanExecuteChanged();
                CycleModeCommand.NotifyCanExecuteChanged();
                CyclePaletteCommand.NotifyCanExecuteChanged();
            });
        }
        catch (OperationCanceledException)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (SpectrogramImage is not null)
                {
                    HasResult = true;
                    StatusText = string.Empty;
                }
                else
                {
                    StatusText = _localizationService.GetString("Spectrum_Cancelled");
                }
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                HasError = true;
                ErrorText = _localizationService.GetString("Spectrum_ErrorAnalysisFailed") + " " + ex.Message;
                StatusText = string.Empty;
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsBusy = false);
        }
    }

    private string GetChannelShortLabel(SpectrumChannelMode mode) => mode switch
    {
        SpectrumChannelMode.Left => _localizationService.GetString("Spectrum_ChannelLeftShort"),
        SpectrumChannelMode.Right => _localizationService.GetString("Spectrum_ChannelRightShort"),
        _ => _localizationService.GetString("Spectrum_ChannelMixShort")
    };

    public string GetChannelDisplayLabel(SpectrumChannelMode mode) => mode switch
    {
        SpectrumChannelMode.Left => _localizationService.GetString("Spectrum_ChannelLeft"),
        SpectrumChannelMode.Right => _localizationService.GetString("Spectrum_ChannelRight"),
        _ => _localizationService.GetString("Spectrum_ChannelMix")
    };

    public string SelectedChannelDisplayText => GetChannelDisplayLabel(SelectedChannelMode);

    private string BuildParamsText(SpectrumAnalysisOptions options)
    {
        var ch = GetChannelShortLabel(options.Channel);
        return string.Format(CultureInfo.InvariantCulture, "W:{0}  F:{1}  C:{2}  R:{3}  Y:{4}  P:{5}", options.FftSize, options.WindowFunction, ch, FormatDb(options.MinDb), FormatGamma(options.Gamma), GetPaletteDisplayName(options.Palette));
    }

    private void UpdateFftParamsText()
    {
        if (!HasFileLoaded)
        {
            FftParamsText = string.Empty;
            return;
        }

        FftParamsText = BuildParamsText(new SpectrumAnalysisOptions
        {
            FftSize = SelectedFftSize,
            WindowFunction = "Hann",
            Channel = SelectedChannelMode,
            MinDb = SelectedMinDb,
            MaxDb = 0.0,
            Gamma = SelectedGamma,
            Palette = SelectedPalette
        });
    }

    public static string FormatDb(double db) => db.ToString("0", CultureInfo.InvariantCulture);

    public static string FormatGamma(double gamma)
    {
        if (Math.Abs(gamma - Math.Round(gamma)) < 0.001) return gamma.ToString("0.0", CultureInfo.InvariantCulture);
        return gamma.ToString("0.##", CultureInfo.InvariantCulture).Replace(',', '.');
    }

    private void ApplyFileInfo(AudioFileInfo info)
    {
        FileNameText = string.IsNullOrWhiteSpace(info.FileName) ? FileNameText : info.FileName;
        FilePathText = string.IsNullOrWhiteSpace(info.FilePath) ? FilePathText : info.FilePath;
        var fmt = info.FormatName ?? string.Empty;
        CodecText = FormatCodecDisplay(info);
        FormatText = fmt;
        SampleRateText = info.SampleRate > 0
            ? string.Format(CultureInfo.CurrentCulture, "{0:N0} Hz", info.SampleRate)
            : "-";
        BitDepthText = (!IsLossy(info) && info.BitsPerSample > 0)
            ? string.Format(CultureInfo.CurrentCulture, "{0}-bit", info.BitsPerSample)
            : "-";
        BitrateText = info.BitrateKbps > 0
            ? string.Format(CultureInfo.CurrentCulture, "{0:N0} kbps", info.BitrateKbps)
            : "-";
        ChannelsText = info.Channels switch
        {
            1 => _localizationService.GetString("Spectrum_Mono"),
            2 => _localizationService.GetString("Spectrum_Stereo"),
            > 2 => string.Format(CultureInfo.CurrentCulture, "{0} ch", info.Channels),
            _ => "-"
        };
        DurationText = info.Duration > TimeSpan.Zero ? FormatDuration(info.Duration) : "-";
        IsStereoSource = info.Channels > 1;
        _suppressOptionRecompute = true;
        SelectedChannelMode = IsStereoSource ? _preferredChannelMode : SpectrumChannelMode.Mix;
        _suppressOptionRecompute = false;
        UpdateFftParamsText();
    }

    private static string FormatCodecDisplay(AudioFileInfo info)
    {
        var rawCodec = (info.CodecName ?? string.Empty).Trim();
        var rawFmt = (info.FormatName ?? string.Empty).Trim();
        var c = rawCodec.ToUpperInvariant();

        if (c.StartsWith("PCM_", StringComparison.Ordinal) || c.StartsWith("PCM ", StringComparison.Ordinal) || c == "PCM")
        {
            var isFloat = c.Contains("F32", StringComparison.Ordinal) || c.Contains("F64", StringComparison.Ordinal) || c.Contains("FLOAT", StringComparison.Ordinal);
            var bits = 0;
            if (c.Contains("64", StringComparison.Ordinal)) bits = 64;
            else if (c.Contains("32", StringComparison.Ordinal)) bits = 32;
            else if (c.Contains("24", StringComparison.Ordinal)) bits = 24;
            else if (c.Contains("16", StringComparison.Ordinal)) bits = 16;
            else if (c.Contains('8')) bits = 8;
            if (bits <= 0 && info.BitsPerSample > 0) bits = info.BitsPerSample;

            if (bits > 0)
            {
                return isFloat ? $"PCM {bits}-bit float" : $"PCM {bits}-bit";
            }

            return "PCM";
        }

        if (string.IsNullOrWhiteSpace(rawCodec))
        {
            if (!string.IsNullOrWhiteSpace(rawFmt)) return rawFmt;
            var ext = Path.GetExtension(info.FilePath ?? info.FileName ?? string.Empty).TrimStart('.').ToUpperInvariant();
            return string.IsNullOrWhiteSpace(ext) ? "-" : ext;
        }

        return c switch
        {
            "FLAC" => "FLAC",
            "MP3" => "MP3",
            "ALAC" => "ALAC",
            "AAC" => "AAC",
            "OPUS" => "Opus",
            "VORBIS" => "Vorbis",
            "WMAV1" or "WMAV2" or "WMAPRO" or "WMALOSSLESS" or "WMA" => "WMA",
            "APE" => "APE",
            "WV" or "WAVPACK" => "WavPack",
            "DSD_LSBF" or "DSD_MSBF" or "DSD_LSBF_PLANAR" or "DSD_MSBF_PLANAR" => "DSD",
            _ => rawCodec
        };
    }

    private static bool IsLossy(AudioFileInfo info)
    {
        var ext = Path.GetExtension(info.FilePath ?? info.FileName ?? string.Empty);
        var codec = info.CodecName ?? string.Empty;
        var fmt = info.FormatName ?? string.Empty;

        return ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".aac", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".m4a", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".opus", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".wma", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".webm", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".weba", StringComparison.OrdinalIgnoreCase)
            || codec.Contains("mp3", StringComparison.OrdinalIgnoreCase)
            || codec.Contains("mpeg", StringComparison.OrdinalIgnoreCase)
            || codec.Contains("aac", StringComparison.OrdinalIgnoreCase)
            || codec.Contains("opus", StringComparison.OrdinalIgnoreCase)
            || codec.Contains("vorbis", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("mp3", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("ogg", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("opus", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("aac", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("m4a", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("wma", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("webm", StringComparison.OrdinalIgnoreCase)
            || fmt.Contains("matroska", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private void ApplyAxisLabels(SpectrogramData data, AudioFileInfo? info)
    {
        var maxFreq = data.MaxFrequency;
        SpectrogramMaxFrequency = maxFreq;
        FreqTopLabel = FormatFreq(maxFreq);
        FreqBottomLabel = "0 Hz";
        DbMaxLabel = FormatDb(data.MaxDb) + " dB";
        DbMinLabel = FormatDb(data.MinDb) + " dB";

        var dur = data.DurationSeconds > 0
            ? TimeSpan.FromSeconds(data.DurationSeconds)
            : (info?.Duration.TotalSeconds > 0 ? info.Duration : TimeSpan.Zero);
        if (dur > TimeSpan.Zero)
        {
            DurationText = FormatDuration(dur);
        }
        SpectrogramDurationSeconds = Math.Max(0, dur.TotalSeconds);
        TimeStartLabel = "0:00";
        TimeEndLabel = dur > TimeSpan.Zero ? FormatDuration(dur) : string.Empty;
    }

    private static string FormatFreq(double hz)
    {
        if (hz >= 1000)
        {
            var khz = hz / 1000.0;
            return khz >= 10
                ? string.Format(CultureInfo.InvariantCulture, "{0:0} kHz", khz)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.#} kHz", khz);
        }
        return string.Format(CultureInfo.InvariantCulture, "{0:0} Hz", hz);
    }

    private static WriteableBitmap? CreateBitmap(SpectrogramData data)
    {
        if (data.Width <= 0 || data.Height <= 0 || data.PixelsBgra.Length == 0)
        {
            return null;
        }

        var bitmap = new WriteableBitmap(
            new PixelSize(data.Width, data.Height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Opaque);

        using (var fb = bitmap.Lock())
        {
            var srcStride = data.Width * 4;
            var dstStride = fb.RowBytes;
            var height = data.Height;
            if (srcStride == dstStride)
            {
                var expected = srcStride * height;
                var count = Math.Min(expected, data.PixelsBgra.Length);
                Marshal.Copy(data.PixelsBgra, 0, fb.Address, count);
            }
            else
            {
                for (var y = 0; y < height; y++)
                {
                    var srcOffset = y * srcStride;
                    var dst = IntPtr.Add(fb.Address, y * dstStride);
                    var count = Math.Min(srcStride, data.PixelsBgra.Length - srcOffset);
                    if (count <= 0) break;
                    Marshal.Copy(data.PixelsBgra, srcOffset, dst, count);
                }
            }
        }

        return bitmap;
    }

    public void Dispose()
    {
        try { _analysisCts?.Cancel(); } catch (ObjectDisposedException) { }
        try { _computeCts?.Cancel(); } catch (ObjectDisposedException) { }
        _analysisCts?.Dispose();
        _computeCts?.Dispose();
        _analysisCts = null;
        _computeCts = null;
        GC.SuppressFinalize(this);
    }
}








