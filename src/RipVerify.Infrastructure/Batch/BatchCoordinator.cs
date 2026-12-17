using System.Collections.Concurrent;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using Serilog;

namespace RipVerify.Infrastructure.Batch;

public sealed class BatchCoordinator : IBatchCoordinator
{
    private static readonly TimeSpan DefaultCancelTimeout = TimeSpan.FromSeconds(5);

    private readonly IBatchProcessor _processor;
    private readonly object _gate = new();

    private long _generation;
    private long _sequence;
    private int _runState;
    private long _currentGeneration;
    private IReadOnlyList<BatchStartItem> _currentItems = Array.Empty<BatchStartItem>();
    private CancellationTokenSource? _globalCts;
    private Task? _worker;
    private TaskCompletionSource<bool>? _runFinished;
    private ConcurrentDictionary<string, CancellationTokenSource> _itemCts = new(StringComparer.OrdinalIgnoreCase);
    private ConcurrentDictionary<string, TaskCompletionSource<bool>> _itemConfirmations = new(StringComparer.OrdinalIgnoreCase);
    private ConcurrentDictionary<string, BatchItem> _lastItems = new(StringComparer.OrdinalIgnoreCase);

    public event Action<BatchProgress>? Progress;

    public bool IsBusy => Volatile.Read(ref _runState) != 0;

    public long CurrentGeneration => Interlocked.Read(ref _currentGeneration);

    public BatchCoordinator(IBatchProcessor processor)
    {
        _processor = processor;
    }

    public Task<BatchCommandResult> StartAsync(
        IReadOnlyList<BatchStartItem> items,
        CancellationToken cancellationToken = default)
    {
        if (items is null || items.Count == 0)
            return Task.FromResult(new BatchCommandResult(Interlocked.Read(ref _currentGeneration), false, false, "No items"));

        lock (_gate)
        {
            if (_runState != 0)
                return Task.FromResult(new BatchCommandResult(Interlocked.Read(ref _currentGeneration), false, false, "Busy"));

            var generation = Interlocked.Increment(ref _generation);
            var globalCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var itemCts = new ConcurrentDictionary<string, CancellationTokenSource>(StringComparer.OrdinalIgnoreCase);
            var itemConfirmations = new ConcurrentDictionary<string, TaskCompletionSource<bool>>(StringComparer.OrdinalIgnoreCase);
            var lastItems = new ConcurrentDictionary<string, BatchItem>(StringComparer.OrdinalIgnoreCase);
            var runFinished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var runItems = items.ToArray();

            foreach (var item in runItems)
            {
                itemCts[item.Key] = new CancellationTokenSource();
                lastItems[item.Key] = new BatchItem
                {
                    InputPath = item.Key,
                    DisplayName = Path.GetFileName(item.Key) ?? item.Key,
                    State = BatchItemState.Pending
                };
            }

            var itemTokens = itemCts.ToDictionary(p => p.Key, p => p.Value.Token, StringComparer.OrdinalIgnoreCase);
            var worker = Task.Run(
                () => RunAsync(generation, runItems, globalCts, itemCts, itemConfirmations, lastItems, runFinished),
                CancellationToken.None);

            _currentGeneration = generation;
            _currentItems = runItems;
            _globalCts = globalCts;
            _itemCts = itemCts;
            _itemConfirmations = itemConfirmations;
            _lastItems = lastItems;
            _runFinished = runFinished;
            _worker = worker;
            _runState = 1;

            return Task.FromResult(new BatchCommandResult(generation, true, true));
        }
    }

    public async Task<BatchCommandResult> CancelAllAsync(TimeSpan? timeout = null)
    {
        CancellationTokenSource? cts;
        TaskCompletionSource<bool>? runFinished;
        long generation;

        lock (_gate)
        {
            generation = Interlocked.Read(ref _currentGeneration);
            if (_runState == 0)
                return new BatchCommandResult(generation, false, false, "Idle");

            cts = _globalCts;
            runFinished = _runFinished;
            if (_runState == 2 || cts is null || runFinished is null)
                return new BatchCommandResult(generation, true, false, "Already cancelling");
            _runState = 2;
        }

        _ = Task.Run(() =>
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (AggregateException ex) { Log.Warning(ex, "Batch cancel callbacks failed"); }
        }, CancellationToken.None);
            
          try
        {
            var confirmed = await runFinished.Task.WaitAsync(timeout ?? DefaultCancelTimeout).ConfigureAwait(false);
            return new BatchCommandResult(generation, true, confirmed, confirmed ? null : "Cancel confirmation timed out");
        }
        catch (TimeoutException)
        {
            return new BatchCommandResult(generation, true, false, "Cancel confirmation timed out");
        }
    }

    public async Task<BatchCommandResult> CancelItemAsync(string key, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            return new BatchCommandResult(Interlocked.Read(ref _currentGeneration), false, false, "Invalid key");

        CancellationTokenSource? itemCts;
        TaskCompletionSource<bool>? confirmation;
        long generation;

        lock (_gate)
        {
            generation = Interlocked.Read(ref _currentGeneration);
            if (_runState == 0)
                return new BatchCommandResult(generation, false, false, "Idle");

            if (_globalCts?.IsCancellationRequested == true)
                return new BatchCommandResult(generation, true, false, "Global cancel in progress");

            if (IsTerminal(_lastItems.TryGetValue(key, out var current) ? current.State : BatchItemState.Pending))
                return new BatchCommandResult(generation, true, true);

            if (!_itemCts.TryGetValue(key, out itemCts))
                return new BatchCommandResult(generation, false, false, "Unknown item");

            confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_itemConfirmations.TryAdd(key, confirmation))
                return new BatchCommandResult(generation, true, false, "Already cancelling");
        }

        _ = Task.Run(() =>
        {
            try { itemCts.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (AggregateException ex) { Log.Warning(ex, "Item cancel callbacks failed for {Key}", key); }
        }, CancellationToken.None);

        try
        {
            var confirmed = await confirmation.Task
                .WaitAsync(timeout ?? DefaultCancelTimeout)
                .ConfigureAwait(false);

            return new BatchCommandResult(generation, true, confirmed, confirmed ? null : "Item cancel confirmation timed out");
        }
        catch (TimeoutException)
        {
            return new BatchCommandResult(generation, true, false, "Item cancel confirmation timed out");
        }
    }

    public async Task StopAsync()
    {
        await CancelAllAsync().ConfigureAwait(false);
        Task? worker;
        lock (_gate)
        {
            worker = _worker;
        }

        if (worker is not null)
        {
            try { await worker.WaitAsync(DefaultCancelTimeout).ConfigureAwait(false); }
            catch { }
        }
    }

    public void Dispose()
    {
        _ = CancelAllAsync();
    }

    private async Task RunAsync(
        long generation,
        IReadOnlyList<BatchStartItem> items,
        CancellationTokenSource globalCts,
        ConcurrentDictionary<string, CancellationTokenSource> itemCts,
        ConcurrentDictionary<string, TaskCompletionSource<bool>> itemConfirmations,
        ConcurrentDictionary<string, BatchItem> lastItems,
        TaskCompletionSource<bool> runFinished)
    {
        var faulted = false;
        var globalToken = globalCts.Token;
        try
        {
            var inputs = items.Select(i => i.Input).ToArray();
            var itemTokens = itemCts.ToDictionary(p => p.Key, p => p.Value.Token, StringComparer.OrdinalIgnoreCase);
            await _processor.RunAsync(inputs, new CoordinatorProgress(this, generation, globalToken), globalToken, itemTokens).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (globalToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            faulted = true;
            Log.Error(ex, "Batch coordinator run failed");
        }
        finally
        {
            lock (_gate)
            {
                if (Interlocked.Read(ref _currentGeneration) == generation)
                    _runState = 0;
            }

            var phase = globalToken.IsCancellationRequested
                ? BatchRunPhase.Cancelled
                : faulted ? BatchRunPhase.Faulted : BatchRunPhase.Finished;
            var final = BuildFinalProgress(generation, items, lastItems, phase);
            Publish(final);

            foreach (var confirmation in itemConfirmations.Values)
                confirmation.TrySetResult(true);
            itemConfirmations.Clear();

            runFinished.TrySetResult(true);

            foreach (var cts in itemCts.Values)
                cts.Dispose();
            itemCts.Clear();
            globalCts.Dispose();
        }
    }

    private void OnProcessorProgress(long generation, BatchProgress value, CancellationToken globalToken)
    {
        if (generation != Interlocked.Read(ref _currentGeneration))
            return;

        var changed = new Dictionary<string, BatchItem>(StringComparer.OrdinalIgnoreCase);
        if (value.Items is not null)
        {
            foreach (var item in value.Items)
            {
                if (item is null) continue;
                changed[item.InputPath] = item;
            }
        }
        if (value.CurrentItem is not null)
            changed[value.CurrentItem.InputPath] = value.CurrentItem;

        foreach (var pair in changed)
            _lastItems[pair.Key] = pair.Value;

        var phase = globalToken.IsCancellationRequested ? BatchRunPhase.Cancelling : BatchRunPhase.Running;
        var progress = value with
        {
            Generation = generation,
            Sequence = Interlocked.Increment(ref _sequence),
            ChangedItems = changed.Values.ToArray(),
            Phase = phase,
            IsFinished = false
        };

        Publish(progress);
        CompleteConfirmations(changed.Values);
    }

    private void CompleteConfirmations(IEnumerable<BatchItem> items)
    {
        foreach (var item in items)
        {
            if (!IsTerminal(item.State)) continue;
            if (_itemConfirmations.TryRemove(item.InputPath, out var confirmation))
                confirmation.TrySetResult(true);
        }
    }

    private BatchProgress BuildFinalProgress(
        long generation,
        IReadOnlyList<BatchStartItem> items,
        ConcurrentDictionary<string, BatchItem> lastItems,
        BatchRunPhase phase)
    {
        var changed = new Dictionary<string, BatchItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var state = lastItems.TryGetValue(item.Key, out var current) ? current : new BatchItem
            {
                InputPath = item.Key,
                DisplayName = Path.GetFileName(item.Key) ?? item.Key,
                State = BatchItemState.Pending
            };

            if (!IsTerminal(state.State))
                state = state with { State = BatchItemState.Cancelled, CompletedAt = DateTimeOffset.UtcNow };

            changed[item.Key] = state;
            lastItems[item.Key] = state;
        }

        var values = changed.Values.ToArray();
        return new BatchProgress
        {
            Generation = generation,
            Sequence = Interlocked.Increment(ref _sequence),
            Total = values.Length,
            Completed = values.Count(i => i.State == BatchItemState.Completed),
            Incomplete = values.Count(i => i.State == BatchItemState.Incomplete),
            Failed = values.Count(i => i.State == BatchItemState.Failed),
            Cancelled = values.Count(i => i.State == BatchItemState.Cancelled),
            ChangedItems = values,
            Phase = phase,
            IsFinished = true
        };
    }

    private void Publish(BatchProgress progress)
    {
        try { Progress?.Invoke(progress); }
        catch (Exception ex) { Log.Warning(ex, "Batch progress handler failed"); }
    }

    private static bool IsTerminal(BatchItemState state) =>
        state is BatchItemState.Completed or BatchItemState.Incomplete or BatchItemState.Failed or BatchItemState.Cancelled;

    private sealed class CoordinatorProgress(BatchCoordinator owner, long generation, CancellationToken globalToken) : IProgress<BatchProgress>
    {
        public void Report(BatchProgress value) => owner.OnProcessorProgress(generation, value, globalToken);
    }
}
