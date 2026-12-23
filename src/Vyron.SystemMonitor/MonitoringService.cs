using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.SystemMonitor;

/// <summary>
/// Samples system metrics on a timer only while at least one subscriber (e.g. a visible dashboard) exists.
/// When nobody is watching, no polling happens at all.
/// </summary>
public sealed class MonitoringService : IMonitoringService, IDisposable
{
    private const int HistoryCapacity = 300;
    private static readonly TimeSpan SnapshotPersistInterval = TimeSpan.FromMinutes(1);

    private readonly ISystemMetricsProvider _metrics;
    private readonly ISettingsService _settings;
    private readonly IHistoryRepository _history;
    private readonly ILogger<MonitoringService> _logger;
    private readonly Lock _lock = new();
    private readonly Queue<SystemMetricsSample> _samples = new();
    private readonly HashSet<Subscription> _subscriptions = [];
    private CancellationTokenSource? _loopCts;
    private DateTimeOffset _lastPersisted = DateTimeOffset.MinValue;

    public MonitoringService(ISystemMetricsProvider metrics, ISettingsService settings, IHistoryRepository history, ILogger<MonitoringService> logger)
    {
        _metrics = metrics;
        _settings = settings;
        _history = history;
        _logger = logger;
    }

    public event EventHandler<SystemMetricsSample>? SampleCollected;

    public SystemMetricsSample? Latest { get; private set; }

    public IReadOnlyList<SystemMetricsSample> History
    {
        get
        {
            lock (_lock)
            {
                return _samples.ToArray();
            }
        }
    }

    public IDisposable Subscribe(string reason)
    {
        var subscription = new Subscription(this, reason);
        lock (_lock)
        {
            _subscriptions.Add(subscription);
            if (_loopCts is null)
            {
                _loopCts = new CancellationTokenSource();
                _ = RunAsync(_loopCts.Token);
                _logger.LogDebug("Live monitoring started ({Reason})", reason);
            }
        }
        return subscription;
    }

    private void Unsubscribe(Subscription subscription)
    {
        lock (_lock)
        {
            if (_subscriptions.Remove(subscription) && _subscriptions.Count == 0 && _loopCts is not null)
            {
                _loopCts.Cancel();
                _loopCts.Dispose();
                _loopCts = null;
                _logger.LogDebug("Live monitoring stopped");
            }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Yield();
            while (!cancellationToken.IsCancellationRequested)
            {
                var sample = await Task.Run(_metrics.Sample, cancellationToken).ConfigureAwait(false);
                lock (_lock)
                {
                    _samples.Enqueue(sample);
                    while (_samples.Count > HistoryCapacity)
                    {
                        _samples.Dequeue();
                    }
                    Latest = sample;
                }

                SampleCollected?.Invoke(this, sample);
                await PersistIfDueAsync(sample, cancellationToken).ConfigureAwait(false);

                var interval = TimeSpan.FromSeconds(Math.Clamp(_settings.Current.LiveMonitoringIntervalSeconds, 1, 60));
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Live monitoring loop failed");
        }
    }

    private async Task PersistIfDueAsync(SystemMetricsSample sample, CancellationToken cancellationToken)
    {
        if (!_settings.Current.Privacy.StorePerformanceSnapshots || sample.Timestamp - _lastPersisted < SnapshotPersistInterval)
        {
            return;
        }
        _lastPersisted = sample.Timestamp;
        try
        {
            await _history.SavePerformanceSnapshotAsync(sample, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to persist performance snapshot");
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _loopCts?.Cancel();
            _loopCts?.Dispose();
            _loopCts = null;
            _subscriptions.Clear();
        }
    }

    private sealed class Subscription(MonitoringService owner, string reason) : IDisposable
    {
        private int _disposed;

        public string Reason { get; } = reason;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Unsubscribe(this);
            }
        }
    }
}
