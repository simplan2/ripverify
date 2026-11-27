using RipVerify.Core.Models;

namespace RipVerify.Core.Abstractions;

public interface IBatchCoordinator : IDisposable
{
    event Action<BatchProgress>? Progress;

    bool IsBusy { get; }
    long CurrentGeneration { get; }

    Task<BatchCommandResult> StartAsync(
        IReadOnlyList<BatchStartItem> items,
        CancellationToken cancellationToken = default);

    Task<BatchCommandResult> CancelAllAsync(TimeSpan? timeout = null);

    Task<BatchCommandResult> CancelItemAsync(string key, TimeSpan? timeout = null);

    Task StopAsync();
}
