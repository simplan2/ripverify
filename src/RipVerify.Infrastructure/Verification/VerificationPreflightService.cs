using System.Net;
using System.Net.NetworkInformation;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using RipVerify.Core.Services;

namespace RipVerify.Infrastructure.Verification;

public sealed class VerificationPreflightService : IVerificationPreflightService
{
    private const string ExpectedExecutableName = "CUETools.ARCUE.exe";
    private const string DatabaseHost = "db.cuetools.net";
    private static readonly TimeSpan NetworkProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly ISettingsService _settingsService;

    public VerificationPreflightService(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public async Task<VerificationPreflight> CheckAsync(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        var issues = new List<VerificationPreflightIssue>();
        var cueToolsPath = _settingsService.Current.CueToolsPath?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(cueToolsPath))
        {
            issues.Add(new VerificationPreflightIssue(
                "Preflight_CueToolsNotConfigured",
                VerificationPreflightSeverity.Error,
                OpenSettings: true));
        }
        else if (!File.Exists(cueToolsPath))
        {
            issues.Add(new VerificationPreflightIssue(
                "Preflight_CueToolsNotFound",
                VerificationPreflightSeverity.Error,
                cueToolsPath,
                true));
        }
        else if (!string.Equals(Path.GetFileName(cueToolsPath), ExpectedExecutableName, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new VerificationPreflightIssue(
                "Preflight_CueToolsUnexpectedName",
                VerificationPreflightSeverity.Error,
                Path.GetFileName(cueToolsPath),
                true));
        }

        var missingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var checkedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in paths ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(path)) continue;

            if (!Directory.Exists(path) && !File.Exists(path))
            {
                var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                missingPaths.Add(string.IsNullOrWhiteSpace(name) ? path : name);
                continue;
            }

            var directory = Directory.Exists(path)
                ? path
                : Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;

            if (!string.IsNullOrEmpty(directory) && checkedDirectories.Add(directory) && !IsDirectoryWritable(directory))
            {
                issues.Add(new VerificationPreflightIssue(
                    "Preflight_FolderNotWritable",
                    VerificationPreflightSeverity.Warning,
                    directory));
            }
        }

        foreach (var missing in missingPaths)
        {
            issues.Add(new VerificationPreflightIssue(
                "Preflight_InputMissing",
                VerificationPreflightSeverity.Error,
                missing));
        }

        if (!cancellationToken.IsCancellationRequested && !await HasInternetAccessAsync(cancellationToken).ConfigureAwait(false))
        {
            issues.Add(new VerificationPreflightIssue(
                "Preflight_NoInternet",
                VerificationPreflightSeverity.Warning));
        }

        return new VerificationPreflight { Issues = issues };
    }

    private static bool IsDirectoryWritable(string directory)
    {
        var tempPath = Path.Combine(directory, $".ripverify_preflight_{Guid.NewGuid():N}.tmp");
        try
        {
            using var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch { }
    }

    private static async Task<bool> HasInternetAccessAsync(CancellationToken cancellationToken)
    {
        if (!NetworkInterface.GetIsNetworkAvailable()) return false;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(NetworkProbeTimeout);

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(DatabaseHost, timeoutCts.Token)
                .ConfigureAwait(false);
            return addresses.Length > 0;
        }
        catch
        {
            return false;
        }
    }
}
