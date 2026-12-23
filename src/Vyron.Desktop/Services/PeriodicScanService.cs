using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Desktop.Services;

/// <summary>
/// Optional periodic rule-based analysis (Settings → Scan frequency). Runs only while Vyron is open;
/// disabled by default to avoid unnecessary background work.
/// </summary>
public sealed class PeriodicScanService : IDisposable
{
    private readonly IAnalysisService _analysis;
    private readonly ISettingsService _settings;
    private readonly IHistoryRepository _history;
    private readonly ILogger<PeriodicScanService> _logger;
    private CancellationTokenSource? _cts;
    private int _intervalMinutes;

    public PeriodicScanService(IAnalysisService analysis, ISettingsService settings, IHistoryRepository history, ILogger<PeriodicScanService> logger)
    {
        _analysis = analysis;
        _settings = settings;
        _history = history;
        _logger = logger;
        _settings.SettingsChanged += (_, s) => Configure(s);
    }

    public void Configure(AppSettings settings)
    {
        if (settings.PeriodicScanIntervalMinutes == _intervalMinutes && (_cts is not null || _intervalMinutes == 0))
        {
            return;
        }
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _intervalMinutes = settings.PeriodicScanIntervalMinutes;
        if (_intervalMinutes <= 0)
        {
            return;
        }
        _cts = new CancellationTokenSource();
        _ = LoopAsync(TimeSpan.FromMinutes(_intervalMinutes), _cts.Token);
    }

    private async Task LoopAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                try
                {
                    var result = await _analysis.AnalyzeAsync(new AnalysisOptions { UseAi = false }, null, cancellationToken);
                    if (_settings.Current.Privacy.StoreScanHistory)
                    {
                        await _history.SaveScanAsync(ScanRecordFactory.From(result), cancellationToken);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Periodic scan failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}

public static class ScanRecordFactory
{
    public static ScanRecord From(AnalysisResult result) => new()
    {
        Timestamp = result.Timestamp,
        ProcessCount = result.Scan.Processes.Count,
        BackgroundProcessCount = result.Scan.Processes.Count(p => p.IsBackground),
        SafeToReviewCount = result.SafeToReviewCount,
        RequiresAttentionCount = result.RequiresAttentionCount,
        ProtectedCount = result.ProtectedCount,
        CpuPercent = result.Scan.Metrics.CpuPercent,
        MemoryUsedBytes = result.Scan.Metrics.MemoryUsedBytes,
        MemoryTotalBytes = result.Scan.Metrics.MemoryTotalBytes,
        AiUsed = result.AiUsed,
        AiModelId = result.AiModelId,
        DurationSeconds = result.Duration.TotalSeconds,
    };
}
