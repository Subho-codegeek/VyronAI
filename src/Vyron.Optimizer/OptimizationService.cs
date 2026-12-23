using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Optimizer;

/// <summary>
/// Executes an optimization plan: measures the system, re-scans, validates every target against fresh
/// data through the termination guard, executes approved actions, measures again and records a report.
/// </summary>
public sealed class OptimizationService : IOptimizationService
{
    private static readonly TimeSpan MeasurementWindow = TimeSpan.FromSeconds(1);
    private readonly IProcessScanner _scanner;
    private readonly ISafetyPolicy _safety;
    private readonly ITerminationGuard _guard;
    private readonly IProcessTerminator _terminator;
    private readonly ISystemMetricsProvider _metrics;
    private readonly IAnalysisService _analysis;
    private readonly ISettingsService _settings;
    private readonly IHistoryRepository _history;
    private readonly ILogger<OptimizationService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public OptimizationService(
        IProcessScanner scanner,
        ISafetyPolicy safety,
        ITerminationGuard guard,
        IProcessTerminator terminator,
        ISystemMetricsProvider metrics,
        IAnalysisService analysis,
        ISettingsService settings,
        IHistoryRepository history,
        ILogger<OptimizationService> logger)
    {
        _scanner = scanner;
        _safety = safety;
        _guard = guard;
        _terminator = terminator;
        _metrics = metrics;
        _analysis = analysis;
        _settings = settings;
        _history = history;
        _logger = logger;
    }

    public async Task<OptimizationReport> ExecuteAsync(OptimizationPlan plan, IProgress<OptimizationProgress>? progress, CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Another optimization is already running.");
        }

        try
        {
            var started = DateTimeOffset.Now;
            var targets = plan.Targets.DistinctBy(t => t.Identity).ToList();
            progress?.Report(new OptimizationProgress(0, targets.Count, "Measuring current system usage"));
            var before = await MeasureAsync(cancellationToken).ConfigureAwait(false);

            progress?.Report(new OptimizationProgress(0, targets.Count, "Re-validating processes"));
            var fresh = await _scanner.ScanAsync(ScanOptions.Full with { IncludeAudioSessions = true, SampleWindow = TimeSpan.FromSeconds(1) }, cancellationToken).ConfigureAwait(false);
            var context = _analysis.CreateSafetyContext(fresh.IsElevated);
            var byPid = fresh.Processes.ToDictionary(p => p.ProcessId);
            var automation = _settings.Current.Automation;

            var actions = new List<ActionRecord>();
            var warnings = new List<string>();
            long memoryHeld = 0;

            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (cancellationToken.IsCancellationRequested)
                {
                    actions.AddRange(targets.Skip(i).Select(t => Record(t, plan.Origin, ActionOutcome.Cancelled, "Cancelled before this item was processed.", null)));
                    break;
                }

                progress?.Report(new OptimizationProgress(i, targets.Count, target.ProcessName));
                var current = byPid.GetValueOrDefault(target.Identity.ProcessId);
                var safety = current is null ? null : _safety.Evaluate(current, context);
                var request = new TerminationRequest { Target = target, Origin = plan.Origin, UserConfirmed = plan.UserConfirmed };
                var decision = _guard.Validate(request, current, safety, automation);

                if (!decision.Allowed)
                {
                    actions.Add(Record(target, plan.Origin, ActionOutcome.Rejected, string.Join(" ", decision.Reasons), current));
                    _logger.LogInformation("Rejected termination of {Name} (PID {Pid}): {Reasons}", target.ProcessName, target.Identity.ProcessId, string.Join(" ", decision.Reasons));
                    continue;
                }

                warnings.AddRange(decision.Warnings.Select(w => $"{target.ProcessName}: {w}"));
                TerminationResult result;
                try
                {
                    result = await _terminator.TerminateAsync(request, current!, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    actions.Add(Record(target, plan.Origin, ActionOutcome.Cancelled, "Cancelled.", current));
                    continue;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected failure terminating {Name}", target.ProcessName);
                    result = new TerminationResult { Identity = target.Identity, ProcessName = target.ProcessName, Outcome = ActionOutcome.Failed, Message = ex.Message };
                }

                if (result.Outcome == ActionOutcome.Succeeded)
                {
                    memoryHeld += result.PrivateBytesAtTerminationBytes;
                }
                actions.Add(Record(target, plan.Origin, result.Outcome, result.Message, current));
            }

            progress?.Report(new OptimizationProgress(targets.Count, targets.Count, "Measuring results"));
            SystemMetricsSample? after = null;
            if (!cancellationToken.IsCancellationRequested)
            {
                if (actions.Any(a => a.Outcome == ActionOutcome.Succeeded))
                {
                    await Task.Delay(plan.SettleTime, cancellationToken).ConfigureAwait(false);
                }
                after = await MeasureAsync(cancellationToken).ConfigureAwait(false);
            }

            var report = new OptimizationReport
            {
                StartedAt = started,
                CompletedAt = DateTimeOffset.Now,
                Origin = plan.Origin,
                Actions = actions,
                Before = before,
                After = after,
                Warnings = warnings,
                MemoryHeldByTerminatedProcessesBytes = memoryHeld,
            };

            try
            {
                await _history.SaveReportAsync(report, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save optimization report");
            }

            _logger.LogInformation("Optimization finished: {Succeeded} succeeded, {Failed} failed, {Rejected} rejected (origin {Origin})",
                report.SucceededCount, report.FailedCount, report.RejectedCount, plan.Origin);
            return report;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>System metrics over a quiet one-second window (no scanning work inside the window).</summary>
    private async Task<SystemMetricsSample> MeasureAsync(CancellationToken cancellationToken)
    {
        _metrics.Sample();
        await Task.Delay(MeasurementWindow, cancellationToken).ConfigureAwait(false);
        return _metrics.Sample();
    }

    private static ActionRecord Record(TerminationTarget target, ActionOrigin origin, ActionOutcome outcome, string message, ProcessInfo? current) => new()
    {
        Type = OptimizationActionType.TerminateProcess,
        TargetName = target.ProcessName,
        TargetPath = target.Identity.ExecutablePath,
        ProcessId = target.Identity.ProcessId,
        Origin = origin,
        Outcome = outcome,
        Message = message,
        IsReversible = false,
        ReversalNote = "Ending a process cannot be undone. Start the application again to restore it.",
        MemoryAtActionBytes = current?.PrivateBytes,
    };
}
