namespace Vyron.Core.Models;

public enum ActionOrigin
{
    User,
    Assisted,
    Automatic,
}

public enum OptimizationActionType
{
    TerminateProcess,
    DisableStartupEntry,
    EnableStartupEntry,
    RestoreStartupEntry,
}

public enum ActionOutcome
{
    Succeeded,
    Failed,
    Rejected,
    Skipped,
    Cancelled,
}

public sealed record TerminationTarget(
    ProcessIdentity Identity,
    string ProcessName,
    ProcessClassification Classification,
    RiskLevel Risk);

public sealed record TerminationRequest
{
    public required TerminationTarget Target { get; init; }
    public required ActionOrigin Origin { get; init; }
    /// <summary>Must be true for user-initiated actions. The AI can never set this.</summary>
    public bool UserConfirmed { get; init; }
    /// <summary>Allow TerminateProcess when the process ignores a graceful close request.</summary>
    public bool AllowForce { get; init; } = true;
}

public sealed record GuardDecision(bool Allowed, IReadOnlyList<string> Reasons, IReadOnlyList<string> Warnings)
{
    public static GuardDecision Allow(IReadOnlyList<string>? warnings = null) => new(true, [], warnings ?? []);
    public static GuardDecision Reject(params string[] reasons) => new(false, reasons, []);
}

public sealed record TerminationResult
{
    public required ProcessIdentity Identity { get; init; }
    public required string ProcessName { get; init; }
    public required ActionOutcome Outcome { get; init; }
    public required string Message { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public long WorkingSetAtTerminationBytes { get; init; }
    public long PrivateBytesAtTerminationBytes { get; init; }
    public bool ClosedGracefully { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
}

public sealed record OptimizationPlan
{
    public required IReadOnlyList<TerminationTarget> Targets { get; init; }
    public required ActionOrigin Origin { get; init; }
    public bool UserConfirmed { get; init; }
    public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(3);
}

public sealed record ActionRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required OptimizationActionType Type { get; init; }
    public required string TargetName { get; init; }
    public string? TargetPath { get; init; }
    public int? ProcessId { get; init; }
    public required ActionOrigin Origin { get; init; }
    public required ActionOutcome Outcome { get; init; }
    public required string Message { get; init; }
    public bool IsReversible { get; init; }
    public string? ReversalNote { get; init; }
    public long? MemoryAtActionBytes { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
}

public sealed record OptimizationReport
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required DateTimeOffset StartedAt { get; init; }
    public required DateTimeOffset CompletedAt { get; init; }
    public required ActionOrigin Origin { get; init; }
    public required IReadOnlyList<ActionRecord> Actions { get; init; }
    public SystemMetricsSample? Before { get; init; }
    public SystemMetricsSample? After { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    /// <summary>Sum of private bytes held by processes at the moment they were terminated (measured).</summary>
    public long MemoryHeldByTerminatedProcessesBytes { get; init; }

    public int SucceededCount => Actions.Count(a => a.Outcome == ActionOutcome.Succeeded);
    public int FailedCount => Actions.Count(a => a.Outcome == ActionOutcome.Failed);
    public int RejectedCount => Actions.Count(a => a.Outcome is ActionOutcome.Rejected or ActionOutcome.Skipped);
    public int ProcessesTerminated => Actions.Count(a => a.Type == OptimizationActionType.TerminateProcess && a.Outcome == ActionOutcome.Succeeded);

    public long? MemoryUsedDeltaBytes => Before is null || After is null ? null : After.MemoryUsedBytes - Before.MemoryUsedBytes;
    public double? CpuDeltaPercent => Before is null || After is null ? null : After.CpuPercent - Before.CpuPercent;
    public double? DiskActiveDeltaPercent => Before?.DiskActivePercent is { } b && After?.DiskActivePercent is { } a ? a - b : null;
}

public sealed record StartupChange
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string EntryId { get; init; }
    public required string EntryName { get; init; }
    public required string LocationDisplay { get; init; }
    public required StartupScope Scope { get; init; }
    public required string ApprovedSubKey { get; init; }
    public required string ValueName { get; init; }
    public required bool Disabled { get; init; }
    /// <summary>Previous StartupApproved value, or null when no value existed.</summary>
    public byte[]? PreviousValue { get; init; }
    public byte[]? NewValue { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public bool Restored { get; init; }
    public DateTimeOffset? RestoredAt { get; init; }
}

public sealed record StartupChangeResult(bool Succeeded, string Message, StartupChange? Change);

public sealed record ScanRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required DateTimeOffset Timestamp { get; init; }
    public int ProcessCount { get; init; }
    public int BackgroundProcessCount { get; init; }
    public int SafeToReviewCount { get; init; }
    public int RequiresAttentionCount { get; init; }
    public int ProtectedCount { get; init; }
    public double CpuPercent { get; init; }
    public long MemoryUsedBytes { get; init; }
    public long MemoryTotalBytes { get; init; }
    public bool AiUsed { get; init; }
    public string? AiModelId { get; init; }
    public double DurationSeconds { get; init; }
}
