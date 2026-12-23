using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Vyron.AI.Prompts;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.AI.Assistant;

/// <summary>
/// Conversational assistant grounded in the live system inventory. With no model installed it answers
/// common questions deterministically from the same real data.
/// </summary>
public sealed class AssistantService : IAssistantService
{
    private static readonly TimeSpan FreshnessWindow = TimeSpan.FromMinutes(2);
    private readonly ILocalInferenceEngine _engine;
    private readonly ISystemStateStore _state;
    private readonly IProcessScanner _scanner;
    private readonly ILogger<AssistantService> _logger;

    public AssistantService(ILocalInferenceEngine engine, ISystemStateStore state, IProcessScanner scanner, ILogger<AssistantService> logger)
    {
        _engine = engine;
        _state = state;
        _scanner = scanner;
        _logger = logger;
    }

    public Task<bool> IsAiAvailableAsync(CancellationToken cancellationToken) => _engine.IsModelAvailableAsync(cancellationToken);

    public async IAsyncEnumerable<string> AskAsync(string question, IReadOnlyList<ChatMessage> history, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        question = PromptLibrary.Sanitize(question, 1000) ?? string.Empty;
        if (question.Length == 0)
        {
            yield break;
        }

        var snapshot = await GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var analysis = _state.LatestAnalysis;

        if (!await _engine.IsModelAvailableAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return DeterministicAssistant.Answer(question, snapshot, analysis);
            yield return "\n\n_Install a local AI model in AI Model Manager for conversational answers. This reply was generated from rules using your live system data._";
            yield break;
        }

        var context = SystemContextBuilder.Build(snapshot, analysis, _state.LatestStartupEntries);
        var messages = history
            .Where(m => m.Role != ChatRole.System)
            .TakeLast(6)
            .Select(m => m with { Content = Format.Truncate(m.Content, 1200) })
            .Append(new ChatMessage(ChatRole.User, question))
            .ToList();

        var request = new InferenceRequest
        {
            SystemPrompt = PromptLibrary.BuildAssistantSystemPrompt(System.Globalization.CultureInfo.CurrentUICulture) + "\n\nSYSTEM DATA\n" + context,
            Messages = messages,
            MaxTokens = 450,
            Temperature = 0.6f,
            Timeout = TimeSpan.FromMinutes(3),
        };

        await using var enumerator = _engine.StreamAsync(request, cancellationToken).GetAsyncEnumerator(cancellationToken);
        var filter = new ThinkFilter();
        string? failure = null;
        while (true)
        {
            string piece;
            try
            {
                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }
                piece = enumerator.Current;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                failure = "The local AI took too long to answer. Try a shorter question.";
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Assistant inference failed");
                failure = ex is InsufficientMemoryException or Inference.ModelUnavailableException
                    ? ex.Message
                    : "The local AI could not answer: " + ex.Message;
                break;
            }

            var visible = filter.Push(piece);
            if (visible.Length > 0)
            {
                yield return visible;
            }
        }

        if (failure is not null)
        {
            yield return "\n\n" + failure + "\n\n" + DeterministicAssistant.Answer(question, snapshot, analysis);
        }
    }

    private async Task<ProcessScanResult?> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        var analysis = _state.LatestAnalysis;
        if (analysis is not null && DateTimeOffset.Now - analysis.Timestamp < FreshnessWindow)
        {
            return analysis.Scan;
        }
        try
        {
            return await _scanner.ScanAsync(ScanOptions.Quick with { SampleWindow = TimeSpan.FromSeconds(1) }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not refresh system snapshot for assistant");
            return analysis?.Scan;
        }
    }

    /// <summary>Removes any &lt;think&gt; blocks from streamed output.</summary>
    private sealed class ThinkFilter
    {
        private readonly StringBuilder _pending = new();
        private bool _inThink;

        public string Push(string piece)
        {
            _pending.Append(piece);
            var text = _pending.ToString();
            var output = new StringBuilder();
            var i = 0;
            while (i < text.Length)
            {
                if (_inThink)
                {
                    var end = text.IndexOf("</think>", i, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        _pending.Clear().Append(text[i..]);
                        return output.ToString();
                    }
                    _inThink = false;
                    i = end + "</think>".Length;
                    continue;
                }
                var start = text.IndexOf("<think>", i, StringComparison.Ordinal);
                if (start < 0)
                {
                    // Keep a possible partial tag at the end for the next chunk.
                    var tail = text.LastIndexOf('<');
                    if (tail >= i && text.Length - tail < "<think>".Length && "<think>".StartsWith(text[tail..], StringComparison.Ordinal))
                    {
                        output.Append(text, i, tail - i);
                        _pending.Clear().Append(text[tail..]);
                        return output.ToString();
                    }
                    output.Append(text, i, text.Length - i);
                    break;
                }
                output.Append(text, i, start - i);
                _inThink = true;
                i = start + "<think>".Length;
            }
            _pending.Clear();
            return output.ToString();
        }
    }
}

internal static class SystemContextBuilder
{
    public static string Build(ProcessScanResult? scan, AnalysisResult? analysis, IReadOnlyList<StartupEntry>? startup)
    {
        var sb = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        if (scan is null)
        {
            return "No system data is available yet.";
        }

        var m = scan.Metrics;
        sb.AppendLine(culture, $"Collected: {scan.Timestamp:yyyy-MM-dd HH:mm}.");
        sb.AppendLine(culture, $"CPU usage: {m.CpuPercent:0}% across {m.LogicalProcessorCount} logical processors.");
        sb.AppendLine(culture, $"Memory: {Format.Bytes(m.MemoryUsedBytes)} of {Format.Bytes(m.MemoryTotalBytes)} in use ({m.MemoryUsedPercent:0}%); {Format.Bytes(m.MemoryAvailableBytes)} available. File cache: {Format.Bytes(m.SystemCacheBytes)} (reclaimed automatically when needed).");
        if (m.DiskActivePercent is { } disk)
        {
            sb.AppendLine(culture, $"Disk active time: {disk:0}%; read {Format.Rate(m.DiskReadBytesPerSec ?? 0)}, write {Format.Rate(m.DiskWriteBytesPerSec ?? 0)}.");
        }
        sb.AppendLine(culture, $"Uptime: {Format.Duration(m.Uptime)}. Processes: {scan.Processes.Count} ({scan.Processes.Count(p => p.IsBackground)} without a visible window).");

        var groups = scan.Processes
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Name = g.Key, Count = g.Count(), Cpu = g.Sum(p => p.CpuPercent), Memory = g.Sum(p => p.WorkingSetBytes), Window = g.Any(p => p.HasVisibleWindow) })
            .ToList();

        sb.AppendLine("Top CPU (grouped by name):");
        foreach (var g in groups.OrderByDescending(g => g.Cpu).Take(8))
        {
            sb.AppendLine(culture, $"- {g.Name}{(g.Count > 1 ? $" x{g.Count}" : string.Empty)}: {g.Cpu:0.0}% CPU, {Format.Bytes(g.Memory)}{(g.Window ? ", has window" : string.Empty)}");
        }
        sb.AppendLine("Top memory (grouped by name):");
        foreach (var g in groups.OrderByDescending(g => g.Memory).Take(8))
        {
            sb.AppendLine(culture, $"- {g.Name}{(g.Count > 1 ? $" x{g.Count}" : string.Empty)}: {Format.Bytes(g.Memory)}, {g.Cpu:0.0}% CPU{(g.Window ? ", has window" : string.Empty)}");
        }

        if (analysis is not null)
        {
            sb.AppendLine(culture, $"Latest analysis ({analysis.Timestamp:HH:mm}): {analysis.SafeToReviewCount} safe to review, {analysis.RequiresAttentionCount} require attention, {analysis.ProtectedCount} protected.");
            AppendCategory(sb, analysis, ProcessClassification.SafeToReview, "Safe to review (the only apps that may be suggested for closing)", 8);
            AppendCategory(sb, analysis, ProcessClassification.RequiresAttention, "Requires attention (NOT safe to close without checking; largest)", 6);
        }
        else
        {
            sb.AppendLine("No optimization analysis has been run yet (the user can run System Scan).");
        }

        if (startup is not null)
        {
            var enabled = startup.Count(s => s.IsEnabled && s.Kind != StartupLocationKind.ScheduledTask);
            var disabled = startup.Count(s => !s.IsEnabled && s.Kind != StartupLocationKind.ScheduledTask);
            sb.AppendLine(culture, $"Startup apps: {enabled} enabled, {disabled} disabled.");
        }

        return sb.ToString();
    }

    private static void AppendCategory(StringBuilder sb, AnalysisResult analysis, ProcessClassification classification, string title, int take)
    {
        var items = analysis.Processes
            .Where(p => p.Recommendation.Classification == classification && !p.Recommendation.IsUserExcluded)
            .GroupBy(p => p.Process.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { g.Key, Memory = g.Sum(x => x.Process.WorkingSetBytes), g.First().Recommendation })
            .OrderByDescending(x => x.Memory)
            .Take(take)
            .ToList();
        if (items.Count == 0)
        {
            return;
        }
        sb.AppendLine(title + ":");
        foreach (var item in items)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- {item.Key}: {Format.Bytes(item.Memory)}; purpose: {Format.Truncate(item.Recommendation.Purpose, 70)}; reason: {Format.Truncate(item.Recommendation.Reason, 110)}");
        }
    }
}
