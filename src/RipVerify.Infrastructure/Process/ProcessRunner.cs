using System.Diagnostics;
using System.Globalization;
using System.Text;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;

namespace RipVerify.Infrastructure.Process;

public sealed class ProcessRunner : IProcessRunner
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PipeDrainTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SuccessPipeDrainTimeout = TimeSpan.FromSeconds(5);

    private static void CloseProcessStreams(System.Diagnostics.Process process)
    {
        try { process.StandardOutput.Close(); } catch { }
        try { process.StandardError.Close(); } catch { }
    }

    private static Encoding GetPreferredConsoleEncoding()
    {
        try
        {
            var culture = CultureInfo.InstalledUICulture;
            var codePage = culture.TextInfo.OEMCodePage > 0 ? culture.TextInfo.OEMCodePage : culture.TextInfo.ANSICodePage;
            if (codePage > 0)
                return Encoding.GetEncoding(codePage);
        }
        catch
        {
        }

        return Encoding.UTF8;
    }

    private static async Task WaitForPipeReadersAsync(Task outputTask, Task errorTask, TimeSpan timeout)
    {
        try
        {
            await Task.WhenAll(outputTask, errorTask).WaitAsync(timeout).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static async Task<ProcessResult> StopAndBuildResultAsync(
        System.Diagnostics.Process process,
        Task outputTask,
        Task errorTask,
        StringBuilder outputBuilder,
        StringBuilder errorBuilder,
        Stopwatch stopwatch,
        bool timedOut)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }

        CloseProcessStreams(process);
        await WaitForPipeReadersAsync(outputTask, errorTask, PipeDrainTimeout).ConfigureAwait(false);
        stopwatch.Stop();

        return new ProcessResult
        {
            ExitCode = -1,
            StandardOutput = outputBuilder.ToString(),
            StandardError = errorBuilder.ToString(),
            Duration = stopwatch.Elapsed,
            WasCancelled = !timedOut,
            TimedOut = timedOut
        };
    }

    public async Task<ProcessResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        CancellationToken cancellationToken,
        Action<string>? onStandardOutputLine = null,
        Action<string>? onStandardErrorLine = null,
        TimeSpan? timeout = null)
    {
        var timeoutToUse = timeout ?? DefaultTimeout;
        var stopwatch = Stopwatch.StartNew();

        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return new ProcessResult
            {
                ExitCode = -1,
                StandardError = "Executable path is empty.",
                Duration = stopwatch.Elapsed
            };
        }

        if (!File.Exists(executablePath))
        {
            return new ProcessResult
            {
                ExitCode = -1,
                StandardError = $"Executable not found: {executablePath}",
                Duration = stopwatch.Elapsed
            };
        }

        using var process = new System.Diagnostics.Process();
        var outputEncoding = GetPreferredConsoleEncoding();
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = outputEncoding,
            StandardErrorEncoding = outputEncoding
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        foreach (var arg in arguments ?? Array.Empty<string>())
        {
            startInfo.ArgumentList.Add(arg);
        }

        process.StartInfo = startInfo;

        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();
        Task outputTask = Task.CompletedTask;
        Task errorTask = Task.CompletedTask;

        try
        {
            if (!process.Start())
            {
                return new ProcessResult
                {
                    ExitCode = -1,
                    StandardError = "Failed to start process.",
                    Duration = stopwatch.Elapsed
                };
            }

            outputTask = Task.Run(async () =>
            {
                try
                {
                    string? line;
                    while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        outputBuilder.AppendLine(line);
                        try { onStandardOutputLine?.Invoke(line); } catch { }
                    }
                }
                catch
                {
                }
            }, CancellationToken.None);

            errorTask = Task.Run(async () =>
            {
                try
                {
                    string? line;
                    while ((line = await process.StandardError.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        errorBuilder.AppendLine(line);
                        try { onStandardErrorLine?.Invoke(line); } catch { }
                    }
                }
                catch
                {
                }
            }, CancellationToken.None);

            var waitTask = process.WaitForExitAsync(cancellationToken);
            var completedTask = await Task.WhenAny(waitTask, Task.Delay(timeoutToUse, cancellationToken)).ConfigureAwait(false);

            if (completedTask == waitTask)
            {
                await waitTask.ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested)
                {
                    return await StopAndBuildResultAsync(process, outputTask, errorTask, outputBuilder, errorBuilder, stopwatch, timedOut: false).ConfigureAwait(false);
                }

                await WaitForPipeReadersAsync(outputTask, errorTask, SuccessPipeDrainTimeout).ConfigureAwait(false);
                stopwatch.Stop();
                return new ProcessResult
                {
                    ExitCode = process.ExitCode,
                    StandardOutput = outputBuilder.ToString(),
                    StandardError = errorBuilder.ToString(),
                    Duration = stopwatch.Elapsed,
                    WasCancelled = false,
                    TimedOut = false
                };
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return await StopAndBuildResultAsync(process, outputTask, errorTask, outputBuilder, errorBuilder, stopwatch, timedOut: false).ConfigureAwait(false);
            }

            return await StopAndBuildResultAsync(process, outputTask, errorTask, outputBuilder, errorBuilder, stopwatch, timedOut: true).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return await StopAndBuildResultAsync(process, outputTask, errorTask, outputBuilder, errorBuilder, stopwatch, timedOut: false).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }

            CloseProcessStreams(process);
            await WaitForPipeReadersAsync(outputTask, errorTask, PipeDrainTimeout).ConfigureAwait(false);
            stopwatch.Stop();

            return new ProcessResult
            {
                ExitCode = -1,
                StandardOutput = outputBuilder.ToString(),
                StandardError = ex.Message,
                Duration = stopwatch.Elapsed,
                WasCancelled = false,
                TimedOut = false
            };
        }
    }
}
