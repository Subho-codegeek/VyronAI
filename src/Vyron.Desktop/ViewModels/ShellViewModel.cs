using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Desktop.Services;

namespace Vyron.Desktop.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly IDatabaseInitializer _database;
    private readonly ISettingsService _settings;
    private readonly IApplicationRuleRepository _rules;
    private readonly IHistoryRepository _history;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IAutomationService _automation;
    private readonly NavigationService _navigation;
    private readonly ThemeService _theme;
    private readonly NotificationService _notifications;
    private readonly PeriodicScanService _periodicScan;
    private readonly UiDispatcher _dispatcher;
    private readonly ILogger<ShellViewModel> _logger;

    public ShellViewModel(
        IDatabaseInitializer database,
        ISettingsService settings,
        IApplicationRuleRepository rules,
        IHistoryRepository history,
        ISystemInfoProvider systemInfo,
        IAutomationService automation,
        NavigationService navigation,
        ThemeService theme,
        NotificationService notifications,
        PeriodicScanService periodicScan,
        UiDispatcher dispatcher,
        ILogger<ShellViewModel> logger)
    {
        _database = database;
        _settings = settings;
        _rules = rules;
        _history = history;
        _systemInfo = systemInfo;
        _automation = automation;
        _navigation = navigation;
        _theme = theme;
        _notifications = notifications;
        _periodicScan = periodicScan;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    [ObservableProperty]
    public partial bool IsInitializing { get; set; } = true;

    [ObservableProperty]
    public partial string InitializationStatus { get; set; } = Loc.Get("Shell_StatusStarting");

    [ObservableProperty]
    public partial bool IsOnboardingVisible { get; set; }

    [ObservableProperty]
    public partial bool IsElevated { get; set; }

    [ObservableProperty]
    public partial bool IsAutomationActive { get; set; }

    public async Task InitializeAsync()
    {
        try
        {
            InitializationStatus = Loc.Get("Shell_StatusOpeningDatabase");
            var db = await _database.InitializeAsync(CancellationToken.None);
            if (!db.Succeeded)
            {
                _notifications.ShowError(Loc.Get("Shell_DatabaseUnavailableTitle"), Loc.Format("Shell_DatabaseUnavailableMessage", db.Error));
            }
            else if (db.RecoveredFromCorruption)
            {
                _notifications.ShowWarning(Loc.Get("Shell_DatabaseRepairedTitle"), Loc.Format("Shell_DatabaseRepairedMessage", Path.GetFileName(db.BackupPath)));
            }

            InitializationStatus = Loc.Get("Shell_StatusLoadingSettings");
            if (db.Succeeded)
            {
                await _settings.LoadAsync(CancellationToken.None);
                await _rules.GetAllAsync(CancellationToken.None);
            }

            var settings = _settings.Current;
            App.ApplyLogLevel(settings);
            _theme.Apply(settings.Theme);
            IsElevated = _systemInfo.IsElevated;
            _settings.SettingsChanged += (_, s) => _dispatcher.Post(() => OnSettingsChanged(s));

            if (db.Succeeded)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _history.ApplyRetentionAsync(settings.Privacy.HistoryRetentionDays, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "History retention cleanup failed");
                    }
                });
            }

            _periodicScan.Configure(settings);
            _automation.Start();
            UpdateAutomationState(settings);

            _navigation.NavigateTo("dashboard");
            if (!settings.OnboardingCompleted)
            {
                IsOnboardingVisible = true;
                _navigation.ShowOnboarding();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialization failed");
            _notifications.ShowError(Loc.Get("Shell_StartupProblemTitle"), ex.Message);
            _navigation.NavigateTo("dashboard");
        }
        finally
        {
            IsInitializing = false;
        }
    }

    public void CompleteOnboarding()
    {
        IsOnboardingVisible = false;
        _navigation.NavigateTo("dashboard");
    }

    [RelayCommand]
    private async Task EmergencyStopAsync()
    {
        await _automation.EmergencyStopAsync();
        _notifications.ShowWarning(Loc.Get("Shell_AutomationStoppedTitle"), Loc.Get("Shell_AutomationStoppedMessage"));
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        App.ApplyLogLevel(settings);
        _theme.Apply(settings.Theme);
        UpdateAutomationState(settings);
    }

    private void UpdateAutomationState(AppSettings settings) =>
        IsAutomationActive = settings.OptimizationMode == OptimizationMode.Automatic && settings.Automation.Enabled && !settings.Automation.EmergencyStop;
}
