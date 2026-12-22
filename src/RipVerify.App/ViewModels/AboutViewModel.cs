using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RipVerify.Core.Services;
using System.Linq;
using System.Reflection;

namespace RipVerify.App.ViewModels;

public partial class AboutViewModel : ViewModelBase
{
    private readonly ILocalizationService _localizationService;

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _versionLabel = string.Empty;
    [ObservableProperty] private string _companyLabel = string.Empty;
    [ObservableProperty] private string _authorLabel = string.Empty;
    [ObservableProperty] private string _closeText = string.Empty;
    [ObservableProperty] private string _licenseLabel = string.Empty;

    public static string AppName => GetAssemblyMetadata<AssemblyProductAttribute>(a => a.Product) ?? "RipVerify";
    public static string VersionValue => GetVersion();
    public static string CompanyValue => GetAssemblyMetadata<AssemblyCompanyAttribute>(a => a.Company) ?? "RipVerify";
    public static string AuthorValue => GetAuthors();
    public static string CopyrightValue => GetAssemblyMetadata<AssemblyCopyrightAttribute>(a => a.Copyright) ?? "© 2026 RipVerify. All rights reserved.";

    public AboutViewModel(ILocalizationService localizationService)
    {
        _localizationService = localizationService;
        UpdateStrings();
        _localizationService.LanguageChanged += (_, _) => UpdateStrings();
    }

    private void UpdateStrings()
    {
        Title = _localizationService.GetString("AboutTitle");
        VersionLabel = _localizationService.GetString("AboutVersionLabel");
        CompanyLabel = _localizationService.GetString("AboutCompanyLabel");
        AuthorLabel = _localizationService.GetString("AboutAuthorLabel");
        CloseText = _localizationService.GetString("AboutClose");
        LicenseLabel = _localizationService.GetString("AboutLicense");
    }

    [RelayCommand]
    private void Close()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Windows.FirstOrDefault(w => w.DataContext == this)?.Close();
        }
    }

    private static string GetVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AboutViewModel).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus >= 0 ? info[..plus] : info;
        }

        var version = assembly.GetName().Version;
        if (version is null) return string.Empty;
        return version.Build >= 0
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : $"{version.Major}.{version.Minor}";
    }

    private static string GetAuthors()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AboutViewModel).Assembly;
        var authors = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, "Authors", StringComparison.OrdinalIgnoreCase))
            ?.Value;
        return string.IsNullOrWhiteSpace(authors) ? "Juan Esteban V." : authors;
    }

    private static string? GetAssemblyMetadata<TAttribute>(Func<TAttribute, string?> selector) where TAttribute : Attribute
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AboutViewModel).Assembly;
        var attr = assembly.GetCustomAttribute<TAttribute>();
        var value = attr is null ? null : selector(attr);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
