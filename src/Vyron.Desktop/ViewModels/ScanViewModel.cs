using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;
using Vyron.Desktop.Services;

namespace Vyron.Desktop.ViewModels;

public sealed record ScanFinding(string Title, string Detail, string Glyph);

public sealed record ResourceItem(string Name, string Value);

public sealed partial class ScanViewModel : PageViewModel
{
    private readonly IAnalysisService _analysis;
    private readonly IStartupScanner _startup;
    private readonly IServiceScanner _services;
    private readonly ISystemStateStore _state;
    private readonly ISettingsService _settings;
    private readonly IHistoryRepository _history;
    private readonly IAiProcessAnalyzer _ai;
    private readonly NavigationService _navigation;
    private readonly NotificationService _notifications;
    private readonly ILogger<ScanViewModel> _logger;
    private CancellationTokenSource? _cts;

    public ScanViewModel(
        IAnalysisService analysis,
        IStartupScanner startup,
        IServiceScanner services,
        ISystemStateStore state,
        ISettingsService settings,
        IHistoryRepository history,
        IAiProcessAnalyzer ai,
        NavigationService navigation,
        NotificationService notifications,
        ILogger<ScanViewModel> logger)
    {
        _analysis = analysis;
        _startup = startup;
        _services = services;
        _state = state;
        _settings = settings;
        _history = history;
        _ai = ai;
        _navigation = navigation;
        _notifications = notifications;
        _logger = logger;
    }

    public ObservableCollection<ScanFinding> Findings { get; } = [];
    public ObservableCollection<ResourceItem> TopMemory { get; } = [];
    public ObservableCollection<ResourceItem> TopCpu { get; } = [];

    [ObservableProperty] public partial bool IsScanning { get; set; }
    [ObservableProperty] public partial bool HasResult { get; set; }
    [ObservableProperty] public partial string StageText { get; set; } = Loc.Get("Scan_StageReady");
    [ObservableProperty] public partial double ProgressValue { get; set; }
    [ObservableProperty] public partial bool UseAi { get; set; }
    [ObservableProperty] public partial bool IsAiAvailable { get; set; }
    [ObservableProperty] public partial string AiAvailabilityText { get; set; } = string.Empty;
    [ObservableProperty] public partial string ProcessSummary { get; set; } = string.Empty;
    [ObservableProperty] public partial int SafeCount { get; set; }
    [ObservableProperty] public partial int AttentionCount { get; set; }
    [ObservableProperty] public partial int ProtectedCount { get; set; }
    [ObservableProperty] public partial string StartupSummary { get; set; } = string.Empty;
    [ObservableProperty] public partial string ServiceSummary { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultMeta { get; set; } = string.Empty;
    [ObservableProperty] public partial string? AiStatusMessage { get; set; }

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        IsAiAvailable = await _ai.IsAvailableAsync(CancellationToken.None);
        AiAvailabilityText = IsAiAvailable
            ? Loc.Get("Scan_AiAvailable")
            : Loc.Get("Scan_AiUnavailable");
        if (!IsScanning)
        {
            UseAi = IsAiAvailable && (parameter is ScanRequest.WithAi || (_settings.Current.UseAiForAnalysis && parameter is not ScanRequest.Rules));
        }
        if (parameter is ScanRequest && !IsScanning)
        {
            await StartScanAsync();
        }
    }

    [RelayCommand]
    private async Task StartScanAsync()
    {
        if (IsScanning)
        {
            return;
        }
        IsScanning = true;
        ErrorMessage = null;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            var progress = new Progress<AnalysisProgress>(p =>
            {
                StageText = p.Message;
                ProgressValue = p.Fraction * 85;
            });
            var settings = _settings.Current;
            var result = await _analysis.AnalyzeAsync(new AnalysisOptions { UseAi = UseAi, MaxAiProcesses = settings.AiMaxProcessesPerScan }, progress, token);

            StageText = Loc.Get("Scan_StageStartup");
            ProgressValue = 90;
            IReadOnlyList<StartupEntry> startup = [];
            try
            {
                startup = await _startup.ScanAsync(token);
                _state.SetStartupEntries(startup);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Startup scan failed during system scan");
            }

            StageText = Loc.Get("Scan_StageServices");
            ProgressValue = 95;
            IReadOnlyList<ServiceInfo> services = [];
            try
            {
                services = await _services.ScanAsync(token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Service scan failed during system scan");
            }

            ShowResult(result, startup, services);
            if (settings.Privacy.StoreScanHistory)
            {
                await _history.SaveScanAsync(ScanRecordFactory.From(result), CancellationToken.None);
            }
            StageText = Loc.Get("Scan_StageComplete");
            ProgressValue = 100;
        }
        catch (OperationCanceledException)
        {
            StageText = Loc.Get("Scan_StageCancelled");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "System scan failed");
            ErrorMessage = Loc.Format("Scan_ErrorMessage", ex.Message);
            StageText = Loc.Get("Scan_StageFailed");
        }
        finally
        {
            IsScanning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void ViewProcesses() => _navigation.NavigateTo("processes");

    [RelayCommand]
    private void ViewStartup() => _navigation.NavigateTo("startup");

    private void ShowResult(AnalysisResult result, IReadOnlyList<StartupEntry> startup, IReadOnlyList<ServiceInfo> services)
    {
        HasResult = true;
        var processes = result.Scan.Processes;
        ProcessSummary = Loc.Format("Scan_ProcessSummary", processes.Count, processes.Count(p => p.IsBackground));
        SafeCount = result.SafeToReviewCount;
        AttentionCount = result.RequiresAttentionCount;
        ProtectedCount = result.ProtectedCount;
        AiStatusMessage = result.AiStatusMessage;
        ResultMeta = !result.AiUsed
            ? Loc.Format("Scan_ResultMetaRules", result.Timestamp.LocalDateTime, result.Duration.TotalSeconds)
            : result.AiRejectedCount > 0
                ? Loc.Format("Scan_ResultMetaAiRejected", result.Timestamp.LocalDateTime, result.Duration.TotalSeconds, result.AiAssessedCount, result.AiRejectedCount)
                : Loc.Format("Scan_ResultMetaAi", result.Timestamp.LocalDateTime, result.Duration.TotalSeconds, result.AiAssessedCount);

        var startupItems = startup.Where(s => s.Kind is StartupLocationKind.RegistryRun or StartupLocationKind.StartupFolder).ToList();
        var tasks = startup.Count(s => s.Kind == StartupLocationKind.ScheduledTask && !s.IsWindowsComponent);
        StartupSummary = startup.Count == 0
            ? Loc.Get("Scan_StartupUnreadable")
            : Loc.Format("Scan_StartupSummary", startupItems.Count(s => s.IsEnabled), startupItems.Count(s => !s.IsEnabled), tasks);
        var running = services.Count(s => s.State == ServiceRunState.Running);
        var thirdPartyAuto = services.Count(s => s.Category == ServiceCategory.ThirdParty && s.State == ServiceRunState.Running && s.StartMode is ServiceStartMode.Automatic or ServiceStartMode.AutomaticDelayed);
        ServiceSummary = services.Count == 0 ? Loc.Get("Scan_ServicesUnreadable") : Loc.Format("Scan_ServiceSummary", running, thirdPartyAuto);

        Findings.Clear();
        foreach (var group in result.Processes
                     .Where(p => p.Recommendation.Classification == ProcessClassification.SafeToReview && !p.Recommendation.IsUserExcluded)
                     .GroupBy(p => p.Process.Name, StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(g => g.Sum(p => p.Process.WorkingSetBytes))
                     .Take(6))
        {
            var first = group.First().Recommendation;
            Findings.Add(new ScanFinding(Loc.Format("Scan_FindingSafeTitle", group.Key, Format.Bytes(group.Sum(p => p.Process.WorkingSetBytes))), $"{first.Purpose}. {first.Reason}", "\uE73E"));
        }
        foreach (var suspicious in result.Processes.Where(p => p.Safety.IsSuspicious).Take(5))
        {
            Findings.Add(new ScanFinding(Loc.Format("Scan_FindingUnverifiedTitle", suspicious.Process.Name), string.Join(" ", suspicious.Safety.Warnings), "\uE7BA"));
        }
        var settings = _settings.Current;
        foreach (var heavy in result.Processes
                     .Where(p => p.Process.WorkingSetMb >= settings.HighMemoryThresholdMb || p.Process.CpuPercent >= settings.HighCpuThresholdPercent)
                     .OrderByDescending(p => p.Process.WorkingSetBytes)
                     .Take(4))
        {
            Findings.Add(new ScanFinding(Loc.Format("Scan_FindingHeavyTitle", heavy.Process.Name, Format.Bytes(heavy.Process.WorkingSetBytes), Format.Percent(heavy.Process.CpuPercent)),
                $"{Helpers.UiFormat.ClassificationText(heavy.Recommendation.Classification)}: {heavy.Recommendation.Reason}", "\uE9D9"));
        }
        if (!result.Scan.IsElevated && result.Scan.AccessRestrictedCount > 0)
        {
            Findings.Add(new ScanFinding(Loc.Get("Scan_FindingLimitedTitle"),
                Loc.Format("Scan_FindingLimitedDetail", result.Scan.AccessRestrictedCount), "\uE946"));
        }
        if (Findings.Count == 0)
        {
            Findings.Add(new ScanFinding(Loc.Get("Scan_FindingNoneTitle"), Loc.Get("Scan_FindingNoneDetail"), "\uE930"));
        }

        TopMemory.Clear();
        foreach (var g in processes.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(p => p.WorkingSetBytes)).Take(5))
        {
            TopMemory.Add(new ResourceItem(g.Count() > 1 ? $"{g.Key} ({g.Count()})" : g.Key, Format.Bytes(g.Sum(p => p.WorkingSetBytes))));
        }
        TopCpu.Clear();
        foreach (var g in processes.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(p => p.CpuPercent)).Take(5))
        {
            TopCpu.Add(new ResourceItem(g.Count() > 1 ? $"{g.Key} ({g.Count()})" : g.Key, Format.Percent(g.Sum(p => p.CpuPercent))));
        }
    }
}
