using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;
using Vyron.Desktop.Services;
using Vyron.Infrastructure.Feedback;
using Vyron.Security;

namespace Vyron.Desktop.ViewModels;

public sealed partial class ProcessesViewModel : PageViewModel
{
    private readonly IAnalysisService _analysis;
    private readonly ISystemStateStore _state;
    private readonly IAiProcessAnalyzer _ai;
    private readonly IRecommendationValidator _validator;
    private readonly IApplicationRuleRepository _rules;
    private readonly IPathValidator _paths;
    private readonly ISettingsService _settings;
    private readonly OptimizationWorkflow _workflow;
    private readonly NotificationService _notifications;
    private readonly UiDispatcher _dispatcher;
    private readonly ILogger<ProcessesViewModel> _logger;
    private readonly Dictionary<ProcessIdentity, ProcessRowViewModel> _all = [];
    private CancellationTokenSource? _aiCts;

    public ProcessesViewModel(
        IAnalysisService analysis,
        ISystemStateStore state,
        IAiProcessAnalyzer ai,
        IRecommendationValidator validator,
        IApplicationRuleRepository rules,
        IPathValidator paths,
        ISettingsService settings,
        OptimizationWorkflow workflow,
        NotificationService notifications,
        UiDispatcher dispatcher,
        ILogger<ProcessesViewModel> logger)
    {
        _analysis = analysis;
        _state = state;
        _ai = ai;
        _validator = validator;
        _rules = rules;
        _paths = paths;
        _settings = settings;
        _workflow = workflow;
        _notifications = notifications;
        _dispatcher = dispatcher;
        _logger = logger;
        _state.AnalysisUpdated += (_, _) => _dispatcher.Post(LoadLatest);
    }

    public ObservableCollection<ProcessRowViewModel> Rows { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    [ObservableProperty] public partial int FilterIndex { get; set; }
    [ObservableProperty] public partial bool BackgroundOnly { get; set; }
    [ObservableProperty] public partial string SortColumn { get; set; } = "Memory";
    [ObservableProperty] public partial bool SortDescending { get; set; } = true;
    [ObservableProperty] public partial ProcessRowViewModel? SelectedRow { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OptimizeSelectedText))] public partial int CheckedCount { get; set; }
    [ObservableProperty] public partial string SummaryText { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsExplaining { get; set; }
    [ObservableProperty] public partial bool IsAssistedMode { get; set; }

    public bool HasSelection => SelectedRow is not null;

    public string OptimizeSelectedText => Loc.Format("Processes_OptimizeSelectedCount", CheckedCount);

    partial void OnSearchTextChanged(string value) => ApplyView();
    partial void OnFilterIndexChanged(int value) => ApplyView();
    partial void OnBackgroundOnlyChanged(bool value) => ApplyView();
    partial void OnSelectedRowChanged(ProcessRowViewModel? value) => OnPropertyChanged(nameof(HasSelection));

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        IsAssistedMode = _settings.Current.OptimizationMode == OptimizationMode.Assisted;
        if (_state.LatestAnalysis is null)
        {
            await RefreshAsync();
        }
        else
        {
            LoadLatest();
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
        StatusText = Loc.Get("Processes_StatusScanning");
        try
        {
            await _analysis.AnalyzeAsync(new AnalysisOptions { UseAi = false }, null, CancellationToken.None);
            StatusText = string.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Process refresh failed");
            StatusText = Loc.Format("Processes_StatusRefreshFailed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Sort(string column)
    {
        if (SortColumn == column)
        {
            SortDescending = !SortDescending;
        }
        else
        {
            SortColumn = column;
            SortDescending = column is "Cpu" or "Memory" or "Risk" or "Classification";
        }
        ApplyView();
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        foreach (var row in _all.Values)
        {
            row.IsChecked = row.IsEligible && row.IsSafe && !row.Recommendation.IsUserExcluded
                && (!IsAssistedMode || row.Recommendation.Risk == RiskLevel.Low);
        }
        UpdateChecked();
    }

    [RelayCommand]
    private void ClearChecked()
    {
        foreach (var row in _all.Values)
        {
            row.IsChecked = false;
        }
        UpdateChecked();
    }

    [RelayCommand]
    private async Task OptimizeSelectedAsync()
    {
        var selected = _all.Values.Where(r => r.IsChecked).Select(r => r.Source).ToList();
        if (selected.Count == 0)
        {
            _notifications.ShowInfo(Loc.Get("Processes_NothingSelectedTitle"), Loc.Get("Processes_NothingSelectedMessage"));
            return;
        }
        var origin = IsAssistedMode ? ActionOrigin.Assisted : ActionOrigin.User;
        if (await _workflow.ConfirmAndExecuteAsync(selected, origin) is not null)
        {
            ClearChecked();
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private async Task EndSelectedProcessAsync()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }
        if (await _workflow.ConfirmAndExecuteAsync([row.Source], ActionOrigin.User) is not null)
        {
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private async Task ExplainWithAiAsync()
    {
        if (SelectedRow is not { } row || IsExplaining)
        {
            return;
        }
        IsExplaining = true;
        _aiCts = new CancellationTokenSource();
        try
        {
            if (!await _ai.IsAvailableAsync(_aiCts.Token))
            {
                _notifications.ShowInfo(Loc.Get("Processes_AiNotInstalledTitle"), Loc.Get("Processes_AiNotInstalledMessage"));
                return;
            }
            var result = await _ai.AnalyzeAsync([row.Source], null, _aiCts.Token);
            if (result.Assessments.FirstOrDefault() is { } assessment)
            {
                var merged = _validator.Merge(row.Source.Recommendation, assessment, row.Process, row.Source.Safety);
                row.Update(row.Source with { Recommendation = merged });
            }
            else
            {
                _notifications.ShowWarning(Loc.Get("Processes_NoAiExplanationTitle"), result.Errors.FirstOrDefault() ?? Loc.Get("Processes_NoAiExplanationMessage"));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI explanation failed");
            _notifications.ShowError(Loc.Get("Processes_AiFailedTitle"), ex.Message);
        }
        finally
        {
            IsExplaining = false;
            _aiCts?.Dispose();
            _aiCts = null;
        }
    }

    [RelayCommand]
    private void CancelExplain() => _aiCts?.Cancel();

    [RelayCommand]
    private void ReportAiExplanation()
    {
        if (SelectedRow is { Recommendation.Ai: not null } row)
        {
            var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "unknown";
            ElevationService.OpenUrl(AiFeedbackLink.Build(row.Source, version, Vyron.AI.Prompts.PromptLibrary.Version));
        }
    }

    [RelayCommand]
    private async Task ProtectSelectedAsync() => await AddRuleAsync(ApplicationRuleKind.Protected);

    [RelayCommand]
    private async Task ExcludeSelectedAsync() => await AddRuleAsync(ApplicationRuleKind.Excluded);

    [RelayCommand]
    private void OpenFileLocation() => ElevationService.OpenFileLocation(SelectedRow?.Process.ExecutablePath);

    private async Task AddRuleAsync(ApplicationRuleKind kind)
    {
        if (SelectedRow is not { } row)
        {
            return;
        }
        var pattern = row.Process.ExecutablePath ?? row.Name;
        if (!ApplicationRuleValidator.TryCreate(kind, pattern, _paths, out var rule, out var error) || rule is null)
        {
            _notifications.ShowWarning(Loc.Get("Processes_RuleNotAddedTitle"), error ?? Loc.Get("Processes_RuleNotAddedMessage"));
            return;
        }
        await _rules.AddAsync(rule, CancellationToken.None);
        var isProtected = kind == ApplicationRuleKind.Protected;
        _notifications.ShowSuccess(
            Loc.Get(isProtected ? "Processes_AppProtectedTitle" : "Processes_AppExcludedTitle"),
            Loc.Format(isProtected ? "Processes_AppProtectedMessage" : "Processes_AppExcludedMessage", row.Name));
        await RefreshAsync();
    }

    private void LoadLatest()
    {
        var analysis = _state.LatestAnalysis;
        if (analysis is null)
        {
            return;
        }

        var seen = new HashSet<ProcessIdentity>();
        foreach (var item in analysis.Processes)
        {
            seen.Add(item.Process.Identity);
            if (_all.TryGetValue(item.Process.Identity, out var row))
            {
                row.Update(item);
            }
            else
            {
                row = new ProcessRowViewModel(item);
                row.PropertyChanged += OnRowPropertyChanged;
                _all[item.Process.Identity] = row;
            }
        }
        foreach (var gone in _all.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _all[gone].PropertyChanged -= OnRowPropertyChanged;
            _all.Remove(gone);
        }

        SummaryText = Loc.Format("Processes_Summary", analysis.Processes.Count, analysis.SafeToReviewCount, analysis.RequiresAttentionCount, analysis.ProtectedCount, analysis.Timestamp.LocalDateTime);
        if (SelectedRow is not null && !_all.ContainsKey(SelectedRow.Identity))
        {
            SelectedRow = null;
        }
        ApplyView();
        UpdateChecked();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProcessRowViewModel.IsChecked))
        {
            UpdateChecked();
        }
    }

    private void UpdateChecked() => CheckedCount = _all.Values.Count(r => r.IsChecked);

    private void ApplyView()
    {
        IEnumerable<ProcessRowViewModel> query = _all.Values;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var search = SearchText.Trim();
            query = query.Where(r => r.Matches(search));
        }
        query = FilterIndex switch
        {
            1 => query.Where(r => r.IsSafe),
            2 => query.Where(r => r.IsAttention),
            3 => query.Where(r => r.IsProtected),
            _ => query,
        };
        if (BackgroundOnly)
        {
            query = query.Where(r => r.Process.IsBackground);
        }

        Func<ProcessRowViewModel, object> key = SortColumn switch
        {
            "Name" => r => r.Name.ToLowerInvariant(),
            "Pid" => r => r.Pid,
            "Cpu" => r => r.Cpu,
            "Publisher" => r => r.Publisher.ToLowerInvariant(),
            "Type" => r => r.KindText,
            "Classification" => r => (int)r.Classification,
            "Risk" => r => (int)r.Recommendation.Risk,
            "Action" => r => r.ActionText,
            _ => r => r.Memory,
        };
        var ordered = (SortDescending ? query.OrderByDescending(key) : query.OrderBy(key)).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

        if (ordered.Count == Rows.Count && ordered.SequenceEqual(Rows))
        {
            return;
        }
        var selected = SelectedRow;
        Rows.Clear();
        foreach (var row in ordered)
        {
            Rows.Add(row);
        }
        SelectedRow = selected is not null && ordered.Contains(selected) ? selected : null;
    }
}
