using System.Globalization;

namespace RipVerify.Core.Services;

public static class UserMessageLocalizer
{
    private static readonly string[] MessageKeyPrefixes =
    {
        "Scanner_",
        "CueFixer_",
        "Batch_",
        "CueTools_",
        "Process_"
    };

    public static string Localize(ILocalizationService localization, string message, string? language = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return message;
        }

        var key = ResolveKey(message);
        if (key is not null)
        {
            return Translate(localization, key, language);
        }

        const string verifierNotFoundPrefix = "CUETools verifier not found at the configured path: ";
        if (message.StartsWith(verifierNotFoundPrefix, StringComparison.Ordinal))
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                Translate(localization, "CueTools_VerifierNotFound", language),
                message[verifierNotFoundPrefix.Length..]);
        }

        const string exitCodePrefix = "CUETools exited with code ";
        if (message.StartsWith(exitCodePrefix, StringComparison.Ordinal))
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                Translate(localization, "CueTools_ExitCode", language),
                message[exitCodePrefix.Length..]);
        }

        const string executableNotFoundPrefix = "Executable not found: ";
        if (message.StartsWith(executableNotFoundPrefix, StringComparison.Ordinal))
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                Translate(localization, "Process_ExecutableNotFound", language),
                message[executableNotFoundPrefix.Length..]);
        }

        return message;
    }

    private static string? ResolveKey(string message)
    {
        if (MessageKeyPrefixes.Any(prefix => message.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return message;
        }

        return message switch
        {
            "No paths provided" => "Scanner_NoPathsProvided",
            "No albums found" => "Batch_NoAlbumsFound",
            "Failed to fix or generate CUE" => "Batch_CuePreparationFailed",
            "CUE generation failed: track durations are missing or invalid." => "CueFixer_GenerationFailed",
            "No CUE sheet and no album metadata available for this folder." => "CueFixer_NoCueAndNoAlbumError",
            "CUETools is not configured. Please set the path in Settings." => "CueTools_NotConfigured",
            "The CUE sheet has no tracks to verify." => "CueTools_NoTracks",
            "CUE source path is missing." => "CueTools_CuePathMissing",
            "Executable path is empty." => "Process_ExecutablePathEmpty",
            "Failed to start process." => "Process_StartFailed",
            _ => null
        };
    }

    private static string Translate(ILocalizationService localization, string key, string? language)
    {
        return language is null
            ? localization.GetString(key)
            : localization.GetString(key, language);
    }
}
