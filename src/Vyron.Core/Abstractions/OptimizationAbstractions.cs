using Vyron.Core.Models;

namespace Vyron.Core.Abstractions;

public interface IProcessTerminator
{
    /// <summary>
    /// Terminates the process only if the live kernel object still matches <paramref name="request"/>'s identity.
    /// The identity check and the termination use the same process handle (TOCTOU safe).
    /// </summary>
    Task<TerminationResult> TerminateAsync(TerminationRequest request, ProcessInfo current, CancellationToken cancellationToken);
}

public sealed record OptimizationProgress(int Completed, int Total, string CurrentItem);

public interface IOptimizationService
{
    Task<OptimizationReport> ExecuteAsync(OptimizationPlan plan, IProgress<OptimizationProgress>? progress, CancellationToken cancellationToken);
}

public interface IStartupManager
{
    Task<StartupChangeResult> SetEnabledAsync(StartupEntry entry, bool enabled, CancellationToken cancellationToken);
    Task<StartupChangeResult> RestoreAsync(Guid changeId, CancellationToken cancellationToken);
}

public sealed record AutomationRunResult(DateTimeOffset Timestamp, int Candidates, OptimizationReport? Report, string Message);

public interface IAutomationService
{
    event EventHandler<AutomationRunResult>? RunCompleted;
    bool IsRunning { get; }
    DateTimeOffset? LastRun { get; }
    void Start();
    void Stop();
    Task EmergencyStopAsync();
    Task<AutomationRunResult> RunOnceAsync(CancellationToken cancellationToken);
}

public sealed record AnalysisOptions
{
    public bool UseAi { get; init; } = true;
    public int MaxAiProcesses { get; init; } = 12;
    public ScanOptions Scan { get; init; } = ScanOptions.Full;
}

public enum AnalysisStage
{
    Scanning,
    ApplyingRules,
    AiAnalysis,
    Completed,
}

public sealed record AnalysisProgress(AnalysisStage Stage, string Message, double Fraction);

public interface IAnalysisService
{
    Task<AnalysisResult> AnalyzeAsync(AnalysisOptions options, IProgress<AnalysisProgress>? progress, CancellationToken cancellationToken);
    SafetyContext CreateSafetyContext(bool isElevated);
}

/// <summary>Shared, thread-safe in-memory state of the most recent results.</summary>
public interface ISystemStateStore
{
    event EventHandler? AnalysisUpdated;
    AnalysisResult? LatestAnalysis { get; }
    IReadOnlyList<StartupEntry>? LatestStartupEntries { get; }
    void SetAnalysis(AnalysisResult result);
    void SetStartupEntries(IReadOnlyList<StartupEntry> entries);
}
