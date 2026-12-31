namespace RipVerify.App.ViewModels;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RipVerify.App.Models;
using RipVerify.App.Services;
using RipVerify.Core.Models;
using RipVerify.Core.Services;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly ILocalizationService _localizationService;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _cueToolsPath = string.Empty;

    [ObservableProperty]
    private string _defaultLanguage = "en";

    [ObservableProperty]
    private string _cueToolsPathLabel = string.Empty;

    [ObservableProperty]
    private string _cueToolsPathHint = string.Empty;

    [ObservableProperty]
    private string _languageLabel = string.Empty;

    [ObservableProperty]
    private string _browseText = string.Empty;

    [ObservableProperty]
    private string _cueToolsPathPlaceholder = string.Empty;

    [ObservableProperty]
    private string _saveText = string.Empty;

    [ObservableProperty]
    private string _backText = string.Empty;

    [ObservableProperty]
    private string _englishText = string.Empty;

    [ObservableProperty]
    private string _spanishText = string.Empty;

    [ObservableProperty]
    private string _generalSectionText = string.Empty;

    [ObservableProperty]
    private string _verificationSectionText = string.Empty;

    [ObservableProperty]
    private string _spectrumSectionText = string.Empty;

    [ObservableProperty]
    private string _concurrencyLabel = string.Empty;

    [ObservableProperty]
    private string _concurrencyHint = string.Empty;

    [ObservableProperty]
    private string _spectrumPaletteLabel = string.Empty;

    [ObservableProperty]
    private string _spectrumModeLabel = string.Empty;

    [ObservableProperty]
    private string _restoreDefaultsText = string.Empty;

    [ObservableProperty]
    private int _concurrency = 3;

    [ObservableProperty]
    private SpectrumPalette _selectedPalette = SpectrumPalette.Phoenix;

    [ObservableProperty]
    private string _selectedMode = "Normal";

    public bool IsConcurrency1
    {
        get => Concurrency == 1;
        set { if (value) Concurrency = 1; }
    }

    public bool IsConcurrency2
    {
        get => Concurrency == 2;
        set { if (value) Concurrency = 2; }
    }

    public bool IsConcurrency3
    {
        get => Concurrency == 3;
        set { if (value) Concurrency = 3; }
    }

    public bool IsConcurrency4
    {
        get => Concurrency == 4;
        set { if (value) Concurrency = 4; }
    }

    public List<OptionItem<SpectrumPalette>> PaletteOptions { get; private set; } = new();

    public List<OptionItem<string>> ModeOptions { get; private set; } = new();

    public List<LanguageOption> Languagaes { get; } = new()
    {
        new LanguageOption { Code = "en", DisplayName = "English" },
        new LanguageOption { Code = "es", DisplayName = "Español" }
    };

    public LanguageOption SelectedLanguage
    {
        get => Languagaes.FirstOrDefault(x => x.Code == DefaultLanguage) ?? Languagaes.First();
        set
        {
            if (value is not null)
            {
                DefaultLanguage = value.Code;
                OnPropertyChanged();
            }
        }
    }

    public SettingsViewModel(ISettingsService settingsService, ILocalizationService localizationService)
    {
        _settingsService = settingsService;
        _localizationService = localizationService;

        Load();
        UpdateStrings();
        _localizationService.LanguageChanged += (_, _) => UpdateStrings();
    }

    private void Load()
    {
        var s = _settingsService.Current;
        CueToolsPath = s.CueToolsPath;
        DefaultLanguage = s.DefaultLanguage;
        Concurrency = Math.Clamp(s.VerificationConcurrency, 1, 4);
        SelectedPalette = Enum.TryParse<SpectrumPalette>(s.SpectrumPalette, ignoreCase: true, out var palette) &&
                          Array.Exists(SpectrumPalettes.Supported, p => p == palette)
            ? palette
            : SpectrumPalette.Phoenix;
        SelectedMode = s.SpectrumMode is "Normal" or "Detailed" or "Fast" ? s.SpectrumMode : "Normal";
    }

    private void UpdateStrings()
    {
        Title = _localizationService.GetString("SettingsTitle");
        CueToolsPathLabel = _localizationService.GetString("SettingsCueToolsPath");
        CueToolsPathHint = _localizationService.GetString("SettingsCueToolsHint");
        LanguageLabel = _localizationService.GetString("SettingsLanguage");
        BrowseText = _localizationService.GetString("SettingsBrowse");
        CueToolsPathPlaceholder = _localizationService.GetString("SettingsCueToolsPlaceholder");
        SaveText = _localizationService.GetString("SettingsSave");
        BackText = _localizationService.GetString("SettingsBack");
        EnglishText = _localizationService.GetString("CommonEnglish");
        SpanishText = _localizationService.GetString("CommonSpanish");
        GeneralSectionText = _localizationService.GetString("SettingsSectionGeneral");
        VerificationSectionText = _localizationService.GetString("SettingsSectionVerification");
        SpectrumSectionText = _localizationService.GetString("SettingsSectionSpectrum");
        ConcurrencyLabel = _localizationService.GetString("SettingsConcurrency");
        ConcurrencyHint = _localizationService.GetString("SettingsConcurrencyHint");
        SpectrumPaletteLabel = _localizationService.GetString("SettingsSpectrumPalette");
        SpectrumModeLabel = _localizationService.GetString("SettingsSpectrumMode");
        RestoreDefaultsText = _localizationService.GetString("SettingsRestoreDefaults");

        PaletteOptions = SpectrumPalettes.Supported.Select(p => new OptionItem<SpectrumPalette>(
            p,
            _localizationService.GetString($"Spectrum_Palette{p}"))).ToList();
        ModeOptions = new List<OptionItem<string>>
        {
            new("Normal", _localizationService.GetString("Spectrum_ModeNormal")),
            new("Detailed", _localizationService.GetString("Spectrum_ModeDetailed")),
            new("Fast", _localizationService.GetString("Spectrum_ModeFast"))
        };
        OnPropertyChanged(nameof(PaletteOptions));
        OnPropertyChanged(nameof(ModeOptions));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var settings = new AppSettings
        {
            CueToolsPath = CueToolsPath?.Trim() ?? string.Empty,
            DefaultLanguage = DefaultLanguage,
            FirstRunCompleted = _settingsService.Current.FirstRunCompleted,
            LastMode = _settingsService.Current.LastMode,
            VerificationConcurrency = Math.Clamp(Concurrency, 1, 4),
            SpectrumPalette = SelectedPalette.ToString(),
            SpectrumMode = SelectedMode is "Normal" or "Detailed" or "Fast" ? SelectedMode : "Normal"
        };

        await _settingsService.SaveAsync(settings);
        Dispatcher.UIThread.Post(() =>
        {
            _localizationService.SetLanguage(settings.DefaultLanguage);
            CloseWindow();
        }, DispatcherPriority.Background);
    }

    [RelayCommand]
    private async Task RestoreDefaultsAsync()
    {
        var defaults = _settingsService.GetDefaults();
        var current = _settingsService.Current;

        CueToolsPath = current.CueToolsPath;
        DefaultLanguage = defaults.DefaultLanguage;
        Concurrency = defaults.VerificationConcurrency;
        SelectedPalette = Enum.TryParse<SpectrumPalette>(defaults.SpectrumPalette, ignoreCase: true, out var palette)
            ? palette
            : SpectrumPalette.Phoenix;
        SelectedMode = defaults.SpectrumMode is "Normal" or "Detailed" or "Fast" ? defaults.SpectrumMode : "Normal";

        var settings = new AppSettings
        {
            CueToolsPath = current.CueToolsPath,
            DefaultLanguage = defaults.DefaultLanguage,
            FirstRunCompleted = current.FirstRunCompleted,
            LastMode = current.LastMode,
            VerificationConcurrency = defaults.VerificationConcurrency,
            SpectrumPalette = SelectedPalette.ToString(),
            SpectrumMode = SelectedMode
        };

        await _settingsService.SaveAsync(settings);
        Dispatcher.UIThread.Post(() => _localizationService.SetLanguage(settings.DefaultLanguage), DispatcherPriority.Background);
    }

    [RelayCommand]
    private async Task SetCueToolsPath()
    {
        var path = await PromptUserForExecutableAsync();
        if (path is not null)
        {
            CueToolsPath = path;
        }
    }

    [RelayCommand]
    private void Close()
    {
        CloseWindow();
    }

    private void CloseWindow()
    {
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Windows.FirstOrDefault(w => w.DataContext == this)?.Close();
        }
    }

    partial void OnDefaultLanguageChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedLanguage));
    }

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(IsConcurrency1));
        OnPropertyChanged(nameof(IsConcurrency2));
        OnPropertyChanged(nameof(IsConcurrency3));
        OnPropertyChanged(nameof(IsConcurrency4));
    }

    private async Task<string?> PromptUserForExecutableAsync()
    {
        var topLevel = TopLevel.GetTopLevel(
            Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow : null);

        if (topLevel is null)
        {
            return null;
        }

        var windowTitle = _localizationService.GetString("SelectExecutable") ?? "Select Executable";
        var filterName = _localizationService.GetString("ExecutableFiles") ?? "Executable Files";
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = windowTitle,
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new($"{filterName} (.exe)")
                {
                    Patterns = new List<string> { "*.exe" }
                }
            }
        });

        return files.Count > 0 && files[0] is not null
            ? files[0].Path.LocalPath
            : null;
    }
}

public sealed record OptionItem<T>(T Value, string DisplayName);
