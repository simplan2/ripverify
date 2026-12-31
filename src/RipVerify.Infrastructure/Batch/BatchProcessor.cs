using System.Globalization;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using RipVerify.Core.Services;
using RipVerify.Infrastructure.Cue;
using Serilog;

namespace RipVerify.Infrastructure.Batch;

public sealed class BatchProcessor : IBatchProcessor
{
    private readonly IFolderScanner _folderScanner;
    private readonly ICueFixerService _cueFixerService;
    private readonly ICueToolsRunner _cueToolsRunner;
    private readonly ISettingsService _settingsService;
    private static readonly string[] CueToolsVerificationFailed = ["CueTools_VerificationFailed"];
    private static readonly string[] UnexpectedError = ["Batch_UnexpectedError"];
    private static readonly string[] NoAlbumsFound = ["Batch_NoAlbumsFound"];
    private static readonly string[] CuePreparationFailed = ["Batch_CuePreparationFailed"];
    private static readonly char[] LineSeparators = ['\r', '\n'];

    public BatchProcessor(
        IFolderScanner folderScanner,
        ICueFixerService cueFixerService,
        ICueToolsRunner cueToolsRunner,
        ISettingsService settingsService)
    {
        _folderScanner = folderScanner;
        _cueFixerService = cueFixerService;
        _cueToolsRunner = cueToolsRunner;
        _settingsService = settingsService;
    }

    public async Task RunAsync(
        IReadOnlyList<ScanInput> inputs,
        IProgress<BatchProgress> progress,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, CancellationToken>? itemCancellationTokens = null)
    {
        var total = inputs.Count;
        var completed = 0;
        var incomplete = 0;
        var failed = 0;
        var cancelled = 0;

        void Report(BatchItem? current, bool finished)
        {
            progress.Report(new BatchProgress
            {
                Total = total,
                Completed = completed,
                Incomplete = incomplete,
                Failed = failed,
                Cancelled = cancelled,
                CurrentItem = current,
                Items = current is null ? Array.Empty<BatchItem>() : [current],
                IsFinished = finished
            });
        }

        Report(null, false);
        // Limit the number of concurrent tasks to avoid overwhelming the system and to manage resources effectively.
        var concurrency = Math.Clamp(_settingsService.Current.VerificationConcurrency, 1, 4);
        using var gate = new SemaphoreSlim(concurrency);

        async Task ProcessOneAsync(int index)
        {
            var path = inputs[index].Paths.Count > 0 ? inputs[index].Paths[0] : string.Empty;
            var current = new BatchItem
            {
                InputPath = path,
                DisplayName = System.IO.Path.GetFileName(path) ?? path,
                State = BatchItemState.Pending,
                StartedAt = DateTimeOffset.UtcNow
            };

            var itemToken = itemCancellationTokens is not null &&
                itemCancellationTokens.TryGetValue(current.InputPath, out var requestedToken)
                    ? requestedToken
                    : CancellationToken.None;

            using var itemCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, itemToken);
            var linkedToken = itemCts.Token;

            try
            {
                await gate.WaitAsync(linkedToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    current = current with { State = BatchItemState.Cancelled, CompletedAt = DateTimeOffset.UtcNow };
                    Interlocked.Increment(ref cancelled);
                    Report(current, false);
                    return;
                }

                current = current with { State = BatchItemState.Cancelled, CompletedAt = DateTimeOffset.UtcNow };
                Interlocked.Increment(ref cancelled);
                Report(current, false);
                return;
            }

            try
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    current = current with { State = BatchItemState.Cancelled, CompletedAt = DateTimeOffset.UtcNow };
                    Interlocked.Increment(ref cancelled);
                    Report(current, false);
                    return;
                }

                if (itemToken.IsCancellationRequested)
                {
                    current = current with { State = BatchItemState.Cancelled, CompletedAt = DateTimeOffset.UtcNow };
                    Interlocked.Increment(ref cancelled);
                    Report(current, false);
                    return;
                }

                current = current with { State = BatchItemState.Scanning };
                Report(current, false);

                var scanResult = await _folderScanner.ScanAsync(inputs[index], linkedToken).ConfigureAwait(false);
                linkedToken.ThrowIfCancellationRequested();
                current = current with { Scan = scanResult };

                if (scanResult.Kind == ScanInputKind.Unknown ||
                    scanResult.Errors.Count > 0 ||
                    (scanResult.AudioFilePaths.Count == 0 && scanResult.LooseFilePaths.Count == 0))
                {
                    IReadOnlyList<string> scanErrors = scanResult.Errors.Count > 0 ? scanResult.Errors : NoAlbumsFound;
                    Log.Warning("Scan failed for {InputPath}: {Errors}", current.InputPath, string.Join(" | ", scanErrors));
                    current = current with { State = BatchItemState.Failed, Errors = scanErrors, CompletedAt = DateTimeOffset.UtcNow };
                    Interlocked.Increment(ref failed);
                    Report(current, false);
                    return;
                }

                current = current with { State = BatchItemState.FixingCue };
                Report(current, false);

                var cueFixResult = await _cueFixerService.FixAsync(scanResult, linkedToken).ConfigureAwait(false);
                linkedToken.ThrowIfCancellationRequested();
                current = current with { CueFix = cueFixResult };

                if (cueFixResult.Cue == null || cueFixResult.Errors.Count > 0)
                {
                    IReadOnlyList<string> cueErrors = cueFixResult.Errors.Count > 0 ? cueFixResult.Errors : CuePreparationFailed;
                    Log.Warning("CUE preparation failed for {InputPath}: {Errors}", current.InputPath, string.Join(" | ", cueErrors));
                    current = current with { State = BatchItemState.Failed, Errors = cueErrors, CompletedAt = DateTimeOffset.UtcNow };
                    Interlocked.Increment(ref failed);
                    Report(current, false);
                    return;
                }

                if (!cueFixResult.IsVerificationReady)
                {
                    current = current with
                    {
                        State = BatchItemState.Incomplete,
                        Notices = cueFixResult.ReadinessMessages,
                        CompletedAt = DateTimeOffset.UtcNow
                    };
                    Interlocked.Increment(ref incomplete);
                    Report(current, false);
                    return;
                }

                current = current with { State = BatchItemState.VerifyingCueTools };
                Report(current, false);

                var audioDir = System.IO.Path.GetDirectoryName(cueFixResult.Cue.FilePath) ?? string.Empty;
                var runResult = await _cueToolsRunner.RunAsync(cueFixResult.Cue, audioDir, linkedToken).ConfigureAwait(false);
                linkedToken.ThrowIfCancellationRequested();

                if (runResult.Process.WasCancelled)
                    throw new OperationCanceledException(linkedToken);

                if (!runResult.Succeeded)
                {
                    var detail = FirstMeaningfulLine(runResult.Process.StandardError)
                        ?? FirstMeaningfulLine(runResult.Process.StandardOutput);
                    var errors = new List<string>(CueToolsVerificationFailed);
                    if (!string.IsNullOrWhiteSpace(detail))
                    {
                        errors.Add(detail);
                        if (detail.Contains("invalid stride", StringComparison.OrdinalIgnoreCase))
                            errors.Add("CueTools_InvalidStride");
                    }
                    else
                    {
                        errors.Add($"CUETools exited with code {runResult.Process.ExitCode}");
                    }

                    Log.Warning("CUETools verification failed for {InputPath}: {Error}", current.InputPath, detail ?? runResult.Process.ExitCode.ToString(CultureInfo.InvariantCulture));
                    current = current with { State = BatchItemState.Failed, Errors = errors, CompletedAt = DateTimeOffset.UtcNow };
                    Interlocked.Increment(ref failed);
                    Report(current, false);
                    return;
                }

                var finalResult = CueToolsOutputParser.Parse(runResult, cueFixResult.Cue, _settingsService.Current) with
                {
                    CueOrigin = cueFixResult.Origin,
                    DbPoweramp = scanResult.Album?.DbPoweramp ?? DbPowerampEvidence.Empty
                };

                current = current with { Result = finalResult, State = BatchItemState.Completed, CompletedAt = DateTimeOffset.UtcNow };
                Interlocked.Increment(ref completed);
                Report(current, false);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                current = current with { State = BatchItemState.Cancelled, CompletedAt = DateTimeOffset.UtcNow };
                Interlocked.Increment(ref cancelled);
                Report(current, false);
            }
            catch (Exception) when (linkedToken.IsCancellationRequested)
            {
                current = current with { State = BatchItemState.Cancelled, CompletedAt = DateTimeOffset.UtcNow };
                Interlocked.Increment(ref cancelled);
                Report(current, false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Batch item failed for {InputPath}", current.InputPath);
                current = current with { State = BatchItemState.Failed, Errors = UnexpectedError, CompletedAt = DateTimeOffset.UtcNow };
                Interlocked.Increment(ref failed);
                Report(current, false);
            }
            finally
            {
                gate.Release();
            }
        }

        var workers = new List<Task>(inputs.Count);
        for (var i = 0; i < inputs.Count; i++)
            workers.Add(ProcessOneAsync(i));

        await Task.WhenAll(workers).ConfigureAwait(false);

        Report(null, true);
    }

    private static string? FirstMeaningfulLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        foreach (var rawLine in text.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            return line;
        }

        return null;
    }
}
