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
            if (key.StartsWith("Scanner_CueReferencedFileMissing:", StringComparison.Ordinal))
            {
                return string.Format(
                    CultureInfo.CurrentCulture,
                    Translate(localization, "Scanner_CueReferencedFileMissing", language),
                    key["Scanner_CueReferencedFileMissing:".Length..]);
            }

            if (key.StartsWith("CueFixer_PreflightMissingFile:", StringComparison.Ordinal))
            {
                return string.Format(
                    CultureInfo.CurrentCulture,
                    Translate(localization, "CueFixer_PreflightMissingFile", language),
                    key["CueFixer_PreflightMissingFile:".Length..]);
            }

            if (key.StartsWith("CueFixer_PreflightTrackCountMismatch:", StringComparison.Ordinal))
            {
                var payload = key["CueFixer_PreflightTrackCountMismatch:".Length..];
                var parts = payload.Split('|');
                var cueCount = parts.Length > 0 ? parts[0] : payload;
                var audioCount = parts.Length > 1 ? parts[1] : "?";
                return string.Format(
                    CultureInfo.CurrentCulture,
                    Translate(localization, "CueFixer_PreflightTrackCountMismatch", language),
                    cueCount,
                    audioCount);
            }

            if (key.StartsWith("CueFixer_PreflightExceedsCdCapacity:", StringComparison.Ordinal))
            {
                var payload = key["CueFixer_PreflightExceedsCdCapacity:".Length..];
                var parts = payload.Split('|');
                var minutes = parts.Length > 0 ? parts[0] : payload;
                var tracks = parts.Length > 1 ? parts[1] : "?";
                return string.Format(
                    CultureInfo.CurrentCulture,
                    Translate(localization, "CueFixer_PreflightExceedsCdCapacity", language),
                    minutes,
                    tracks);
            }

            if (key.StartsWith("CueFixer_PreflightTooLargeForVerification:", StringComparison.Ordinal))
            {
                var payload = key["CueFixer_PreflightTooLargeForVerification:".Length..];
                var parts = payload.Split('|');
                var minutes = parts.Length > 0 ? parts[0] : payload;
                var tracks = parts.Length > 1 ? parts[1] : "?";
                return string.Format(
                    CultureInfo.CurrentCulture,
                    Translate(localization, "CueFixer_PreflightTooLargeForVerification", language),
                    minutes,
                    tracks);
            }

            if (key.StartsWith("CueFixer_ReadinessMissingTracks:", StringComparison.Ordinal))
                return FormatMissingTracks(localization, key, language);

            if (key.StartsWith("CueFixer_ReadinessNonRedBook:", StringComparison.Ordinal))
                return FormatNonRedBook(localization, key, language);

            if (key.StartsWith("CueFixer_ReadinessDuplicateTrack:", StringComparison.Ordinal))
                return FormatOne(localization, "CueFixer_ReadinessDuplicateTrack", key, language);

            if (key.StartsWith("CueFixer_ReadinessOutOfRange:", StringComparison.Ordinal))
                return FormatOne(localization, "CueFixer_ReadinessOutOfRange", key, language);

            if (key.StartsWith("CueFixer_ReadinessTotalTracksMismatch:", StringComparison.Ordinal))
                return FormatTwo(localization, "CueFixer_ReadinessTotalTracksMismatch", key, language);

            if (key.StartsWith("CueFixer_ReadinessTagCountMismatch:", StringComparison.Ordinal))
                return FormatTwo(localization, "CueFixer_ReadinessTagCountMismatch", key, language);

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

    private static string FormatMissingTracks(ILocalizationService localization, string key, string? language)
    {
        const string prefix = "CueFixer_ReadinessMissingTracks:";
        var payload = key[prefix.Length..];
        var parts = payload.Split('|');
        var count = parts.Length > 0 ? parts[0] : "1";
        var tracks = parts.Length > 1 ? parts[1] : "?";
        var messageKey = count == "1"
            ? "CueFixer_ReadinessMissingTrack_Singular"
            : "CueFixer_ReadinessMissingTracks_Plural";
        return string.Format(
            CultureInfo.CurrentCulture,
            Translate(localization, messageKey, language),
            tracks);
    }

    private static string FormatNonRedBook(ILocalizationService localization, string key, string? language)
    {
        const string prefix = "CueFixer_ReadinessNonRedBook:";
        var payload = key[prefix.Length..];
        var parts = payload.Split('|');
        var count = parts.Length > 0 ? parts[0] : "1";
        var tracks = parts.Length > 1 ? parts[1] : "?";
        var details = parts.Length > 2 ? parts[2] : "?";
        var messageKey = count == "1"
            ? "CueFixer_ReadinessNonRedBook_Singular"
            : "CueFixer_ReadinessNonRedBook_Plural";
        return string.Format(
            CultureInfo.CurrentCulture,
            Translate(localization, messageKey, language),
            tracks,
            details);
    }

    private static string FormatOne(ILocalizationService localization, string messageKey, string key, string? language)
    {
        var prefix = messageKey + ":";
        return string.Format(
            CultureInfo.CurrentCulture,
            Translate(localization, messageKey, language),
            key[prefix.Length..]);
    }

    private static string FormatTwo(ILocalizationService localization, string messageKey, string key, string? language)
    {
        var prefix = messageKey + ":";
        var payload = key[prefix.Length..];
        var parts = payload.Split('|');
        var first = parts.Length > 0 ? parts[0] : payload;
        var second = parts.Length > 1 ? parts[1] : "?";
        return string.Format(
            CultureInfo.CurrentCulture,
            Translate(localization, messageKey, language),
            first,
            second);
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
