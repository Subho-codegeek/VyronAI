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

public sealed partial class StartupRowViewModel : ObservableObject
{
    private readonly Func<StartupRowViewModel, bool, Task<bool>> _toggle;
    private bool _suppress;

    public StartupRowViewModel(StartupEntry entry, Func<StartupRowViewModel, bool, Task<bool>> toggle)
    {
        Entry = entry;
        _toggle = toggle;
        _suppress = true;
        IsEnabled = entry.IsEnabled;
        _suppress = false;
    }

    public StartupEntry Entry { get; private set; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsUpdating { get; set; }

    public string Name => Entry.Name;
    public string Publisher => Entry.Publisher ?? Loc.Get("Startup_UnknownPublisher");
    public string Command => Entry.Command;
    public string PathText => Entry.ExecutablePath is null ? Loc.Get("Startup_ExecutableNotFound") : Entry.ExecutableExists ? Entry.ExecutablePath : Loc.Format("Startup_ExecutableMissing", Entry.ExecutablePath);
    public string Location => Entry.LocationDisplay;
    public string Description => Entry.Description ?? string.Empty;
    public string KindText => Entry.Kind switch
    {
        StartupLocationKind.RegistryRun => Entry.Scope == StartupScope.CurrentUser ? Loc.Get("Startup_Kind_RegistryUser") : Loc.Get("Startup_Kind_RegistryAllUsers"),
        StartupLocationKind.RegistryRunOnce => Loc.Get("Startup_Kind_RunOnce"),
        StartupLocationKind.StartupFolder => Entry.Scope == StartupScope.CurrentUser ? Loc.Get("Startup_Kind_StartupFolderUser") : Loc.Get("Startup_Kind_StartupFolderAllUsers"),
        _ => Loc.Get("Startup_Kind_ScheduledTask"),
    };
    public string StatusText => Entry.Kind == StartupLocationKind.ScheduledTask
        ? (Entry.IsEnabled ? Loc.Get("Startup_Status_Enabled") : Loc.Get("Startup_Status_Disabled")) + (Entry.TaskTriggerDescription is { } t ? " · " + t : string.Empty)
        : IsEnabled ? Loc.Get("Startup_Status_Enabled") : Entry.DisabledAt is { } d ? Loc.Format("Startup_Status_DisabledSince", d.LocalDateTime) : Loc.Get("Startup_Status_Disabled");
    public string ImpactText => Entry.IsRunning ? Loc.Format("Startup_Impact_Running", Format.Bytes(Entry.RunningWorkingSetBytes)) : Loc.Get("Startup_Impact_NotRunning");
    public string SignatureText => UiFormat.SignatureText(Entry.Signature);
    public bool CanModify => Entry.CanModify;
    public string ModifyHint => Entry.CannotModifyReason ?? Loc.Get("Startup_ModifyHint");
    public bool IsWindows => Entry.IsWindowsComponent;

    partial void OnIsEnabledChanged(bool value)
    {
        if (_suppress)
        {
            return;
        }
        _ = ApplyAsync(value);
    }

    private async Task ApplyAsync(bool value)
    {
        IsUpdating = true;
        var ok = await _toggle(this, value);
        IsUpdating = false;
        if (!ok)
        {
            SetEnabledSilently(!value);
        }
        OnPropertyChanged(nameof(StatusText));
    }

    public void SetEnabledSilently(bool value)
    {
        _suppress = true;
        IsEnabled = value;
        _suppress = false;
    }

    public void Update(StartupEntry entry)
    {
        Entry = entry;
        SetEnabledSilently(entry.IsEnabled);
        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class StartupChangeViewModel(StartupChange change, Func<StartupChangeViewModel, Task> restore) : ObservableObject
{
    public StartupChange Change { get; } = change;
    public string Title => Change.Disabled ? Loc.Format("Startup_Change_Disabled", Change.EntryName) : Loc.Format("Startup_Change_Enabled", Change.EntryName);
    public string Detail => $"{Change.Timestamp.LocalDateTime:g} · {Change.LocationDisplay}";
    public bool CanRestore => !Change.Restored;
    public string RestoredText => Change.Restored ? Loc.Format("Startup_Change_Restored", Change.RestoredAt?.LocalDateTime) : string.Empty;

    [RelayCommand]
    private Task RestoreAsync() => restore(this);
}

public sealed partial class StartupViewModel : PageViewModel
{
    private readonly IStartupScanner _scanner;
    private readonly IStartupManager _manager;
    private readonly IHistoryRepository _history;
    private readonly ISystemStateStore _state;
    private readonly ElevationService _elevation;
    private readonly NotificationService _notifications;
    private readonly ILogger<StartupViewModel> _logger;
    private List<StartupRowViewModel> _all = [];

    public StartupViewModel(
        IStartupScanner scanner,
        IStartupManager manager,
        IHistoryRepository history,
        ISystemStateStore state,
        ElevationService elevation,
        NotificationService notifications,
        ILogger<StartupViewModel> logger)
    {
        _scanner = scanner;
        _manager = manager;
        _history = history;
        _state = state;
        _elevation = elevation;
        _notifications = notifications;
        _logger = logger;
    }

    public ObservableCollection<StartupRowViewModel> Entries { get; } = [];
    public ObservableCollection<StartupRowViewModel> Tasks { get; } = [];
    public ObservableCollection<StartupChangeViewModel> Changes { get; } = [];

    [ObservableProperty] public partial bool HideWindowsEntries { get; set; } = true;
    [ObservableProperty] public partial string SummaryText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsElevated { get; set; }

    partial void OnHideWindowsEntriesChanged(bool value) => ApplyView();

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        IsElevated = _elevation.IsElevated;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var entries = await _scanner.ScanAsync(CancellationToken.None);
            _state.SetStartupEntries(entries);
            var byId = _all.ToDictionary(r => r.Entry.Id);
            _all = entries.Select(e =>
            {
                if (byId.TryGetValue(e.Id, out var existing))
                {
                    existing.Update(e);
                    return existing;
                }
                return new StartupRowViewModel(e, ToggleAsync);
            }).ToList();
            ApplyView();
            await LoadChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Startup scan failed");
            ErrorMessage = Loc.Format("Startup_ScanFailed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RestartAsAdministrator()
    {
        if (!_elevation.TryRestartElevated())
        {
            _notifications.ShowInfo(Loc.Get("Startup_NotRestarted_Title"), Loc.Get("Startup_NotRestarted_Message"));
        }
    }

    [RelayCommand]
    private void OpenTaskScheduler() => ElevationService.OpenTaskScheduler();

    private async Task<bool> ToggleAsync(StartupRowViewModel row, bool enabled)
    {
        var result = await _manager.SetEnabledAsync(row.Entry, enabled, CancellationToken.None);
        if (result.Succeeded)
        {
            _notifications.ShowSuccess(row.Name, result.Message);
            await LoadChangesAsync();
        }
        else
        {
            _notifications.ShowWarning(row.Name, result.Message);
        }
        return result.Succeeded;
    }

    private async Task RestoreAsync(StartupChangeViewModel change)
    {
        var result = await _manager.RestoreAsync(change.Change.Id, CancellationToken.None);
        if (result.Succeeded)
        {
            _notifications.ShowSuccess(Loc.Get("Startup_Restored_Title"), $"{change.Change.EntryName}: {result.Message}");
            await RefreshAsync();
        }
        else
        {
            _notifications.ShowWarning(Loc.Get("Startup_RestoreFailed_Title"), result.Message);
        }
    }

    private async Task LoadChangesAsync()
    {
        var changes = await _history.GetStartupChangesAsync(20, CancellationToken.None);
        Changes.Clear();
        foreach (var change in changes)
        {
            Changes.Add(new StartupChangeViewModel(change, RestoreAsync));
        }
    }

    private void ApplyView()
    {
        var apps = _all.Where(r => r.Entry.Kind != StartupLocationKind.ScheduledTask && (!HideWindowsEntries || !r.IsWindows))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var tasks = _all.Where(r => r.Entry.Kind == StartupLocationKind.ScheduledTask && (!HideWindowsEntries || !r.IsWindows))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Entries.Clear();
        foreach (var row in apps)
        {
            Entries.Add(row);
        }
        Tasks.Clear();
        foreach (var row in tasks)
        {
            Tasks.Add(row);
        }
        var startupApps = _all.Where(r => r.Entry.Kind is StartupLocationKind.RegistryRun or StartupLocationKind.StartupFolder).ToList();
        SummaryText = Loc.Format("Startup_Summary", startupApps.Count(r => r.IsEnabled), startupApps.Count(r => !r.IsEnabled), _all.Count(r => r.Entry.Kind == StartupLocationKind.ScheduledTask));
    }
}
