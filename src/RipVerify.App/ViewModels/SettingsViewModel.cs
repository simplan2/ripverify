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
    private string _languageLabel = string.Empty;

    [ObservableProperty]
    private string _browseText = string.Empty;

    [ObservableProperty]
    private string _cueToolsPathPlaceholder = string.Empty;

    [ObservableProperty]
    private string _saveText = string.Empty;

    [ObservableProperty]
    private string _resetText = string.Empty;

    [ObservableProperty]
    private string _backText = string.Empty;

    [ObservableProperty]
    private string _englishText = string.Empty;

    [ObservableProperty]
    private string _spanishText = string.Empty;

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
    }

    private void UpdateStrings()
    {
        Title = _localizationService.GetString("SettingsTitle");
        CueToolsPathLabel = _localizationService.GetString("SettingsCueToolsPath");
        LanguageLabel = _localizationService.GetString("SettingsLanguage");
        BrowseText = _localizationService.GetString("SettingsBrowse");
        CueToolsPathPlaceholder = _localizationService.GetString("SettingsCueToolsPlaceholder");
        SaveText = _localizationService.GetString("SettingsSave");
        ResetText = _localizationService.GetString("SettingsReset");
        BackText = _localizationService.GetString("SettingsBack");
        EnglishText = _localizationService.GetString("CommonEnglish");
        SpanishText = _localizationService.GetString("CommonSpanish");
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var settings = new AppSettings
        {
            CueToolsPath = CueToolsPath?.Trim() ?? string.Empty,
            DefaultLanguage = DefaultLanguage,
            FirstRunCompleted = _settingsService.Current.FirstRunCompleted,
            LastMode = _settingsService.Current.LastMode
        };

        await _settingsService.SaveAsync(settings);
        Dispatcher.UIThread.Post(() =>
        {
            _localizationService.SetLanguage(settings.DefaultLanguage);
            CloseWindow();
        }, DispatcherPriority.Background);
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
    private void Reset()
    {
        Load();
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
