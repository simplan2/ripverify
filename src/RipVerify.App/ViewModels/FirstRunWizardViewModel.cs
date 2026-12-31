namespace RipVerify.App.ViewModels;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using RipVerify.Core.Services;
using Serilog;

public partial class FirstRunWizardViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IVerificationPreflightService _preflightService;

    private string? _cueToolsStatusKey;
    private string? _cueToolsStatusArgument;
    private bool _isFinishing;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _welcomeText = string.Empty;

    [ObservableProperty]
    private string _languageText = string.Empty;

    [ObservableProperty]
    private string _languageHelpText = string.Empty;

    [ObservableProperty]
    private int _selectedLanguageIndex;

    [ObservableProperty]
    private string _englishText = string.Empty;

    [ObservableProperty]
    private string _spanishText = string.Empty;

    [ObservableProperty]
    private string _cueToolsText = string.Empty;

    [ObservableProperty]
    private string _cueToolsDescriptionText = string.Empty;

    [ObservableProperty]
    private string _cueToolsPathLabelText = string.Empty;

    [ObservableProperty]
    private string _cueToolsPathPlaceholderText = string.Empty;

    [ObservableProperty]
    private string _browseText = string.Empty;

    [ObservableProperty]
    private string _cueToolsPath = string.Empty;

    [ObservableProperty]
    private string _cueToolsStatusText = string.Empty;

    [ObservableProperty]
    private bool _hasCueToolsStatus;

    [ObservableProperty]
    private string _finishErrorText = string.Empty;

    [ObservableProperty]
    private bool _hasFinishError;

    [ObservableProperty]
    private string _finishText = string.Empty;

    public event EventHandler? Completed;

    public string SelectedLanguage => SelectedLanguageIndex == 1 ? "es" : "en";

    public FirstRunWizardViewModel(
        ISettingsService settingsService,
        ILocalizationService localizationService,
        IVerificationPreflightService preflightService)
    {
        _settingsService = settingsService;
        _localizationService = localizationService;
        _preflightService = preflightService;

        UpdateStrings();
        _localizationService.LanguageChanged += (_, _) => UpdateStrings();
        SelectedLanguageIndex = _localizationService.CurrentLanguage == "es" ? 1 : 0;
        CueToolsPath = _settingsService.Current.CueToolsPath ?? string.Empty;
        _ = ValidateCueToolsAsync();
    }

    private void UpdateStrings()
    {
        Title = _localizationService.GetString("FirstRunTitle");
        WelcomeText = _localizationService.GetString("FirstRunWelcome");
        LanguageText = _localizationService.GetString("FirstRunLanguage");
        LanguageHelpText = _localizationService.GetString("FirstRunLanguageHelp");
        EnglishText = _localizationService.GetString("CommonEnglish");
        SpanishText = _localizationService.GetString("CommonSpanish");
        CueToolsText = _localizationService.GetString("FirstRunCueTools");
        CueToolsDescriptionText = _localizationService.GetString("FirstRunCueToolsDescription");
        CueToolsPathLabelText = _localizationService.GetString("FirstRunCueToolsPath");
        CueToolsPathPlaceholderText = _localizationService.GetString("FirstRunCueToolsPlaceholder");
        BrowseText = _localizationService.GetString("FirstRunBrowse");
        FinishText = _localizationService.GetString("FirstRunFinish");
        if (HasFinishError) FinishErrorText = _localizationService.GetString("FirstRunSaveFailed");
        ApplyCueToolsStatus();
    }

    partial void OnSelectedLanguageIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedLanguage));
        _localizationService.SetLanguage(SelectedLanguage);
    }

    [RelayCommand]
    private async Task SetCueToolsPathAsync()
    {
        var topLevel = TopLevel.GetTopLevel(
            Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
                ? desktop.MainWindow
                : null);

        if (topLevel is null) return;

        var windowTitle = _localizationService.GetString("SelectExecutable");
        var filterName = _localizationService.GetString("ExecutableFiles");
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

        if (files.Count == 0 || files[0] is null) return;

        CueToolsPath = files[0].Path.LocalPath;
        await ValidateCueToolsAsync();
    }

    [RelayCommand]
    private async Task FinishAsync()
    {
        if (_isFinishing) return;
        _isFinishing = true;
        HasFinishError = false;

        _localizationService.SetLanguage(SelectedLanguage);

        var current = _settingsService.Current;
        var settings = new AppSettings
        {
            CueToolsPath = CueToolsPath?.Trim() ?? string.Empty,
            DefaultLanguage = SelectedLanguage == "es" ? "es" : "en",
            FirstRunCompleted = true,
            LastMode = current.LastMode,
            VerificationConcurrency = current.VerificationConcurrency,
            SpectrumPalette = current.SpectrumPalette,
            SpectrumMode = current.SpectrumMode
        };

        try
        {
            await _settingsService.SaveAsync(settings);
            Dispatcher.UIThread.Post(
                () => Completed?.Invoke(this, EventArgs.Empty),
                DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save first-run settings");
            FinishErrorText = _localizationService.GetString("FirstRunSaveFailed");
            HasFinishError = true;
        }
        finally
        {
            _isFinishing = false;
        }
    }

    private async Task ValidateCueToolsAsync()
    {
        var preflight = await _preflightService.CheckAsync(Array.Empty<string>()).ConfigureAwait(true);
        var error = preflight.Issues.FirstOrDefault(
            issue => issue.Severity == VerificationPreflightSeverity.Error);

        if (error is null)
        {
            _cueToolsStatusKey = "FirstRunCueToolsReady";
            _cueToolsStatusArgument = null;
        }
        else
        {
            _cueToolsStatusKey = error.Key;
            _cueToolsStatusArgument = error.Argument;
        }

        ApplyCueToolsStatus();
    }

    private void ApplyCueToolsStatus()
    {
        if (_cueToolsStatusKey is null)
        {
            CueToolsStatusText = string.Empty;
            HasCueToolsStatus = false;
            return;
        }

        var text = _localizationService.GetString(_cueToolsStatusKey);
        CueToolsStatusText = string.IsNullOrWhiteSpace(_cueToolsStatusArgument)
            ? text
            : string.Format(CultureInfo.CurrentCulture, text, _cueToolsStatusArgument);
        HasCueToolsStatus = true;
    }
}
