using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.Core.Services;

/// <summary>
/// Orchestrates the analysis pipeline: scan, deterministic safety rules, rule-based classification,
/// optional local AI classification, and independent validation of AI output.
/// </summary>
public sealed class AnalysisService : IAnalysisService
{
    private readonly IProcessScanner _scanner;
    private readonly ISafetyPolicy _safety;
    private readonly IRuleBasedClassifier _rules;
    private readonly IAiProcessAnalyzer _ai;
    private readonly IRecommendationValidator _validator;
    private readonly ISettingsService _settings;
    private readonly IApplicationRuleRepository _userRules;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ISystemStateStore _state;
    private readonly ILogger<AnalysisService> _logger;

    public AnalysisService(
        IProcessScanner scanner,
        ISafetyPolicy safety,
        IRuleBasedClassifier rules,
        IAiProcessAnalyzer ai,
        IRecommendationValidator validator,
        ISettingsService settings,
        IApplicationRuleRepository userRules,
        ISystemInfoProvider systemInfo,
        ISystemStateStore state,
        ILogger<AnalysisService> logger)
    {
        _scanner = scanner;
        _safety = safety;
        _rules = rules;
        _ai = ai;
        _validator = validator;
        _settings = settings;
        _userRules = userRules;
        _systemInfo = systemInfo;
        _state = state;
        _logger = logger;
    }

    public SafetyContext CreateSafetyContext(bool isElevated) => new()
    {
        CurrentProcessId = Environment.ProcessId,
        CurrentSessionId = _systemInfo.CurrentSessionId,
        IsElevated = isElevated,
        UserRules = _userRules.Cached,
    };

    public async Task<AnalysisResult> AnalyzeAsync(AnalysisOptions options, IProgress<AnalysisProgress>? progress, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var settings = _settings.Current;

        progress?.Report(new AnalysisProgress(AnalysisStage.Scanning, "Collecting process and resource information", 0.05));
        var scan = await _scanner.ScanAsync(options.Scan, cancellationToken).ConfigureAwait(false);

        progress?.Report(new AnalysisProgress(AnalysisStage.ApplyingRules, "Applying safety rules", 0.4));
        var context = CreateSafetyContext(scan.IsElevated);
        var classified = new List<ClassifiedProcess>(scan.Processes.Count);
        foreach (var process in scan.Processes)
        {
            var safety = _safety.Evaluate(process, context);
            var recommendation = _rules.Classify(process, safety, settings.HighCpuThresholdPercent, settings.HighMemoryThresholdMb);
            classified.Add(new ClassifiedProcess(process, safety, recommendation));
        }

        var aiUsed = false;
        string? aiModel = null;
        string? aiStatus = null;
        var aiAssessed = 0;
        var aiRejected = 0;

        if (options.UseAi && settings.UseAiForAnalysis)
        {
            try
            {
                if (await _ai.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
                {
                    (classified, aiAssessed, aiRejected, aiModel, aiStatus) =
                        await RunAiAsync(classified, options.MaxAiProcesses, progress, cancellationToken).ConfigureAwait(false);
                    aiUsed = aiAssessed > 0;
                }
                else
                {
                    aiStatus = "No local AI model is ready. Results use deterministic safety rules only.";
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AI analysis failed; falling back to rule-based results");
                aiStatus = "AI analysis was unavailable (" + ex.Message + "). Results use deterministic safety rules only.";
            }
        }

        progress?.Report(new AnalysisProgress(AnalysisStage.Completed, "Analysis complete", 1));
        var result = new AnalysisResult
        {
            Timestamp = DateTimeOffset.Now,
            Scan = scan,
            Processes = classified,
            AiUsed = aiUsed,
            AiModelId = aiModel,
            AiStatusMessage = aiStatus,
            AiAssessedCount = aiAssessed,
            AiRejectedCount = aiRejected,
            Duration = stopwatch.Elapsed,
        };

        _state.SetAnalysis(result);
        _logger.LogInformation(
            "Analysis completed in {DurationMs} ms: {Count} processes, {Safe} safe to review, {Attention} require attention, {Protected} protected, AI assessed {AiCount} (rejected {AiRejected})",
            (long)stopwatch.Elapsed.TotalMilliseconds, classified.Count, result.SafeToReviewCount, result.RequiresAttentionCount, result.ProtectedCount, aiAssessed, aiRejected);
        return result;
    }

    private async Task<(List<ClassifiedProcess>, int, int, string?, string?)> RunAiAsync(
        List<ClassifiedProcess> classified, int maxProcesses, IProgress<AnalysisProgress>? progress, CancellationToken cancellationToken)
    {
        // One representative per executable: many processes (browser helpers etc.) share an image.
        var groups = classified
            .Where(IsAiCandidate)
            .GroupBy(c => GroupKey(c.Process), StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Key = g.Key, Representative = g.OrderByDescending(c => c.Process.WorkingSetBytes).First(), TotalMemory = g.Sum(c => c.Process.WorkingSetBytes), TotalCpu = g.Sum(c => c.Process.CpuPercent) })
            .OrderBy(g => g.Representative.Recommendation.IsPurposeKnown ? 1 : 0)
            .ThenByDescending(g => g.TotalMemory + (long)(g.TotalCpu * 50_000_000))
            .Take(Math.Max(1, maxProcesses))
            .ToList();

        if (groups.Count == 0)
        {
            return (classified, 0, 0, null, "No processes needed AI analysis.");
        }

        progress?.Report(new AnalysisProgress(AnalysisStage.AiAnalysis, $"Local AI is analyzing {groups.Count} applications", 0.5));
        var aiProgress = new InlineProgress<int>(done =>
            progress?.Report(new AnalysisProgress(AnalysisStage.AiAnalysis, $"Local AI analyzed {done} of {groups.Count} applications", 0.5 + 0.45 * done / groups.Count)));

        var representatives = groups.Select(g => g.Representative).ToList();
        var batch = await _ai.AnalyzeAsync(representatives, aiProgress, cancellationToken).ConfigureAwait(false);

        var byKey = new Dictionary<string, AiAssessment>(StringComparer.OrdinalIgnoreCase);
        foreach (var assessment in batch.Assessments)
        {
            if (assessment.Id >= 0 && assessment.Id < representatives.Count)
            {
                byKey[GroupKey(representatives[assessment.Id].Process)] = assessment;
            }
        }

        var merged = classified
            .Select(c => IsAiCandidate(c) && byKey.TryGetValue(GroupKey(c.Process), out var ai)
                ? c with { Recommendation = _validator.Merge(c.Recommendation, ai, c.Process, c.Safety) }
                : c)
            .ToList();

        var status = batch.Errors.Count > 0 ? string.Join(" ", batch.Errors.Take(3)) : null;
        return (merged, byKey.Count, batch.RejectedCount, batch.ModelId, status);
    }

    private static bool IsAiCandidate(ClassifiedProcess c) =>
        !c.Safety.IsProtected
        && !c.Safety.IsUserExcluded
        && !c.Safety.IsSuspicious
        && c.Process.IsInCurrentSession;

    private static string GroupKey(ProcessInfo p) => p.ExecutablePath ?? p.Name;
}
