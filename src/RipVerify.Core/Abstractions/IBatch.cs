namespace RipVerify.Core.Abstractions;

using RipVerify.Core.Models;

public interface IBatchProcessor
{
    Task RunAsync(
        IReadOnlyList<ScanInput> inputs,
        IProgress<BatchProgress> progress,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, CancellationToken>? itemCancellationTokens = null);
}
