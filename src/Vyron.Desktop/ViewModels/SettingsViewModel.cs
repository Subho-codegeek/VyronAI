using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Desktop.Services;
using Vyron.Security;

namespace Vyron.Desktop.ViewModels;

public sealed partial class RuleViewModel(ApplicationRule rule, Func<RuleViewModel, Task> remove) : ObservableObject
{
    public ApplicationRule Rule { get; } = rule;
    public string Pattern => Rule.Pattern;
    public string Detail => Rule.IsPathPattern ? Loc.Get("Rules_DetailPath") : Loc.Get("Rules_DetailFileName");

    [RelayCommand]
    private Task RemoveAsync() => remove(this);
}

public sealed record ModelChoice(string Id, string Name);

public sealed partial class SettingsViewModel : PageViewModel
{
    private static readonly int[] PeriodicOptions = [0, 15, 30, 60, 240];
    private readonly ISettingsService _settings;
    private readonly IApplicationRuleRepository _rules;
    private readonly IModelManager _models;
    private readonly IHistoryRepository _history;
    private readonly IPathValidator _paths;
    private readonly IAppPaths _appPaths;
    private readonly SignInLaunchService _signIn;
    private readonly ElevationService _elevation;
    private readonly DialogService _dialogs;
    private readonly NotificationService _notifications;
    private readonly NavigationService _navigation;
    private readonly ShellViewModel _shell;
    private readonly LanguageService _language;
    private readonly Vyron.Infrastructure.Updates.UpdateChecker _updates;
    private readonly ILogger<SettingsViewModel> _logger;
    private bool _loading;
    private CancellationTokenSource? _saveDebounce;

    public SettingsViewModel(
        ISettingsService settings,
        IApplicationRuleRepository rules,
        IModelManager models,
        IHistoryRepository history,
        IPathValidator paths,
        IAppPaths appPaths,
        SignInLaunchService signIn,
        ElevationService elevation,
        DialogService dialogs,
        NotificationService notifications,
        NavigationService navigation,
        ShellViewModel shell,
        LanguageService language,
        Vyron.Infrastructure.Updates.UpdateChecker updates,
        ILogger<SettingsViewModel> logger)
    {
        _settings = settings;
        _rules = rules;
        _models = models;
        _history = history;
        _paths = paths;
        _appPaths = appPaths;
        _signIn = signIn;
        _elevation = elevation;
        _dialogs = dialogs;
        _notifications = notifications;
        _navigation = navigation;
        _shell = shell;
        _language = language;
        _updates = updates;
        _logger = logger;
        PropertyChanged += OnAnyPropertyChanged;
    }

    public ObservableCollection<ModelChoice> ModelChoices { get; } = [];
    public ObservableCollection<RuleViewModel> ProtectedRules { get; } = [];
    public ObservableCollection<RuleViewModel> ExcludedRules { get; } = [];

    [ObservableProperty] public partial int ThemeIndex { get; set; }
    [ObservableProperty] public partial ModelChoice? SelectedModel { get; set; }
    [ObservableProperty] public partial double UnloadTimeoutMinutes { get; set; }
    [ObservableProperty] public partial int InferenceDeviceIndex { get; set; }
    [ObservableProperty] public partial double GpuLayerCount { get; set; }
    [ObservableProperty] public partial double InferenceThreads { get; set; }
    [ObservableProperty] public partial bool UseAiForAnalysis { get; set; }
    [ObservableProperty] public partial double AiMaxProcesses { get; set; }
    [ObservableProperty] public partial double LiveIntervalSeconds { get; set; }
    [ObservableProperty] public partial int PeriodicScanIndex { get; set; }
    [ObservableProperty] public partial int OptimizationModeIndex { get; set; }
    [ObservableProperty] public partial bool AutomationEnabled { get; set; }
    [ObservableProperty] public partial bool EmergencyStopActive { get; set; }
    [ObservableProperty] public partial double AutomationIntervalMinutes { get; set; }
    [ObservableProperty] public partial double AutomationIdleMinutes { get; set; }
    [ObservableProperty] public partial double AutomationMaxActions { get; set; }
    [ObservableProperty] public partial bool AutomationRequireSigned { get; set; }
    [ObservableProperty] public partial bool AllowGameLaunchers { get; set; }
    [ObservableProperty] public partial bool AllowUpdaters { get; set; }
    [ObservableProperty] public partial bool AllowBackgroundApps { get; set; }
    [ObservableProperty] public partial bool LaunchAtSignIn { get; set; }
    [ObservableProperty] public partial bool StartMinimized { get; set; }
    [ObservableProperty] public partial bool KeepRunningInTray { get; set; }
    [ObservableProperty] public partial LanguageOption? SelectedLanguage { get; set; }
    [ObservableProperty] public partial bool LanguageRestartPending { get; set; }
    [ObservableProperty] public partial double HighCpuThreshold { get; set; }
    [ObservableProperty] public partial double HighMemoryThresholdMb { get; set; }
    [ObservableProperty] public partial bool StoreScanHistory { get; set; }
    [ObservableProperty] public partial bool StorePerformanceSnapshots { get; set; }
    [ObservableProperty] public partial double RetentionDays { get; set; }
    [ObservableProperty] public partial int LogLevelIndex { get; set; }
    [ObservableProperty] public partial double LogRetentionDays { get; set; }
    [ObservableProperty] public partial string NewProtectedPattern { get; set; } = string.Empty;
    [ObservableProperty] public partial string NewExcludedPattern { get; set; } = string.Empty;

    public bool IsAutomaticMode => OptimizationModeIndex == 2;
    public IReadOnlyList<LanguageOption> Languages => _language.Options;
    public bool IsElevated => _elevation.IsElevated;
    public string VersionText => Loc.Format("Settings_Version", typeof(App).Assembly.GetName().Version?.ToString(3), Environment.Version, System.Runtime.InteropServices.RuntimeInformation.OSArchitecture);
    public string DataDirectory => _appPaths.DataDirectory;
    public string LogsDirectory => _appPaths.LogsDirectory;

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        _loading = true;
        try
        {
            var s = _settings.Current;
            ThemeIndex = (int)s.Theme;
            UnloadTimeoutMinutes = s.ModelUnloadTimeoutMinutes;
            InferenceDeviceIndex = (int)s.InferenceDevice;
            GpuLayerCount = s.GpuLayerCount;
            InferenceThreads = s.InferenceThreads;
            UseAiForAnalysis = s.UseAiForAnalysis;
            AiMaxProcesses = s.AiMaxProcessesPerScan;
            LiveIntervalSeconds = s.LiveMonitoringIntervalSeconds;
            PeriodicScanIndex = Math.Max(0, Array.IndexOf(PeriodicOptions, s.PeriodicScanIntervalMinutes));
            OptimizationModeIndex = (int)s.OptimizationMode;
            AutomationEnabled = s.Automation.Enabled;
            EmergencyStopActive = s.Automation.EmergencyStop;
            AutomationIntervalMinutes = s.Automation.IntervalMinutes;
            AutomationIdleMinutes = s.Automation.MinimumIdleMinutes;
            AutomationMaxActions = s.Automation.MaxActionsPerRun;
            AutomationRequireSigned = s.Automation.RequireSignedExecutables;
            AllowGameLaunchers = s.Automation.AllowedKinds.Contains(ApplicationKind.GameLauncher);
            AllowUpdaters = s.Automation.AllowedKinds.Contains(ApplicationKind.Updater);
            AllowBackgroundApps = s.Automation.AllowedKinds.Contains(ApplicationKind.BackgroundApplication);
            LaunchAtSignIn = s.LaunchAtSignIn;
            StartMinimized = s.StartMinimized;
            KeepRunningInTray = s.KeepRunningInTray;
            SelectedLanguage ??= Languages.FirstOrDefault(l => l.Tag == _language.Current) ?? Languages[0];
            HighCpuThreshold = s.HighCpuThresholdPercent;
            HighMemoryThresholdMb = s.HighMemoryThresholdMb;
            StoreScanHistory = s.Privacy.StoreScanHistory;
            StorePerformanceSnapshots = s.Privacy.StorePerformanceSnapshots;
            RetentionDays = s.Privacy.HistoryRetentionDays;
            LogLevelIndex = (int)s.Logging.MinimumLevel;
            LogRetentionDays = s.Logging.RetentionDays;

            ModelChoices.Clear();
            foreach (var status in await _models.GetModelStatusesAsync(CancellationToken.None))
            {
                if (status.Installed?.State == ModelInstallState.Ready)
                {
                    ModelChoices.Add(new ModelChoice(status.Descriptor.Id, status.Descriptor.DisplayName));
                }
            }
            SelectedModel = ModelChoices.FirstOrDefault(m => m.Id == s.ActiveModelId);
            await LoadRulesAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnOptimizationModeIndexChanged(int value) => OnPropertyChanged(nameof(IsAutomaticMode));

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (_loading || value is null)
        {
            return;
        }
        _language.Save(value.Tag);
        LanguageRestartPending = value.Tag != _language.Current;
    }

    [RelayCommand]
    private void RestartApp() => App.Restart();

    partial void OnAutomationEnabledChanged(bool value)
    {
        if (_loading || !value)
        {
            return;
        }
        _ = ConfirmAutomationAsync();
    }

    private async Task ConfirmAutomationAsync()
    {
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.Get("Settings_AutomationConfirmTitle"),
            Loc.Get("Settings_AutomationConfirmMessage"),
            Loc.Get("Settings_AutomationConfirmButton"));
        if (!confirmed)
        {
            _loading = true;
            AutomationEnabled = false;
            _loading = false;
        }
        else
        {
            // Automation only runs while Vyron is running, so closing the window must not exit.
            KeepRunningInTray = true;
            ScheduleSave();
        }
    }

    [RelayCommand]
    private async Task ClearEmergencyStopAsync()
    {
        await _settings.UpdateAsync(s => s with { Automation = s.Automation with { EmergencyStop = false } }, CancellationToken.None);
        _loading = true;
        EmergencyStopActive = false;
        _loading = false;
        _notifications.ShowInfo(Loc.Get("Settings_EmergencyStopClearedTitle"), Loc.Get("Settings_EmergencyStopClearedMessage"));
    }

    [RelayCommand]
    private async Task AddProtectedAsync() => await AddRuleAsync(ApplicationRuleKind.Protected, NewProtectedPattern, () => NewProtectedPattern = string.Empty);

    [RelayCommand]
    private async Task AddExcludedAsync() => await AddRuleAsync(ApplicationRuleKind.Excluded, NewExcludedPattern, () => NewExcludedPattern = string.Empty);

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (await _dialogs.ConfirmAsync(Loc.Get("Settings_ClearHistoryConfirmTitle"), Loc.Get("Settings_ClearHistoryConfirmMessage"), Loc.Get("Settings_ClearHistoryConfirmButton"), destructive: true))
        {
            await _history.ClearAllAsync(CancellationToken.None);
            _notifications.ShowSuccess(Loc.Get("Settings_HistoryClearedTitle"), Loc.Get("Settings_HistoryClearedMessage"));
        }
    }

    [RelayCommand]
    private void OpenLogsFolder() => ElevationService.OpenFolder(LogsDirectory);

    [RelayCommand]
    private void OpenDataFolder() => ElevationService.OpenFolder(DataDirectory);

    [ObservableProperty] public partial bool IsCheckingForUpdates { get; set; }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        IsCheckingForUpdates = true;
        try
        {
            var current = typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);
            var update = await _updates.CheckAsync(current, CancellationToken.None);
            if (!update.IsNewer)
            {
                _notifications.ShowSuccess(Loc.Get("Settings_UpToDateTitle"), Loc.Format("Settings_UpToDateMessage", current.ToString(3)));
            }
            else if (await _dialogs.ConfirmAsync(
                Loc.Get("Settings_UpdateAvailableTitle"),
                Loc.Format("Settings_UpdateAvailableMessage", update.LatestVersion.ToString(3), current.ToString(3)),
                Loc.Get("Settings_UpdateOpenReleaseButton")))
            {
                ElevationService.OpenUrl(update.ReleasePageUrl);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Update check failed");
            _notifications.ShowWarning(Loc.Get("Settings_UpdateCheckFailedTitle"), Loc.Get("Settings_UpdateCheckFailedMessage"));
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand]
    private void RestartAsAdministrator()
    {
        if (!_elevation.TryRestartElevated())
        {
            _notifications.ShowInfo(Loc.Get("Settings_NotRestartedTitle"), Loc.Get("Settings_NotRestartedMessage"));
        }
    }

    [RelayCommand]
    private void ShowWelcome()
    {
        _shell.IsOnboardingVisible = true;
        _navigation.ShowOnboarding();
    }

    [RelayCommand]
    private async Task RestoreDefaultsAsync()
    {
        if (!await _dialogs.ConfirmAsync(
                Loc.Get("Settings_RestoreDefaultsConfirmTitle"),
                Loc.Get("Settings_RestoreDefaultsConfirmMessage"),
                Loc.Get("Settings_RestoreDefaultsConfirmButton")))
        {
            return;
        }
        _saveDebounce?.Cancel();
        var previous = _settings.Current;
        var defaults = new AppSettings { OnboardingCompleted = previous.OnboardingCompleted, ActiveModelId = previous.ActiveModelId };
        await _settings.SaveAsync(defaults, CancellationToken.None);
        _signIn.Apply(defaults.LaunchAtSignIn, defaults.StartMinimized);
        await OnNavigatedToAsync(null);
        _notifications.ShowSuccess(Loc.Get("Settings_DefaultsRestoredTitle"), defaults.InferenceDevice != previous.InferenceDevice
            ? Loc.Get("Settings_DefaultsRestoredRestartMessage")
            : Loc.Get("Settings_DefaultsRestoredMessage"));
    }

    private async Task AddRuleAsync(ApplicationRuleKind kind, string pattern, Action reset)
    {
        if (!ApplicationRuleValidator.TryCreate(kind, pattern, _paths, out var rule, out var error) || rule is null)
        {
            _notifications.ShowWarning(Loc.Get("Rules_InvalidEntryTitle"), error ?? Loc.Get("Rules_InvalidEntryMessage"));
            return;
        }
        await _rules.AddAsync(rule, CancellationToken.None);
        reset();
        await LoadRulesAsync();
    }

    private async Task RemoveRuleAsync(RuleViewModel rule)
    {
        await _rules.RemoveAsync(rule.Rule.Id, CancellationToken.None);
        await LoadRulesAsync();
    }

    private async Task LoadRulesAsync()
    {
        var rules = await _rules.GetAllAsync(CancellationToken.None);
        ProtectedRules.Clear();
        ExcludedRules.Clear();
        foreach (var rule in rules)
        {
            (rule.Kind == ApplicationRuleKind.Protected ? ProtectedRules : ExcludedRules).Add(new RuleViewModel(rule, RemoveRuleAsync));
        }
    }

    private void OnAnyPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName is nameof(NewProtectedPattern) or nameof(NewExcludedPattern) or nameof(IsBusy)
            or nameof(ErrorMessage) or nameof(IsAutomaticMode) or nameof(AutomationEnabled) or nameof(EmergencyStopActive)
            or nameof(SelectedLanguage) or nameof(LanguageRestartPending) or nameof(IsCheckingForUpdates))
        {
            return;
        }
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _saveDebounce?.Cancel();
        _saveDebounce = new CancellationTokenSource();
        _ = SaveAfterDelayAsync(_saveDebounce.Token);
    }

    private async Task SaveAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(400, cancellationToken);
            var previous = _settings.Current;
            var kinds = new List<ApplicationKind>();
            if (AllowGameLaunchers)
            {
                kinds.Add(ApplicationKind.GameLauncher);
            }
            if (AllowUpdaters)
            {
                kinds.Add(ApplicationKind.Updater);
            }
            if (AllowBackgroundApps)
            {
                kinds.Add(ApplicationKind.BackgroundApplication);
            }

            var updated = previous with
            {
                Theme = (ThemePreference)Math.Clamp(ThemeIndex, 0, 2),
                ActiveModelId = SelectedModel?.Id ?? previous.ActiveModelId,
                ModelUnloadTimeoutMinutes = ToInt(UnloadTimeoutMinutes, previous.ModelUnloadTimeoutMinutes),
                InferenceDevice = (InferenceDevice)Math.Clamp(InferenceDeviceIndex, 0, 1),
                GpuLayerCount = ToInt(GpuLayerCount, previous.GpuLayerCount),
                InferenceThreads = ToInt(InferenceThreads, previous.InferenceThreads),
                UseAiForAnalysis = UseAiForAnalysis,
                AiMaxProcessesPerScan = ToInt(AiMaxProcesses, previous.AiMaxProcessesPerScan),
                LiveMonitoringIntervalSeconds = ToInt(LiveIntervalSeconds, previous.LiveMonitoringIntervalSeconds),
                PeriodicScanIntervalMinutes = PeriodicOptions[Math.Clamp(PeriodicScanIndex, 0, PeriodicOptions.Length - 1)],
                OptimizationMode = (OptimizationMode)Math.Clamp(OptimizationModeIndex, 0, 2),
                Automation = previous.Automation with
                {
                    Enabled = AutomationEnabled,
                    IntervalMinutes = ToInt(AutomationIntervalMinutes, previous.Automation.IntervalMinutes),
                    MinimumIdleMinutes = ToInt(AutomationIdleMinutes, previous.Automation.MinimumIdleMinutes),
                    MaxActionsPerRun = ToInt(AutomationMaxActions, previous.Automation.MaxActionsPerRun),
                    RequireSignedExecutables = AutomationRequireSigned,
                    AllowedKinds = kinds,
                },
                LaunchAtSignIn = LaunchAtSignIn,
                StartMinimized = StartMinimized,
                KeepRunningInTray = KeepRunningInTray,
                HighCpuThresholdPercent = double.IsNaN(HighCpuThreshold) ? previous.HighCpuThresholdPercent : HighCpuThreshold,
                HighMemoryThresholdMb = double.IsNaN(HighMemoryThresholdMb) ? previous.HighMemoryThresholdMb : HighMemoryThresholdMb,
                Privacy = previous.Privacy with
                {
                    StoreScanHistory = StoreScanHistory,
                    StorePerformanceSnapshots = StorePerformanceSnapshots,
                    HistoryRetentionDays = ToInt(RetentionDays, previous.Privacy.HistoryRetentionDays),
                },
                Logging = previous.Logging with
                {
                    MinimumLevel = (LogLevelSetting)Math.Clamp(LogLevelIndex, 0, 3),
                    RetentionDays = ToInt(LogRetentionDays, previous.Logging.RetentionDays),
                },
            };

            if (updated.ActiveModelId != previous.ActiveModelId && updated.ActiveModelId is { } modelId)
            {
                await _models.SetActiveModelAsync(modelId, CancellationToken.None);
                updated = updated with { ActiveModelId = modelId };
            }
            await _settings.SaveAsync(updated, CancellationToken.None);

            if (updated.LaunchAtSignIn != previous.LaunchAtSignIn || updated.StartMinimized != previous.StartMinimized)
            {
                _signIn.Apply(updated.LaunchAtSignIn, updated.StartMinimized);
            }
            if (updated.InferenceDevice != previous.InferenceDevice)
            {
                _notifications.ShowInfo(Loc.Get("Settings_RestartRequiredTitle"), Loc.Get("Settings_RestartRequiredMessage"));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Saving settings failed");
            _notifications.ShowError(Loc.Get("Settings_SaveFailedTitle"), ex.Message);
        }
    }

    private static int ToInt(double value, int fallback) => double.IsNaN(value) || double.IsInfinity(value) ? fallback : (int)Math.Round(value);
}
