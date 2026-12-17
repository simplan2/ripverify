namespace RipVerify.Core.Models;

public sealed record BatchItem
{
    public string InputPath { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public ScanResult? Scan { get; init; }
    public CueFixResult? CueFix { get; init; }
    public VerificationResult? Result { get; init; }
    public BatchItemState State { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
}

public enum BatchItemState
{
    Pending,
    Scanning,
    FixingCue,
    VerifyingCueTools,
    Completed,
    Incomplete,
    Failed,
    Cancelled
}

public enum BatchRunPhase
{
    Running,
    Cancelling,
    Finished,
    Cancelled,
    Faulted
}

public sealed record BatchStartItem(string Key, ScanInput Input);

public sealed record BatchCommandResult(
    long Generation,
    bool Accepted,
    bool Confirmed,
    string? Error = null);

public sealed record BatchProgress
{
    public long Generation { get; init; }
    public long Sequence { get; init; }
    public int Total { get; init; }
    public int Completed { get; init; }
    public int Incomplete { get; init; }
    public int Failed { get; init; }
    public int Cancelled { get; init; }
    public BatchItem? CurrentItem { get; init; }
    public IReadOnlyList<BatchItem> Items { get; init; } = Array.Empty<BatchItem>();
    public IReadOnlyList<BatchItem> ChangedItems { get; init; } = Array.Empty<BatchItem>();
    public BatchRunPhase Phase { get; init; }
    public bool IsFinished { get; init; }
}
