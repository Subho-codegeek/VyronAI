using System.Globalization;
using System.Text;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.AI.Assistant;

/// <summary>
/// Rule-based answers for common questions, built only from measured data. Used when no model is
/// installed or inference fails, so the assistant never fabricates information.
/// </summary>
public static class DeterministicAssistant
{
    public static string Answer(string question, ProcessScanResult? scan, AnalysisResult? analysis)
    {
        if (scan is null)
        {
            return "I don't have current system data yet. Run a System Scan and ask again.";
        }

        var q = question.ToLowerInvariant();
        var named = FindNamedProcess(q, scan, analysis);
        if (named is not null)
        {
            return named;
        }
        if (ContainsAny(q, "ram", "memory"))
        {
            return MemoryAnswer(scan);
        }
        if (ContainsAny(q, "cpu", "processor", "slow", "lag", "fan", "hot"))
        {
            return CpuAnswer(scan) + (ContainsAny(q, "slow", "lag") ? "\n\n" + MemoryAnswer(scan) : string.Empty);
        }
        if (ContainsAny(q, "optimi", "unnecessar", "close", "background", "free up", "speed up", "improve"))
        {
            return OpportunityAnswer(analysis);
        }
        if (ContainsAny(q, "disk", "drive", "storage", "ssd"))
        {
            return DiskAnswer(scan);
        }
        return Summary(scan, analysis);
    }

    private static string MemoryAnswer(ProcessScanResult scan)
    {
        var m = scan.Metrics;
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.CurrentCulture, $"Memory in use: {Format.Bytes(m.MemoryUsedBytes)} of {Format.Bytes(m.MemoryTotalBytes)} ({m.MemoryUsedPercent:0}%). Available: {Format.Bytes(m.MemoryAvailableBytes)}.");
        sb.AppendLine(CultureInfo.CurrentCulture, $"Windows is also using {Format.Bytes(m.SystemCacheBytes)} as file cache; that memory is released automatically when applications need it, so it is not wasted.");
        sb.AppendLine("Largest memory users:");
        foreach (var g in TopBy(scan, g => g.Memory, 6))
        {
            sb.AppendLine(CultureInfo.CurrentCulture, $"- {g.Name}{Count(g.Count)}: {Format.Bytes(g.Memory)}{(g.Window ? " (open window)" : string.Empty)}");
        }
        return sb.ToString().TrimEnd();
    }

    private static string CpuAnswer(ProcessScanResult scan)
    {
        var m = scan.Metrics;
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.CurrentCulture, $"Overall CPU usage: {m.CpuPercent:0}%.");
        sb.AppendLine("Highest CPU users right now:");
        foreach (var g in TopBy(scan, g => g.Cpu, 6))
        {
            sb.AppendLine(CultureInfo.CurrentCulture, $"- {g.Name}{Count(g.Count)}: {g.Cpu:0.0}% CPU");
        }
        return sb.ToString().TrimEnd();
    }

    private static string DiskAnswer(ProcessScanResult scan)
    {
        var m = scan.Metrics;
        if (m.DiskActivePercent is not { } active)
        {
            return "Disk activity counters are not available on this PC.";
        }
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.CurrentCulture, $"Disk active time: {active:0}% (read {Format.Rate(m.DiskReadBytesPerSec ?? 0)}, write {Format.Rate(m.DiskWriteBytesPerSec ?? 0)}).");
        sb.AppendLine("Processes with the most I/O activity:");
        foreach (var p in scan.Processes.OrderByDescending(p => p.IoTotalBytesPerSec).Take(5))
        {
            sb.AppendLine(CultureInfo.CurrentCulture, $"- {p.Name}: {Format.Rate(p.IoTotalBytesPerSec)}");
        }
        return sb.ToString().TrimEnd();
    }

    private static string OpportunityAnswer(AnalysisResult? analysis)
    {
        if (analysis is null)
        {
            return "Run a System Scan first. Vyron will then list background applications that are safe to review.";
        }
        var safe = analysis.Processes
            .Where(p => p.Recommendation.Classification == ProcessClassification.SafeToReview && !p.Recommendation.IsUserExcluded)
            .GroupBy(p => p.Process.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { g.Key, Memory = g.Sum(x => x.Process.WorkingSetBytes), g.First().Recommendation })
            .OrderByDescending(x => x.Memory)
            .ToList();
        if (safe.Count == 0)
        {
            return $"The latest scan ({analysis.Timestamp:t}) found no background applications that are safe to close. {analysis.RequiresAttentionCount} items need your review on the Processes page.";
        }
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.CurrentCulture, $"The latest scan ({analysis.Timestamp:t}) found {safe.Count} application(s) that are safe to review:");
        foreach (var item in safe.Take(8))
        {
            sb.AppendLine(CultureInfo.CurrentCulture, $"- {item.Key} ({Format.Bytes(item.Memory)}): {item.Recommendation.Purpose}");
        }
        sb.AppendLine("Select them on the Processes page and choose Optimize Selected to close them after confirming.");
        return sb.ToString().TrimEnd();
    }

    private static string? FindNamedProcess(string question, ProcessScanResult scan, AnalysisResult? analysis)
    {
        var match = scan.Processes
            .Select(p => p.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => n.Length > 3)
            .OrderByDescending(n => n.Length)
            .FirstOrDefault(n => question.Contains(n.ToLowerInvariant(), StringComparison.Ordinal)
                || question.Contains(Path.GetFileNameWithoutExtension(n).ToLowerInvariant() + " ", StringComparison.Ordinal)
                || question.EndsWith(Path.GetFileNameWithoutExtension(n).ToLowerInvariant(), StringComparison.Ordinal));
        if (match is null)
        {
            return null;
        }

        var instances = scan.Processes.Where(p => p.Name.Equals(match, StringComparison.OrdinalIgnoreCase)).ToList();
        var classified = analysis?.Processes.FirstOrDefault(c => c.Process.Name.Equals(match, StringComparison.OrdinalIgnoreCase));
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.CurrentCulture, $"{match}: {instances.Count} instance(s), {Format.Bytes(instances.Sum(p => p.WorkingSetBytes))} memory, {instances.Sum(p => p.CpuPercent):0.0}% CPU.");
        var publisher = instances.Select(p => p.Publisher).FirstOrDefault(p => p is not null);
        if (publisher is not null)
        {
            sb.AppendLine(CultureInfo.CurrentCulture, $"Publisher: {publisher}.");
        }
        if (classified is not null)
        {
            var r = classified.Recommendation;
            sb.AppendLine(CultureInfo.CurrentCulture, $"Assessment: {Describe(r.Classification)} (risk {r.Risk.ToString().ToLowerInvariant()}). Purpose: {r.Purpose}.");
            sb.AppendLine(r.Reason);
        }
        else
        {
            sb.AppendLine("Run a System Scan to get a safety assessment for it.");
        }
        return sb.ToString().TrimEnd();
    }

    private static string Summary(ProcessScanResult scan, AnalysisResult? analysis)
    {
        var m = scan.Metrics;
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.CurrentCulture, $"CPU {m.CpuPercent:0}%, memory {m.MemoryUsedPercent:0}% used ({Format.Bytes(m.MemoryAvailableBytes)} available), {scan.Processes.Count} processes.");
        if (analysis is not null)
        {
            sb.AppendLine(CultureInfo.CurrentCulture, $"Latest analysis: {analysis.SafeToReviewCount} safe to review, {analysis.RequiresAttentionCount} require attention, {analysis.ProtectedCount} protected.");
        }
        sb.AppendLine("You can ask about memory, CPU, disk activity, what can be optimized, or a specific process by name.");
        return sb.ToString().TrimEnd();
    }

    private static string Describe(ProcessClassification c) => c switch
    {
        ProcessClassification.SafeToReview => "safe to review",
        ProcessClassification.RequiresAttention => "requires attention",
        _ => "protected",
    };

    private sealed record Group(string Name, int Count, double Cpu, long Memory, bool Window);

    private static IEnumerable<Group> TopBy(ProcessScanResult scan, Func<Group, double> key, int take) => scan.Processes
        .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        .Select(g => new Group(g.Key, g.Count(), g.Sum(p => p.CpuPercent), g.Sum(p => p.WorkingSetBytes), g.Any(p => p.HasVisibleWindow)))
        .OrderByDescending(key)
        .Take(take);

    private static string Count(int count) => count > 1 ? $" (x{count})" : string.Empty;

    private static bool ContainsAny(string text, params string[] words) => words.Any(w => text.Contains(w, StringComparison.Ordinal));
}
