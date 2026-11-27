namespace RipVerify.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RipVerify.Core.Models;
using RipVerify.Core.Services;

public partial class FirstRunWizardViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly ILocalizationService _localizationService;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _welcomeText = string.Empty;

    [ObservableProperty]
    private string _languageText = string.Empty;

    [ObservableProperty]
    private int _selectedLanguageIndex;

    [ObservableProperty]
    private string _englishText = string.Empty;

    [ObservableProperty]
    private string _spanishText = string.Empty;

    public string SelectedLanguage => SelectedLanguageIndex == 1 ? "es" : "en";

    [ObservableProperty]
    private string _nextText = string.Empty;

    [ObservableProperty]
    private string _backText = string.Empty;

    [ObservableProperty]
    private string _finishText = string.Empty;

    [ObservableProperty]
    private int _currentStep;

    public bool IsFirstStep => CurrentStep == 0;
    public bool IsLastStep => CurrentStep == 1;

    public FirstRunWizardViewModel(ISettingsService settingsService, ILocalizationService localizationService)
    {
        _settingsService = settingsService;
        _localizationService = localizationService;

        UpdateStrings();
        _localizationService.LanguageChanged += (_, _) => UpdateStrings();
        CurrentStep = 0;
        SelectedLanguageIndex = _localizationService.CurrentLanguage == "es" ? 1 : 0;
    }

    private void UpdateStrings()
    {
        Title = _localizationService.GetString("FirstRunTitle");
        WelcomeText = _localizationService.GetString("FirstRunWelcome");
        LanguageText = _localizationService.GetString("FirstRunLanguage");
        EnglishText = _localizationService.GetString("CommonEnglish");
        SpanishText = _localizationService.GetString("CommonSpanish");
        NextText = _localizationService.GetString("FirstRunNext");
        BackText = _localizationService.GetString("FirstRunBack");
        FinishText = _localizationService.GetString("FirstRunFinish");
    }

    partial void OnCurrentStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsFirstStep));
        OnPropertyChanged(nameof(IsLastStep));
    }

    [RelayCommand]
    private void Next()
    {
        if (CurrentStep < 1)
        {
            CurrentStep++;
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (CurrentStep > 0)
        {
            CurrentStep--;
        }
    }

    [RelayCommand]
    private async Task FinishAsync()
    {
        _localizationService.SetLanguage(SelectedLanguage);

        var settings = new AppSettings
        {
            CueToolsPath = _settingsService.Current.CueToolsPath,
            DriveOffset = _settingsService.Current.DriveOffset,
            DefaultLanguage = SelectedLanguage == "es" ? "es" : "en",
            MusicBrainzUserAgent = _settingsService.Current.MusicBrainzUserAgent,
            FirstRunCompleted = true
        };

        await _settingsService.SaveAsync(settings);
    }
}
