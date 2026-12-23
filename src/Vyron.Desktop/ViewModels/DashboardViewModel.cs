using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Services;
using Vyron.Core.Utilities;
using Vyron.Desktop.Helpers;
using Vyron.Desktop.Services;

namespace Vyron.Desktop.ViewModels;

public sealed partial class DashboardViewModel : PageViewModel
{
    private static readonly TimeSpan CountsInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SustainedLoadWindow = TimeSpan.FromMinutes(1);
    private const int ChartCapacity = 150;

    private readonly IMonitoringService _monitoring;
    private readonly IProcessScanner _scanner;
    private readonly ISystemStateStore _state;
    private readonly IModelManager _models;
    private readonly ILocalInferenceEngine _engine;
    private readonly ISettingsService _settings;
    private readonly NavigationService _navigation;
    private readonly OptimizationWorkflow _workflow;
    private readonly WindowService _window;
    private readonly UiDispatcher _dispatcher;
    private readonly ILogger<DashboardViewModel> _logger;
    private IDisposable? _subscription;
    private CancellationTokenSource? _countsCts;
    private bool _active;

    public DashboardViewModel(
        IMonitoringService monitoring,
        IProcessScanner scanner,
        ISystemStateStore state,
        IModelManager models,
        ILocalInferenceEngine engine,
        ISettingsService settings,
        NavigationService navigation,
        OptimizationWorkflow workflow,
        WindowService window,
        UiDispatcher dispatcher,
        ILogger<DashboardViewModel> logger)
    {
        _monitoring = monitoring;
        _scanner = scanner;
        _state = state;
        _models = models;
        _engine = engine;
        _settings = settings;
        _navigation = navigation;
        _workflow = workflow;
        _window = window;
        _dispatcher = dispatcher;
        _logger = logger;
        _state.AnalysisUpdated += (_, _) => _dispatcher.Post(UpdateAnalysis);
        _window.VisibilityChanged += (_, visible) => _dispatcher.Post(() => OnWindowVisibilityChanged(visible));
        _monitoring.SampleCollected += (_, sample) => _dispatcher.Post(() => Apply(sample));
        _models.ModelsChanged += (_, _) => _dispatcher.Post(() => _ = UpdateAiStatusAsync());
        _engine.StateChanged += (_, _) => _dispatcher.Post(() => _ = UpdateAiStatusAsync());
    }

    [ObservableProperty] public partial double CpuPercent { get; set; }
    [ObservableProperty] public partial string CpuText { get; set; } = "--";
    [ObservableProperty] public partial string CpuDetail { get; set; } = string.Empty;
    [ObservableProperty] public partial double MemoryPercent { get; set; }
    [ObservableProperty] public partial string MemoryText { get; set; } = "--";
    [ObservableProperty] public partial string MemoryDetail { get; set; } = string.Empty;
    [ObservableProperty] public partial double DiskPercent { get; set; }
    [ObservableProperty] public partial string DiskText { get; set; } = "--";
    [ObservableProperty] public partial string DiskDetail { get; set; } = string.Empty;
    [ObservableProperty] public partial string ProcessCountText { get; set; } = "--";
    [ObservableProperty] public partial string BackgroundCountText { get; set; } = string.Empty;
    [ObservableProperty] public partial string UptimeText { get; set; } = "--";
    [ObservableProperty] public partial IReadOnlyList<double>? CpuHistory { get; set; }
    [ObservableProperty] public partial IReadOnlyList<double>? MemoryHistory { get; set; }
    [ObservableProperty] public partial IReadOnlyList<double>? DiskHistory { get; set; }
    [ObservableProperty] public partial string CpuChartCaption { get; set; } = string.Empty;
    [ObservableProperty] public partial string MemoryChartCaption { get; set; } = string.Empty;
    [ObservableProperty] public partial string DiskChartCaption { get; set; } = string.Empty;
    [ObservableProperty] public partial string LoadAlertText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasLoadAlert { get; set; }

    [ObservableProperty] public partial string AssessmentTitle { get; set; } = Loc.Get("Dashboard_NoAnalysisTitle");
    [ObservableProperty] public partial string AssessmentDetail { get; set; } = Loc.Get("Dashboard_NoAnalysisDetail");
    [ObservableProperty] public partial int OpportunityCount { get; set; }
    [ObservableProperty] public partial string OpportunityText { get; set; } = "--";
    [ObservableProperty] public partial string HighResourceText { get; set; } = "--";
    [ObservableProperty] public partial string PotentialSavingsText { get; set; } = "--";
    [ObservableProperty] public partial string WarningText { get; set; } = "--";
    [ObservableProperty] public partial string LastAnalysisText { get; set; } = Loc.Get("Dashboard_LastAnalysisNever");
    [ObservableProperty] public partial string AiStatusText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsAiReady { get; set; }
    [ObservableProperty] public partial bool HasAnalysis { get; set; }

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        _active = true;
        StartLive();
        UpdateAnalysis();
        await UpdateAiStatusAsync();
    }

    public override void OnNavigatedFrom()
    {
        _active = false;
        StopLive();
    }

    private void OnWindowVisibilityChanged(bool visible)
    {
        if (!_active)
        {
            return;
        }
        if (visible)
        {
            StartLive();
        }
        else
        {
            StopLive();
        }
    }

    private void StartLive()
    {
        if (_subscription is not null || !_window.IsVisible)
        {
            return;
        }
        _subscription = _monitoring.Subscribe("dashboard");
        UpdateHistory();
        if (_monitoring.Latest is { } latest)
        {
            Apply(latest);
        }
        _countsCts = new CancellationTokenSource();
        _ = CountsLoopAsync(_countsCts.Token);
    }

    private void StopLive()
    {
        _subscription?.Dispose();
        _subscription = null;
        _countsCts?.Cancel();
        _countsCts?.Dispose();
        _countsCts = null;
    }

    private async Task CountsLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var scan = await _scanner.ScanAsync(ScanOptions.Quick with { IncludeFileMetadata = false }, cancellationToken);
                var background = scan.Processes.Count(p => p.IsBackground);
                _dispatcher.Post(() =>
                {
                    ProcessCountText = scan.Processes.Count.ToString("N0", CultureInfo.CurrentCulture);
                    BackgroundCountText = Loc.Format("Dashboard_BackgroundCount", background);
                });
                await Task.Delay(CountsInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Dashboard process count refresh failed");
        }
    }

    private void Apply(SystemMetricsSample sample)
    {
        if (_subscription is null)
        {
            return;
        }
        CpuPercent = sample.CpuPercent;
        CpuText = Format.Percent(sample.CpuPercent);
        CpuDetail = Loc.Format("Dashboard_CpuDetail", sample.LogicalProcessorCount, sample.ThreadCount);
        MemoryPercent = sample.MemoryUsedPercent;
        MemoryText = Loc.Format("Dashboard_MemoryValue", Format.Bytes(sample.MemoryUsedBytes), Format.Bytes(sample.MemoryTotalBytes));
        MemoryDetail = Loc.Format("Dashboard_MemoryDetail", Format.Bytes(sample.MemoryAvailableBytes), Format.Bytes(sample.SystemCacheBytes));
        if (sample.DiskActivePercent is { } disk)
        {
            DiskPercent = disk;
            DiskText = Format.Percent(disk);
            DiskDetail = Loc.Format("Dashboard_DiskDetail", Format.Rate(sample.DiskReadBytesPerSec ?? 0), Format.Rate(sample.DiskWriteBytesPerSec ?? 0));
        }
        else
        {
            DiskText = Loc.Get("Dashboard_DiskNotAvailable");
            DiskDetail = Loc.Get("Dashboard_DiskUnavailable");
        }
        UptimeText = UiFormat.Duration(sample.Uptime);
        UpdateHistory();
    }

    private void UpdateHistory()
    {
        var history = _monitoring.History;
        var recent = history.Skip(Math.Max(0, history.Count - ChartCapacity)).ToList();
        CpuHistory = recent.Select(s => s.CpuPercent).ToArray();
        MemoryHistory = recent.Select(s => s.MemoryUsedPercent).ToArray();
        DiskHistory = recent.Select(s => s.DiskActivePercent ?? 0).ToArray();

        var load = LoadAnalyzer.Summarize(recent, SustainedLoadWindow);
        if (recent.Count > 0)
        {
            CpuChartCaption = Loc.Format("Dashboard_CpuChartCaption", Format.Percent(load.PeakCpu), Format.Percent(load.AverageCpu));
            MemoryChartCaption = Loc.Format("Dashboard_PeakCaption", Format.Percent(load.PeakMemory));
            DiskChartCaption = load.PeakDisk is { } disk ? Loc.Format("Dashboard_PeakCaption", Format.Percent(disk)) : string.Empty;
        }
        LoadAlertText = string.Join(" ", load.Alerts);
        HasLoadAlert = load.Alerts.Count > 0;
    }

    private void UpdateAnalysis()
    {
        var analysis = _state.LatestAnalysis;
        HasAnalysis = analysis is not null;
        if (analysis is null)
        {
            return;
        }

        var settings = _settings.Current;
        var safe = analysis.Processes.Where(p => p.Recommendation.Classification == ProcessClassification.SafeToReview && !p.Recommendation.IsUserExcluded).ToList();
        var groups = safe.GroupBy(p => p.Process.Name, StringComparer.OrdinalIgnoreCase).ToList();
        OpportunityCount = groups.Count;
        OpportunityText = groups.Count == 0 ? Loc.Get("Dashboard_OpportunitiesNone") : Loc.Plural("Dashboard_OpportunityCount", groups.Count);
        var savings = safe.Sum(p => p.Process.WorkingSetBytes);
        PotentialSavingsText = savings > 0 ? Loc.Format("Dashboard_SavingsValue", Format.Bytes(savings)) : "--";

        var heavy = analysis.Processes
            .Where(p => p.Process.CpuPercent >= settings.HighCpuThresholdPercent || p.Process.WorkingSetMb >= settings.HighMemoryThresholdMb)
            .OrderByDescending(p => p.Process.WorkingSetBytes)
            .ToList();
        HighResourceText = heavy.Count == 0
            ? Loc.Get("Dashboard_HighResourceNone")
            : Loc.Format("Dashboard_HighResourceValue", heavy.Count, heavy[0].Process.Name, Format.Bytes(heavy[0].Process.WorkingSetBytes));

        var suspicious = analysis.Processes.Count(p => p.Safety.IsSuspicious);
        var restricted = analysis.Scan.AccessRestrictedCount;
        WarningText = suspicious > 0
            ? Loc.Plural("Dashboard_UnverifiedProcesses", suspicious)
            : restricted > 0 && !analysis.Scan.IsElevated
                ? Loc.Format("Dashboard_NoWarningsRestricted", restricted)
                : Loc.Get("Dashboard_NoWarnings");

        var m = analysis.Scan.Metrics;
        (AssessmentTitle, AssessmentDetail) = (m, suspicious, groups.Count) switch
        {
            _ when suspicious > 0 => (Loc.Get("Dashboard_AssessSecurityTitle"), Loc.Get("Dashboard_AssessSecurityDetail")),
            _ when m.MemoryUsedPercent >= 90 => (Loc.Get("Dashboard_AssessMemoryTitle"), Loc.Format("Dashboard_AssessMemoryDetail", Format.Percent(m.MemoryUsedPercent))),
            _ when m.CpuPercent >= 85 => (Loc.Get("Dashboard_AssessCpuTitle"), Loc.Format("Dashboard_AssessCpuDetail", Format.Percent(m.CpuPercent))),
            _ when groups.Count > 0 => (Loc.Get("Dashboard_AssessOpportunitiesTitle"), Loc.Plural("Dashboard_AssessOpportunitiesDetail", groups.Count)),
            _ => (Loc.Get("Dashboard_AssessHealthyTitle"), Loc.Get("Dashboard_AssessHealthyDetail")),
        };
        LastAnalysisText = Loc.Format(analysis.AiUsed ? "Dashboard_LastAnalysisWithAi" : "Dashboard_LastAnalysisRules", analysis.Timestamp.LocalDateTime);
    }

    private async Task UpdateAiStatusAsync()
    {
        try
        {
            var active = await _models.GetActiveModelAsync(CancellationToken.None);
            IsAiReady = active is not null;
            AiStatusText = active is null
                ? Loc.Get("Dashboard_AiNotInstalled")
                : Loc.Format(_engine.State == InferenceEngineState.Ready ? "Dashboard_AiReadyLoaded" : "Dashboard_AiReadyOnDemand", active.Id);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read AI status");
        }
    }

    [RelayCommand]
    private void ScanSystem() => _navigation.NavigateTo("scan", ScanRequest.Rules);

    [RelayCommand]
    private void AnalyzeWithAi() => _navigation.NavigateTo("scan", ScanRequest.WithAi);

    [RelayCommand]
    private void ViewProcesses() => _navigation.NavigateTo("processes");

    [RelayCommand]
    private async Task OptimizeSelectedAsync()
    {
        var analysis = _state.LatestAnalysis;
        if (analysis is null)
        {
            _navigation.NavigateTo("scan", ScanRequest.Rules);
            return;
        }
        var candidates = analysis.Processes
            .Where(p => p.Recommendation.Classification == ProcessClassification.SafeToReview && !p.Recommendation.IsUserExcluded && p.Recommendation.IsTerminationEligible)
            .ToList();
        if (candidates.Count == 0)
        {
            _navigation.NavigateTo("processes");
            return;
        }
        await _workflow.ConfirmAndExecuteAsync(candidates, ActionOrigin.Assisted);
    }
}

public enum ScanRequest
{
    Rules,
    WithAi,
}
