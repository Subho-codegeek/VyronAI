using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;
using Vyron.Desktop.Helpers;
using Vyron.Desktop.Services;

namespace Vyron.Desktop.ViewModels;

public sealed class ActionRowViewModel(ActionRecord action)
{
    public string Title => action.ProcessId is { } pid ? Loc.Format("History_Action_TitleWithPid", action.TargetName, pid) : action.TargetName;
    public string Outcome => UiFormat.OutcomeText(action.Outcome);
    public bool Succeeded => action.Outcome == ActionOutcome.Succeeded;
    public string Message => action.Message;
    public string Type => action.Type switch
    {
        OptimizationActionType.TerminateProcess => Loc.Get("History_ActionType_ClosedProcess"),
        OptimizationActionType.DisableStartupEntry => Loc.Get("History_ActionType_DisabledStartup"),
        OptimizationActionType.EnableStartupEntry => Loc.Get("History_ActionType_EnabledStartup"),
        _ => Loc.Get("History_ActionType_RestoredStartup"),
    };
    public string Reversibility => action.ReversalNote ?? (action.IsReversible ? Loc.Get("History_Reversible") : Loc.Get("History_NotReversible"));
}

public sealed class ReportRowViewModel(OptimizationReport report)
{
    public OptimizationReport Report { get; } = report;
    public string Title
    {
        get
        {
            var first = Report.Actions.FirstOrDefault();
            if (Report.Actions.Count == 1 && first is not null && first.Type != OptimizationActionType.TerminateProcess)
            {
                return Loc.Format("History_Report_SingleActionTitle", new ActionRowViewModel(first).Type, first.TargetName);
            }
            return Loc.Plural("History_Report_ProcessesClosed", Report.Actions.Count, Report.ProcessesTerminated);
        }
    }
    public string Subtitle => $"{Report.StartedAt.LocalDateTime:g} · {OriginText}{(Report.FailedCount > 0 ? " · " + Loc.Format("History_Report_Failed", Report.FailedCount) : string.Empty)}{(Report.RejectedCount > 0 ? " · " + Loc.Format("History_Report_Blocked", Report.RejectedCount) : string.Empty)}";
    public string OriginText => Report.Origin switch
    {
        ActionOrigin.Automatic => Loc.Get("History_Origin_Automatic"),
        ActionOrigin.Assisted => Loc.Get("History_Origin_Assisted"),
        _ => Loc.Get("History_Origin_Manual"),
    };
    public bool HasMeasurements => Report.Before is not null && Report.After is not null;
    public string MemoryText => Report.Before is { } b && Report.After is { } a
        ? Loc.Format("History_Report_Memory", Format.Bytes(b.MemoryUsedBytes), Format.Bytes(a.MemoryUsedBytes), Format.SignedBytes(a.MemoryUsedBytes - b.MemoryUsedBytes))
        : string.Empty;
    public string CpuText => Report.Before is { } b && Report.After is { } a
        ? Loc.Format("History_Report_Cpu", Format.Percent(b.CpuPercent), Format.Percent(a.CpuPercent))
        : string.Empty;
    public string DiskText => Report.Before?.DiskActivePercent is { } b && Report.After?.DiskActivePercent is { } a
        ? Loc.Format("History_Report_Disk", Format.Percent(b), Format.Percent(a))
        : string.Empty;
    public string HeldText => Report.MemoryHeldByTerminatedProcessesBytes > 0
        ? Loc.Format("History_Report_Held", Format.Bytes(Report.MemoryHeldByTerminatedProcessesBytes))
        : string.Empty;
    public string WarningsText => UiFormat.Join(Report.Warnings);
    public IReadOnlyList<ActionRowViewModel> Actions { get; } = report.Actions.Select(a => new ActionRowViewModel(a)).ToList();
}

public sealed class ScanRowViewModel(ScanRecord scan)
{
    public string Title => Loc.Format("History_Scan_Title", scan.Timestamp.LocalDateTime, scan.ProcessCount);
    public string Detail => Loc.Format(scan.AiUsed ? "History_Scan_DetailWithAi" : "History_Scan_Detail",
        scan.SafeToReviewCount, scan.RequiresAttentionCount, scan.ProtectedCount,
        Format.Percent(scan.CpuPercent), Format.Bytes(scan.MemoryUsedBytes), Format.Bytes(scan.MemoryTotalBytes));
}

public sealed partial class HistoryViewModel(
    IHistoryRepository history,
    IStartupManager startup,
    DialogService dialogs,
    NotificationService notifications,
    ILogger<HistoryViewModel> logger) : PageViewModel
{
    public ObservableCollection<ReportRowViewModel> Reports { get; } = [];
    public ObservableCollection<StartupChangeViewModel> StartupChanges { get; } = [];
    public ObservableCollection<ScanRowViewModel> Scans { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasNoReports { get; set; }
    [ObservableProperty] public partial bool HasNoStartupChanges { get; set; }

    public override Task OnNavigatedToAsync(object? parameter) => RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var reports = await history.GetReportsAsync(100, CancellationToken.None);
            var changes = await history.GetStartupChangesAsync(50, CancellationToken.None);
            var scans = await history.GetScansAsync(30, CancellationToken.None);
            Reports.Clear();
            foreach (var report in reports)
            {
                Reports.Add(new ReportRowViewModel(report));
            }
            StartupChanges.Clear();
            foreach (var change in changes)
            {
                StartupChanges.Add(new StartupChangeViewModel(change, RestoreAsync));
            }
            Scans.Clear();
            foreach (var scan in scans)
            {
                Scans.Add(new ScanRowViewModel(scan));
            }
            IsEmpty = Reports.Count == 0 && StartupChanges.Count == 0 && Scans.Count == 0;
            HasNoReports = Reports.Count == 0;
            HasNoStartupChanges = StartupChanges.Count == 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Loading history failed");
            ErrorMessage = Loc.Format("History_LoadFailed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!await dialogs.ConfirmAsync(Loc.Get("History_ClearConfirm_Title"),
                Loc.Get("History_ClearConfirm_Message"),
                Loc.Get("History_ClearConfirm_Button"), destructive: true))
        {
            return;
        }
        await history.ClearAllAsync(CancellationToken.None);
        notifications.ShowSuccess(Loc.Get("History_Cleared_Title"), Loc.Get("History_Cleared_Message"));
        await RefreshAsync();
    }

    private async Task RestoreAsync(StartupChangeViewModel change)
    {
        var result = await startup.RestoreAsync(change.Change.Id, CancellationToken.None);
        if (result.Succeeded)
        {
            notifications.ShowSuccess(Loc.Get("Startup_Restored_Title"), $"{change.Change.EntryName}: {result.Message}");
        }
        else
        {
            notifications.ShowWarning(Loc.Get("Startup_RestoreFailed_Title"), result.Message);
        }
        await RefreshAsync();
    }
}
