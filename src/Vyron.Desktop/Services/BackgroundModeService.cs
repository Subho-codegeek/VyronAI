using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Desktop.Services;

/// <summary>
/// Keeps Vyron running in the notification area when the user closes the window (if enabled), so automatic
/// optimization continues. Exiting from the tray menu, or closing with the setting off, shuts the app down.
/// </summary>
public sealed class BackgroundModeService(
    WindowService window,
    TrayIconService tray,
    ISettingsService settings,
    IAutomationService automation,
    UiDispatcher dispatcher,
    ILogger<BackgroundModeService> logger)
{
    private bool _exitRequested;
    private bool _hiddenHintShown;

    public void Initialize(bool startHidden)
    {
        tray.MenuProvider = BuildMenu;
        tray.CommandInvoked += (_, command) => OnCommand(command);
        settings.SettingsChanged += (_, s) => dispatcher.Post(() => Apply(s));
        automation.RunCompleted += (_, result) => dispatcher.Post(() => OnAutomationRun(result));
        if (window.AppWindow is { } appWindow)
        {
            appWindow.Closing += OnClosing;
        }
        Apply(settings.Current);
        if (startHidden && settings.Current.KeepRunningInTray)
        {
            _hiddenHintShown = true;
            window.HideToTray();
        }
    }

    public void Exit()
    {
        _exitRequested = true;
        tray.Hide();
        window.Close();
    }

    private void Apply(AppSettings current)
    {
        if (current.KeepRunningInTray)
        {
            tray.Show(Loc.Get("Tray_Tooltip"));
        }
        else
        {
            tray.Hide();
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitRequested || !settings.Current.KeepRunningInTray || !tray.IsVisible)
        {
            return;
        }
        args.Cancel = true;
        window.HideToTray();
        logger.LogInformation("Window closed; Vyron keeps running in the notification area");
        if (!_hiddenHintShown)
        {
            _hiddenHintShown = true;
            tray.ShowBalloon(Loc.Get("Tray_StillRunningTitle"), Loc.Get("Tray_StillRunningMessage"));
        }
    }

    private IReadOnlyList<TrayMenuItem> BuildMenu()
    {
        var items = new List<TrayMenuItem> { new(TrayCommand.Open, Loc.Get("Tray_Open")) };
        if (IsAutomationActive(settings.Current))
        {
            items.Add(new(TrayCommand.StopAutomation, Loc.Get("Tray_StopAutomation")));
        }
        items.Add(new(TrayCommand.Exit, Loc.Get("Tray_Exit")));
        return items;
    }

    private void OnCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.Open:
                window.BringToFront();
                break;
            case TrayCommand.StopAutomation:
                _ = StopAutomationAsync();
                break;
            case TrayCommand.Exit:
                Exit();
                break;
        }
    }

    private async Task StopAutomationAsync()
    {
        try
        {
            await automation.EmergencyStopAsync();
            tray.ShowBalloon(Loc.Get("Tray_AutomationStoppedTitle"), Loc.Get("Tray_AutomationStoppedMessage"));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Emergency stop from the notification area failed");
        }
    }

    private void OnAutomationRun(AutomationRunResult result)
    {
        if (window.IsVisible || result.Report is not { ProcessesTerminated: > 0 } report)
        {
            return;
        }
        tray.ShowBalloon(Loc.Get("Tray_AutomationRanTitle"), Loc.Format("Tray_AutomationRanMessage", report.ProcessesTerminated));
    }

    private static bool IsAutomationActive(AppSettings s) =>
        s.OptimizationMode == OptimizationMode.Automatic && s.Automation.Enabled && !s.Automation.EmergencyStop;
}
