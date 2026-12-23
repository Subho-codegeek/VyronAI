using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Desktop.Services;

namespace Vyron.Desktop.ViewModels;

public sealed class ServiceRowViewModel(ServiceInfo service)
{
    public ServiceInfo Service { get; } = service;
    public string DisplayName => Service.DisplayName;
    public string Name => Service.Name;
    public string StateText => Service.State switch
    {
        ServiceRunState.Running => Loc.Get("Services_State_Running"),
        ServiceRunState.Stopped => Loc.Get("Services_State_Stopped"),
        ServiceRunState.Paused => Loc.Get("Services_State_Paused"),
        ServiceRunState.StartPending => Loc.Get("Services_State_Starting"),
        ServiceRunState.StopPending => Loc.Get("Services_State_Stopping"),
        _ => Service.State.ToString(),
    };
    public string StartModeText => Service.StartMode switch
    {
        ServiceStartMode.AutomaticDelayed => Loc.Get("Services_StartMode_AutomaticDelayed"),
        ServiceStartMode.Automatic => Loc.Get("Services_StartMode_Automatic"),
        ServiceStartMode.Manual => Loc.Get("Services_StartMode_Manual"),
        ServiceStartMode.Disabled => Loc.Get("Services_StartMode_Disabled"),
        ServiceStartMode.Boot => Loc.Get("Services_StartMode_Boot"),
        ServiceStartMode.System => Loc.Get("Services_StartMode_System"),
        _ => Loc.Get("Services_StartMode_Unknown"),
    };
    public string CategoryText => Service.Category switch
    {
        ServiceCategory.Critical => Loc.Get("Services_Category_Critical"),
        ServiceCategory.Security => Loc.Get("Services_Category_Security"),
        ServiceCategory.WindowsComponent => Loc.Get("Services_Category_Windows"),
        ServiceCategory.ThirdParty => Loc.Get("Services_Category_ThirdParty"),
        _ => Loc.Get("Services_Category_Unknown"),
    };
    public bool IsCritical => Service.Category is ServiceCategory.Critical or ServiceCategory.Security;
    public bool IsThirdParty => Service.Category == ServiceCategory.ThirdParty;
    public bool IsOther => !IsCritical && !IsThirdParty;
    public string Company => Service.CompanyName ?? Loc.Get("Services_Company_Unknown");
    public string Description => Service.Description ?? Loc.Get("Services_NoDescription");
    public string BinaryPath => Service.BinaryPath ?? Loc.Get("Services_BinaryNotAccessible");
    public string Account => Service.Account ?? Loc.Get("Services_Account_Unknown");
    public string ProcessText => Service.ProcessId > 0
        ? Service.IsSharedProcess ? Loc.Format("Services_Process_PidShared", Service.ProcessId) : Loc.Format("Services_Process_Pid", Service.ProcessId)
        : Loc.Get("Services_Process_NotRunning");
    public string Advice => Service.Advice;

    public bool Matches(string search) =>
        DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Company.Contains(search, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Loc.Format("Services_Row_AutomationName", DisplayName, StateText, CategoryText);
}

public sealed partial class ServicesViewModel(IServiceScanner scanner, ILogger<ServicesViewModel> logger) : PageViewModel
{
    private List<ServiceRowViewModel> _all = [];

    public ObservableCollection<ServiceRowViewModel> Rows { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    [ObservableProperty] public partial int FilterIndex { get; set; } = 1;
    [ObservableProperty] public partial ServiceRowViewModel? SelectedRow { get; set; }
    [ObservableProperty] public partial string SummaryText { get; set; } = string.Empty;

    public bool HasSelection => SelectedRow is not null;

    partial void OnSearchTextChanged(string value) => ApplyView();
    partial void OnFilterIndexChanged(int value) => ApplyView();
    partial void OnSelectedRowChanged(ServiceRowViewModel? value) => OnPropertyChanged(nameof(HasSelection));

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        if (_all.Count == 0)
        {
            await RefreshAsync();
        }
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
            var services = await scanner.ScanAsync(CancellationToken.None);
            _all = services.Select(s => new ServiceRowViewModel(s)).ToList();
            var running = services.Count(s => s.State == ServiceRunState.Running);
            var thirdParty = services.Count(s => s.Category == ServiceCategory.ThirdParty && s.State == ServiceRunState.Running);
            SummaryText = Loc.Format("Services_Summary", services.Count, running, thirdParty);
            ApplyView();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Service scan failed");
            ErrorMessage = Loc.Format("Services_ScanFailed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenServicesConsole() => ElevationService.OpenServicesConsole();

    private void ApplyView()
    {
        IEnumerable<ServiceRowViewModel> query = _all;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            query = query.Where(r => r.Matches(SearchText.Trim()));
        }
        query = FilterIndex switch
        {
            1 => query.Where(r => r.Service.State == ServiceRunState.Running),
            2 => query.Where(r => r.IsThirdParty),
            3 => query.Where(r => r.IsThirdParty && r.Service.State == ServiceRunState.Running && r.Service.StartMode is ServiceStartMode.Automatic or ServiceStartMode.AutomaticDelayed),
            4 => query.Where(r => r.IsCritical),
            _ => query,
        };
        Rows.Clear();
        foreach (var row in query)
        {
            Rows.Add(row);
        }
        if (SelectedRow is not null && !Rows.Contains(SelectedRow))
        {
            SelectedRow = null;
        }
    }
}
