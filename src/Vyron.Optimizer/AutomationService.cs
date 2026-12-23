using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Optimizer;

/// <summary>
/// Optional automatic optimization. Runs only while Vyron is running, only when explicitly enabled,
/// and only for verified, low-risk known applications that have stayed idle for the configured time.
/// Uses deterministic rules exclusively; AI output never triggers an automatic action.
/// </summary>
public sealed class AutomationService : IAutomationService, IDisposable
{
    private static readonly TimeSpan ObservationInterval = TimeSpan.FromMinutes(5);
    private const double IdleCpuPercent = 0.5;
    private const double IdleIoBytesPerSec = 10 * 1024;

    private readonly IAnalysisService _analysis;
    private readonly IOptimizationService _optimizer;
    private readonly ISettingsService _settings;
    private readonly ILogger<AutomationService> _logger;
    private readonly Dictionary<ProcessIdentity, DateTimeOffset> _idleSince = [];
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private CancellationTokenSource? _loopCts;
    private CancellationTokenSource? _runCts;
    private DateTimeOffset _lastActionRun = DateTimeOffset.MinValue;

    public AutomationService(IAnalysisService analysis, IOptimizationService optimizer, ISettingsService settings, ILogger<AutomationService> logger)
    {
        _analysis = analysis;
        _optimizer = optimizer;
        _settings = settings;
        _logger = logger;
        _settings.SettingsChanged += OnSettingsChanged;
    }

    public event EventHandler<AutomationRunResult>? RunCompleted;

    public bool IsRunning => _loopCts is not null;

    public DateTimeOffset? LastRun { get; private set; }

    public void Start()
    {
        if (_loopCts is not null || !IsAllowed(_settings.Current))
        {
            return;
        }
        _loopCts = new CancellationTokenSource();
        _ = LoopAsync(_loopCts.Token);
        _logger.LogInformation("Automatic optimization started");
    }

    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _loopCts, null);
        if (cts is null)
        {
            return;
        }
        cts.Cancel();
        cts.Dispose();
        _logger.LogInformation("Automatic optimization stopped");
    }

    public async Task EmergencyStopAsync()
    {
        _runCts?.Cancel();
        Stop();
        await _settings.UpdateAsync(s => s with { Automation = s.Automation with { EmergencyStop = true } }, CancellationToken.None).ConfigureAwait(false);
        _logger.LogWarning("Automation emergency stop activated");
    }

    public async Task<AutomationRunResult> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!IsAllowed(_settings.Current))
        {
            return new AutomationRunResult(DateTimeOffset.Now, 0, null, "Automatic optimization is not enabled.");
        }
        return await ObserveAndActAsync(forceAct: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (IsAllowed(_settings.Current))
                {
                    try
                    {
                        await ObserveAndActAsync(forceAct: false, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(ex, "Automatic optimization cycle failed");
                    }
                }
                await Task.Delay(ObservationInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<AutomationRunResult> ObserveAndActAsync(bool forceAct, CancellationToken cancellationToken)
    {
        if (!await _runGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new AutomationRunResult(DateTimeOffset.Now, 0, null, "An automation cycle is already running.");
        }

        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runCts = runCts;
        try
        {
            var settings = _settings.Current;
            var automation = settings.Automation;
            var analysis = await _analysis.AnalyzeAsync(new AnalysisOptions { UseAi = false }, null, runCts.Token).ConfigureAwait(false);
            var now = DateTimeOffset.Now;
            UpdateIdleTracking(analysis, now);

            var due = forceAct || now - _lastActionRun >= TimeSpan.FromMinutes(automation.IntervalMinutes);
            if (!due)
            {
                return new AutomationRunResult(now, 0, null, "Observation recorded.");
            }
            _lastActionRun = now;

            var candidates = SelectCandidates(analysis, automation, now).Take(automation.MaxActionsPerRun).ToList();
            LastRun = now;
            if (candidates.Count == 0)
            {
                var none = new AutomationRunResult(now, 0, null, "No applications met the automatic optimization rules.");
                RunCompleted?.Invoke(this, none);
                return none;
            }

            // Re-check the kill switch immediately before acting.
            if (!IsAllowed(_settings.Current))
            {
                return new AutomationRunResult(now, candidates.Count, null, "Automatic optimization was turned off.");
            }

            var plan = new OptimizationPlan
            {
                Origin = ActionOrigin.Automatic,
                UserConfirmed = false,
                Targets = candidates.Select(c => new TerminationTarget(c.Process.Identity, c.Process.Name, c.Recommendation.Classification, c.Recommendation.Risk)).ToList(),
            };
            var report = await _optimizer.ExecuteAsync(plan, null, runCts.Token).ConfigureAwait(false);
            var result = new AutomationRunResult(now, candidates.Count, report, $"Closed {report.SucceededCount} of {candidates.Count} idle application(s).");
            RunCompleted?.Invoke(this, result);
            return result;
        }
        finally
        {
            _runCts = null;
            _runGate.Release();
        }
    }

    internal IEnumerable<ClassifiedProcess> SelectCandidates(AnalysisResult analysis, AutomationSettings automation, DateTimeOffset now)
    {
        var minimumIdle = TimeSpan.FromMinutes(automation.MinimumIdleMinutes);
        foreach (var c in analysis.Processes)
        {
            var known = c.Safety.KnownApplication;
            if (c.Recommendation.Classification != ProcessClassification.SafeToReview
                || c.Recommendation.Risk != RiskLevel.Low
                || c.Recommendation.Source == RecommendationSource.LocalAi
                || c.Safety.IsProtected || c.Safety.IsSuspicious || c.Safety.IsUserExcluded || !c.Safety.IsTerminationEligible
                || !c.Safety.KnownApplicationVerified || known is null || !known.AllowAutomation
                || (!automation.AllowedKinds.Contains(known.Kind) && !automation.AllowedApplicationIds.Contains(known.Id, StringComparer.OrdinalIgnoreCase))
                || (automation.RequireSignedExecutables && !c.Process.Signature.IsValid))
            {
                continue;
            }
            if (_idleSince.TryGetValue(c.Process.Identity, out var since) && now - since >= minimumIdle)
            {
                yield return c;
            }
        }
    }

    internal void UpdateIdleTracking(AnalysisResult analysis, DateTimeOffset now)
    {
        var alive = new HashSet<ProcessIdentity>();
        foreach (var c in analysis.Processes)
        {
            var p = c.Process;
            alive.Add(p.Identity);
            var idle = p.HasCpuSample && p.CpuPercent < IdleCpuPercent && p.IoTotalBytesPerSec < IdleIoBytesPerSec
                && !p.HasVisibleWindow && !p.HasActiveAudio && !c.Safety.HasActiveWork;
            if (idle)
            {
                _idleSince.TryAdd(p.Identity, now);
            }
            else
            {
                _idleSince.Remove(p.Identity);
            }
        }
        foreach (var key in _idleSince.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            _idleSince.Remove(key);
        }
    }

    private static bool IsAllowed(AppSettings settings) =>
        settings.OptimizationMode == OptimizationMode.Automatic && settings.Automation.Enabled && !settings.Automation.EmergencyStop;

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (!IsAllowed(settings))
        {
            _runCts?.Cancel();
            Stop();
        }
        else
        {
            Start();
        }
    }

    public void Dispose()
    {
        _settings.SettingsChanged -= OnSettingsChanged;
        Stop();
        _runGate.Dispose();
    }
}
