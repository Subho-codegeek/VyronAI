using Vyron.Core.Models;

namespace Vyron.Core.Services;

public sealed record LoadSummary(double PeakCpu, double AverageCpu, double PeakMemory, double? PeakDisk, IReadOnlyList<string> Alerts);

/// <summary>Detects sustained (not momentary) system load from recent monitoring samples.</summary>
public static class LoadAnalyzer
{
    public const double SustainedCpuPercent = 85;
    public const double HighMemoryPercent = 90;
    public const double SustainedDiskPercent = 90;

    public static LoadSummary Summarize(IReadOnlyList<SystemMetricsSample> samples, TimeSpan sustainedWindow)
    {
        if (samples.Count == 0)
        {
            return new LoadSummary(0, 0, 0, null, []);
        }

        var disks = samples.Where(s => s.DiskActivePercent.HasValue).Select(s => s.DiskActivePercent!.Value).ToList();
        var latest = samples[^1];
        var windowStart = latest.Timestamp - sustainedWindow;
        var window = samples.Where(s => s.Timestamp >= windowStart).ToList();
        // Require most of the window to be observed so a single spike right after start-up is not "sustained".
        var covered = window.Count >= 3 && latest.Timestamp - window[0].Timestamp >= sustainedWindow * 0.8;

        var alerts = new List<string>();
        if (covered)
        {
            var cpu = window.Average(s => s.CpuPercent);
            if (cpu >= SustainedCpuPercent)
            {
                alerts.Add($"CPU usage has averaged {cpu:0}% over the last {Describe(sustainedWindow)}.");
            }
            var windowDisks = window.Where(s => s.DiskActivePercent.HasValue).Select(s => s.DiskActivePercent!.Value).ToList();
            if (windowDisks.Count >= 3 && windowDisks.Average() is var disk && disk >= SustainedDiskPercent)
            {
                alerts.Add($"The disk has been {disk:0}% busy over the last {Describe(sustainedWindow)}.");
            }
            if (window.Min(s => s.MemoryUsedPercent) >= HighMemoryPercent)
            {
                alerts.Add($"Memory usage has stayed above {HighMemoryPercent:0}% over the last {Describe(sustainedWindow)}.");
            }
        }

        return new LoadSummary(
            samples.Max(s => s.CpuPercent),
            samples.Average(s => s.CpuPercent),
            samples.Max(s => s.MemoryUsedPercent),
            disks.Count > 0 ? disks.Max() : null,
            alerts);
    }

    private static string Describe(TimeSpan window) =>
        window.TotalMinutes >= 2 ? $"{window.TotalMinutes:0} minutes" : window.TotalMinutes >= 1 ? "minute" : $"{window.TotalSeconds:0} seconds";
}
