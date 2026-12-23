using Microsoft.Extensions.Logging;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;
using Vyron.Desktop.Helpers;

namespace Vyron.Desktop.Services;

/// <summary>
/// Shared confirm → execute → report flow. Every process termination requested from the UI goes
/// through an explicit confirmation dialog listing exactly what will be closed.
/// </summary>
public sealed class OptimizationWorkflow(
    IOptimizationService optimizer,
    DialogService dialogs,
    NotificationService notifications,
    ILogger<OptimizationWorkflow> logger)
{
    public bool IsRunning { get; private set; }

    public event EventHandler<OptimizationReport>? Completed;

    public async Task<OptimizationReport?> ConfirmAndExecuteAsync(IReadOnlyList<ClassifiedProcess> selection, ActionOrigin origin)
    {
        var eligible = selection
            .Where(c => c.Recommendation.IsTerminationEligible && c.Recommendation.Classification != ProcessClassification.Protected)
            .DistinctBy(c => c.Process.Identity)
            .ToList();
        var blocked = selection.Count - eligible.Count;

        if (eligible.Count == 0)
        {
            await dialogs.ShowMessageAsync(Loc.Get("Optimize_NothingTitle"), Loc.Get("Optimize_NothingMessage"));
            return null;
        }

        if (!await dialogs.ConfirmAsync(
                Loc.Plural("Optimize_ConfirmTitle", eligible.Count),
                BuildConfirmation(eligible, blocked),
                Loc.Format("Optimize_ConfirmButton", eligible.Count),
                destructive: true))
        {
            return null;
        }

        IsRunning = true;
        try
        {
            notifications.ShowInfo(Loc.Get("Optimize_RunningTitle"), Loc.Get("Optimize_RunningMessage"));
            var plan = new OptimizationPlan
            {
                Origin = origin,
                UserConfirmed = true,
                Targets = eligible.Select(c => new TerminationTarget(c.Process.Identity, c.Process.Name, c.Recommendation.Classification, c.Recommendation.Risk)).ToList(),
            };
            var report = await optimizer.ExecuteAsync(plan, null, CancellationToken.None);
            notifications.ShowSuccess(Loc.Get("Optimize_CompleteTitle"), Loc.Format("Optimize_CompleteMessage", report.SucceededCount, report.FailedCount, report.RejectedCount));
            await dialogs.ShowMessageAsync(Loc.Get("Optimize_ReportTitle"), BuildReport(report));
            Completed?.Invoke(this, report);
            return report;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Optimization failed");
            notifications.ShowError(Loc.Get("Optimize_FailedTitle"), ex.Message);
            return null;
        }
        finally
        {
            IsRunning = false;
        }
    }

    private static UIElement BuildConfirmation(IReadOnlyList<ClassifiedProcess> items, int blocked)
    {
        var panel = new StackPanel { Spacing = 8, MaxWidth = 520 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Get("Optimize_ConfirmIntro"),
            TextWrapping = TextWrapping.Wrap,
        });

        var list = new StackPanel { Spacing = 6 };
        foreach (var item in items.Take(25))
        {
            var row = new StackPanel { Spacing = 0 };
            row.Children.Add(new TextBlock
            {
                Text = Loc.Format("Optimize_ConfirmItem", item.Process.Name, item.Process.ProcessId, Format.Bytes(item.Process.WorkingSetBytes), UiFormat.ClassificationText(item.Recommendation.Classification), UiFormat.RiskText(item.Recommendation.Risk).ToLowerInvariant()),
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            var notes = item.Recommendation.Warnings.Concat(item.Safety.ActiveWorkSignals.Select(s => Loc.Format("Optimize_ActiveWorkSignal", s))).ToList();
            if (!item.Process.Signature.IsValid)
            {
                notes.Add(Loc.Get("Optimize_NotSigned"));
            }
            if (notes.Count > 0)
            {
                row.Children.Add(new TextBlock
                {
                    Text = string.Join(" ", notes),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = UiFormat.Resource("SystemFillColorCautionBrush"),
                    FontSize = 12,
                });
            }
            list.Children.Add(row);
        }
        if (items.Count > 25)
        {
            list.Children.Add(new TextBlock { Text = Loc.Format("Optimize_ConfirmMore", items.Count - 25) });
        }
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 300 });

        if (blocked > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Loc.Plural("Optimize_ConfirmBlocked", blocked),
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiFormat.Resource("TextFillColorSecondaryBrush"),
            });
        }
        return panel;
    }

    public static UIElement BuildReport(OptimizationReport report)
    {
        var panel = new StackPanel { Spacing = 10, MaxWidth = 560 };
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var row = 0;
        void AddRow(string label, string before, string after, bool header = false)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var weight = header ? FontWeights.SemiBold : FontWeights.Normal;
            var cells = new[] { label, before, after };
            for (var c = 0; c < 3; c++)
            {
                var text = new TextBlock { Text = cells[c], FontWeight = weight };
                Grid.SetRow(text, row);
                Grid.SetColumn(text, c);
                grid.Children.Add(text);
            }
            row++;
        }

        AddRow(Loc.Get("Optimize_ReportMeasured"), Loc.Get("Optimize_ReportBefore"), Loc.Get("Optimize_ReportAfter"), header: true);
        if (report.Before is { } b && report.After is { } a)
        {
            var notAvailable = Loc.Get("Optimize_NotAvailable");
            AddRow(Loc.Get("Optimize_ReportMemory"), Format.Bytes(b.MemoryUsedBytes), Format.Bytes(a.MemoryUsedBytes));
            AddRow(Loc.Get("Optimize_ReportCpu"), Format.Percent(b.CpuPercent), Format.Percent(a.CpuPercent));
            AddRow(Loc.Get("Optimize_ReportDisk"), b.DiskActivePercent is { } bd ? Format.Percent(bd) : notAvailable, a.DiskActivePercent is { } ad ? Format.Percent(ad) : notAvailable);
        }
        panel.Children.Add(grid);

        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = Loc.Format("Optimize_ReportSummary", report.Actions.Count, report.ProcessesTerminated, report.FailedCount, report.RejectedCount) + " "
                + (report.MemoryHeldByTerminatedProcessesBytes > 0
                    ? Loc.Format("Optimize_ReportMemoryHeld", Format.Bytes(report.MemoryHeldByTerminatedProcessesBytes)) + " "
                    : string.Empty)
                + Loc.Get("Optimize_ReportDisclaimer"),
            Foreground = UiFormat.Resource("TextFillColorSecondaryBrush"),
        });

        var list = new StackPanel { Spacing = 4 };
        foreach (var action in report.Actions)
        {
            list.Children.Add(new TextBlock
            {
                Text = Loc.Format("Optimize_ReportAction", action.TargetName, UiFormat.OutcomeText(action.Outcome), action.Message),
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiFormat.OutcomeForeground(action.Outcome),
            });
        }
        foreach (var warning in report.Warnings)
        {
            list.Children.Add(new TextBlock { Text = "⚠ " + warning, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        }
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 260 });
        return panel;
    }
}
