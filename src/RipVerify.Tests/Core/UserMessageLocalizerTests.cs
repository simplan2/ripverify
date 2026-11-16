namespace RipVerify.Tests.Core;

using FluentAssertions;
using RipVerify.App.Services;
using RipVerify.Core.Services;
using Xunit;

public class UserMessageLocalizerTests
{
    [Fact]
    public void LocalizesWarningKeysInCurrentLanguage()
    {
        var localization = new LocalizationService();
        localization.SetLanguage("es");

        UserMessageLocalizer.Localize(localization, "Scanner_MultipleCueSelected")
            .Should().Be("Se encontraron múltiples CUEs. Se seleccionó el que mejor coincide con los archivos de audio.");

        localization.SetLanguage("en");

        UserMessageLocalizer.Localize(localization, "Scanner_MultipleCueSelected")
            .Should().Be("Multiple CUE files were found. The one that best matches the audio files was selected.");
    }

    [Fact]
    public void LocalizesKnownEnglishInfrastructureMessages()
    {
        var localization = new LocalizationService();

        UserMessageLocalizer.Localize(localization, "No paths provided", "es")
            .Should().Be("No se proporcionaron rutas.");
        UserMessageLocalizer.Localize(localization, "No albums found", "en")
            .Should().Be("No albums were found.");
        UserMessageLocalizer.Localize(localization, "Failed to fix or generate CUE", "es")
            .Should().Be("No se pudo reparar ni generar el CUE.");
    }

    [Fact]
    public void LocalizesMessagesWithDynamicDetails()
    {
        var localization = new LocalizationService();

        UserMessageLocalizer.Localize(
                localization,
                @"CUETools verifier not found at the configured path: C:\tools\CUETools.exe",
                "es")
            .Should().Be(@"No se encontró el verificador CUETools en la ruta configurada: C:\tools\CUETools.exe");

        UserMessageLocalizer.Localize(localization, "CUETools exited with code 2", "en")
            .Should().Be("CUETools exited with code 2.");
    }

    [Fact]
    public void LeavesUnknownMessagesUnchanged()
    {
        var localization = new LocalizationService();

        UserMessageLocalizer.Localize(localization, "Unexpected external tool output", "es")
            .Should().Be("Unexpected external tool output");
    }
}
