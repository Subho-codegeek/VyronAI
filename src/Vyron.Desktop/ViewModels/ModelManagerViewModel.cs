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

public sealed partial class ModelCardViewModel : ObservableObject
{
    private readonly ModelManagerViewModel _owner;

    public ModelCardViewModel(ModelStatus status, ModelManagerViewModel owner)
    {
        _owner = owner;
        Status = status;
    }

    public ModelStatus Status { get; private set; }
    public ModelDescriptor Descriptor => Status.Descriptor;
    public string Id => Descriptor.Id;

    [ObservableProperty] public partial bool IsDownloading { get; set; }
    [ObservableProperty] public partial bool IsVerifying { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = string.Empty;
    [ObservableProperty] public partial string? Error { get; set; }

    public string Name => Descriptor.DisplayName;
    public string Details => string.IsNullOrEmpty(Descriptor.Parameters)
        ? Loc.Format("Models_Details", Descriptor.Quantization, Descriptor.Format, Format.Bytes(Descriptor.SizeBytes))
        : Loc.Format("Models_DetailsWithParameters", Descriptor.Parameters, Descriptor.Quantization, Descriptor.Format, Format.Bytes(Descriptor.SizeBytes));
    public string Description => Descriptor.Description;
    public string Requirements => Descriptor.MinimumMemoryBytes > 0
        ? Loc.Format("Models_Requirements", Format.Bytes(Descriptor.MinimumMemoryBytes), Format.Bytes(Descriptor.RecommendedMemoryBytes))
        : string.Empty;
    public string CompatibilityText => Status.CompatibilityMessage;
    public bool IsCompatibilityWarning => Status.Compatibility is ModelCompatibility.NotRecommended or ModelCompatibility.Insufficient;
    public string LicenseText => string.IsNullOrEmpty(Descriptor.License) ? string.Empty : Loc.Format("Models_LicenseText", Descriptor.License, Descriptor.Source);
    public string ChecksumText => $"SHA-256 {Descriptor.Sha256}";
    public bool IsRecommended => Descriptor.Recommended;
    public bool IsActive => Status.IsActive;
    public ModelInstallState State => Status.Installed?.State ?? ModelInstallState.NotInstalled;
    public bool IsReady => State == ModelInstallState.Ready;
    public bool IsInstalled => State is ModelInstallState.Ready or ModelInstallState.Installed;
    public string StateText => IsActive ? Loc.Get("Models_State_Active") : State switch
    {
        ModelInstallState.Ready => Loc.Get("Models_State_Ready"),
        ModelInstallState.Installed => Loc.Get("Models_State_Installed"),
        ModelInstallState.Downloading => Loc.Get("Models_State_DownloadInterrupted"),
        ModelInstallState.Paused => Loc.Get("Models_State_Paused"),
        ModelInstallState.Verifying => Loc.Get("Models_State_VerificationInterrupted"),
        ModelInstallState.Failed => Loc.Get("Models_State_Failed"),
        ModelInstallState.Corrupt => Loc.Get("Models_State_Corrupt"),
        _ => Loc.Get("Models_State_NotInstalled"),
    };
    public string? LastError => Status.Installed?.LastError;
    public bool CanDownload => !IsDownloading && !IsInstalled && !string.IsNullOrEmpty(Descriptor.DownloadUrl);
    public string DownloadText => State switch
    {
        ModelInstallState.Paused or ModelInstallState.Downloading => Loc.Get("Models_ResumeDownload"),
        ModelInstallState.Failed or ModelInstallState.Corrupt or ModelInstallState.Verifying => Loc.Get("Models_RetryDownload"),
        _ => Loc.Get("Models_Download"),
    };
    public bool CanActivate => IsReady && !IsActive && !IsDownloading;
    public bool CanVerify => IsInstalled && !IsDownloading && !IsVerifying;
    public bool CanRemove => State != ModelInstallState.NotInstalled && !IsDownloading;
    public bool UpdateAvailable => Status.UpdateAvailable && Status.UpdateDescriptor is not null;
    public string UpdateText => Status.UpdateDescriptor is { } u ? Loc.Format("Models_UpdateAvailable", u.Version) : string.Empty;

    public void Update(ModelStatus status)
    {
        Status = status;
        OnPropertyChanged(string.Empty);
    }

    public void Apply(ModelDownloadProgress progress)
    {
        Progress = progress.Fraction * 100;
        ProgressText = progress.Stage switch
        {
            ModelDownloadStage.Downloading => progress.Message
                ?? Loc.Format("Models_Progress_Downloaded", Format.Bytes(progress.BytesDownloaded), Format.Bytes(progress.TotalBytes), progress.Fraction)
                   + (progress.BytesPerSecond > 0 ? " · " + Format.Rate(progress.BytesPerSecond) : string.Empty)
                   + (progress.EstimatedRemaining is { } eta && eta > TimeSpan.Zero ? " · " + Loc.Format("Models_Progress_TimeLeft", UiFormat.Duration(eta)) : string.Empty),
            ModelDownloadStage.Verifying => Loc.Format("Models_Progress_Verifying", progress.Fraction),
            ModelDownloadStage.HealthCheck => Loc.Get("Models_Progress_HealthCheck"),
            ModelDownloadStage.Completed => Loc.Get("Models_Progress_Ready"),
            _ => progress.Message ?? string.Empty,
        };
    }

    public void RefreshFlags() => OnPropertyChanged(string.Empty);

    public override string ToString() => Loc.Format("Models_CardAccessibleName", Name, StateText);

    [RelayCommand] private Task DownloadAsync() => _owner.StartDownloadAsync(this);
    [RelayCommand] private void Pause() => _owner.Pause(this);
    [RelayCommand] private Task ActivateAsync() => _owner.ActivateAsync(this);
    [RelayCommand] private Task VerifyAsync() => _owner.VerifyAsync(this);
    [RelayCommand] private Task RemoveAsync() => _owner.RemoveAsync(this);
    [RelayCommand] private Task UpdateModelAsync() => _owner.UpdateAsync(this);
    [RelayCommand] private void OpenSource() => ElevationService.OpenUrl(Descriptor.SourceUrl);
    [RelayCommand] private void OpenLicense() => ElevationService.OpenUrl(Descriptor.LicenseUrl);
}

public sealed partial class ModelManagerViewModel : PageViewModel
{
    private readonly IModelManager _manager;
    private readonly IModelCatalog _catalog;
    private readonly ILocalInferenceEngine _engine;
    private readonly ISettingsService _settings;
    private readonly DialogService _dialogs;
    private readonly NotificationService _notifications;
    private readonly UiDispatcher _dispatcher;
    private readonly ILogger<ModelManagerViewModel> _logger;
    private readonly Dictionary<string, CancellationTokenSource> _downloads = new(StringComparer.OrdinalIgnoreCase);

    public ModelManagerViewModel(
        IModelManager manager,
        IModelCatalog catalog,
        ILocalInferenceEngine engine,
        ISettingsService settings,
        DialogService dialogs,
        NotificationService notifications,
        UiDispatcher dispatcher,
        ILogger<ModelManagerViewModel> logger)
    {
        _manager = manager;
        _catalog = catalog;
        _engine = engine;
        _settings = settings;
        _dialogs = dialogs;
        _notifications = notifications;
        _dispatcher = dispatcher;
        _logger = logger;
        _engine.StateChanged += (_, _) => _dispatcher.Post(UpdateEngineStatus);
        ModelsDirectory = manager.ModelsDirectory;
        ManifestError = catalog.LoadError;
    }

    public ObservableCollection<ModelCardViewModel> Cards { get; } = [];

    public string ModelsDirectory { get; }

    public string? ManifestError { get; }

    [ObservableProperty] public partial string EngineStatus { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsModelLoaded { get; set; }

    public event EventHandler<string>? DownloadCompleted;

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        UpdateEngineStatus();
        await RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var statuses = await _manager.GetModelStatusesAsync(CancellationToken.None);
            var existing = Cards.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
            var ordered = statuses.OrderByDescending(s => s.Descriptor.Recommended).ThenBy(s => s.Descriptor.SizeBytes).ToList();
            var cards = new List<ModelCardViewModel>();
            foreach (var status in ordered)
            {
                if (existing.TryGetValue(status.Descriptor.Id, out var card))
                {
                    card.Update(status);
                }
                else
                {
                    card = new ModelCardViewModel(status, this);
                }
                cards.Add(card);
            }
            if (!cards.SequenceEqual(Cards))
            {
                Cards.Clear();
                foreach (var card in cards)
                {
                    Cards.Add(card);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not load model statuses");
            ErrorMessage = Loc.Format("Models_LoadError", ex.Message);
        }
    }

    public ModelCardViewModel? FindCard(string id) => Cards.FirstOrDefault(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public async Task<bool> StartDownloadAsync(ModelCardViewModel card, bool confirmCompatibility = true)
    {
        if (card.IsDownloading)
        {
            return false;
        }
        if (confirmCompatibility && card.IsCompatibilityWarning
            && !await _dialogs.ConfirmAsync(Loc.Get("Models_DownloadAnywayTitle"), Loc.Format("Models_DownloadAnywayMessage", card.CompatibilityText), Loc.Get("Models_Download")))
        {
            return false;
        }

        var cts = new CancellationTokenSource();
        _downloads[card.Id] = cts;
        card.IsDownloading = true;
        card.Error = null;
        card.RefreshFlags();
        var progress = new Progress<ModelDownloadProgress>(card.Apply);
        try
        {
            await _manager.DownloadAndInstallAsync(card.Id, progress, cts.Token);
            _notifications.ShowSuccess(Loc.Get("Models_ReadyTitle"), Loc.Format("Models_ReadyMessage", card.Name));
            DownloadCompleted?.Invoke(this, card.Id);
            return true;
        }
        catch (OperationCanceledException)
        {
            card.ProgressText = Loc.Get("Models_Progress_Paused");
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Model download failed for {Model}", card.Id);
            card.Error = ex.Message;
            return false;
        }
        finally
        {
            _downloads.Remove(card.Id);
            cts.Dispose();
            card.IsDownloading = false;
            await RefreshAsync();
            card.RefreshFlags();
        }
    }

    public void Pause(ModelCardViewModel card)
    {
        if (_downloads.TryGetValue(card.Id, out var cts))
        {
            cts.Cancel();
        }
    }

    public async Task ActivateAsync(ModelCardViewModel card)
    {
        try
        {
            await _manager.SetActiveModelAsync(card.Id, CancellationToken.None);
            _notifications.ShowSuccess(Loc.Get("Models_ActivatedTitle"), Loc.Format("Models_ActivatedMessage", card.Name));
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            _notifications.ShowError(Loc.Get("Models_ActivateFailedTitle"), ex.Message);
        }
    }

    public async Task VerifyAsync(ModelCardViewModel card)
    {
        card.IsVerifying = true;
        card.RefreshFlags();
        try
        {
            var progress = new Progress<double>(f =>
            {
                card.Progress = f * 100;
                card.ProgressText = Loc.Format("Models_Progress_Verifying", f);
            });
            var ok = await _manager.VerifyModelAsync(card.Id, progress, CancellationToken.None);
            card.ProgressText = string.Empty;
            if (ok)
            {
                _notifications.ShowSuccess(Loc.Get("Models_VerifiedTitle"), Loc.Format("Models_VerifiedMessage", card.Name));
            }
            else
            {
                _notifications.ShowError(Loc.Get("Models_VerifyFailedTitle"), Loc.Format("Models_VerifyMismatchMessage", card.Name));
            }
        }
        catch (Exception ex)
        {
            _notifications.ShowError(Loc.Get("Models_VerifyFailedTitle"), ex.Message);
        }
        finally
        {
            card.IsVerifying = false;
            await RefreshAsync();
        }
    }

    public async Task RemoveAsync(ModelCardViewModel card)
    {
        if (!await _dialogs.ConfirmAsync(Loc.Format("Models_RemoveConfirmTitle", card.Name),
                Loc.Format("Models_RemoveConfirmMessage", Format.Bytes(card.Descriptor.SizeBytes)),
                Loc.Get("Models_ConfirmRemove"), destructive: true))
        {
            return;
        }
        try
        {
            await _manager.RemoveModelAsync(card.Id, CancellationToken.None);
            _notifications.ShowSuccess(Loc.Get("Models_RemovedTitle"), Loc.Format("Models_RemovedMessage", card.Name));
        }
        catch (Exception ex)
        {
            _notifications.ShowError(Loc.Get("Models_RemoveFailedTitle"), ex.Message);
        }
        await RefreshAsync();
    }

    public async Task UpdateAsync(ModelCardViewModel card)
    {
        if (card.Status.UpdateDescriptor is not { } update || FindCard(update.Id) is not { } target)
        {
            return;
        }
        if (await StartDownloadAsync(target) && card.IsActive)
        {
            await _manager.SetActiveModelAsync(update.Id, CancellationToken.None);
            if (await _dialogs.ConfirmAsync(Loc.Get("Models_RemoveOldTitle"), Loc.Format("Models_RemoveOldMessage", update.DisplayName, update.Version), Loc.Get("Models_ConfirmRemove")))
            {
                await _manager.RemoveModelAsync(card.Id, CancellationToken.None);
            }
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private async Task UnloadAsync()
    {
        await _engine.UnloadAsync();
        _notifications.ShowInfo(Loc.Get("Models_UnloadedTitle"), Loc.Get("Models_UnloadedMessage"));
    }

    [RelayCommand]
    private void OpenModelsFolder() => ElevationService.OpenFolder(ModelsDirectory);

    private void UpdateEngineStatus()
    {
        IsModelLoaded = _engine.State is InferenceEngineState.Ready or InferenceEngineState.Busy;
        var device = _settings.Current.InferenceDevice == InferenceDevice.GpuWhenAvailable ? Loc.Get("Models_DeviceGpu") : Loc.Get("Models_DeviceCpu");
        EngineStatus = _engine.State switch
        {
            InferenceEngineState.Ready => Loc.Format("Models_EngineLoaded", _engine.LoadedModelId, device),
            InferenceEngineState.Busy => Loc.Format("Models_EngineGenerating", _engine.LoadedModelId),
            InferenceEngineState.Loading => Loc.Get("Models_EngineLoading"),
            InferenceEngineState.Error => Loc.Format("Models_EngineError", _engine.LastError),
            _ => Loc.Format("Models_EngineIdle", _settings.Current.ModelUnloadTimeoutMinutes, device),
        };
    }
}
