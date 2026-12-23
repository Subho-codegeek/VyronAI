using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Desktop.ViewModels;

public sealed partial class OnboardingViewModel : ObservableObject
{
    private readonly ModelManagerViewModel _models;
    private readonly ISettingsService _settings;
    private readonly ShellViewModel _shell;
    private ModelCardViewModel? _tracked;

    public OnboardingViewModel(ModelManagerViewModel models, ISettingsService settings, ShellViewModel shell)
    {
        _models = models;
        _settings = settings;
        _shell = shell;
    }

    public System.Collections.ObjectModel.ObservableCollection<ModelCardViewModel> Models => _models.Cards;

    [ObservableProperty] public partial int Step { get; set; }
    [ObservableProperty] public partial ModelCardViewModel? SelectedModel { get; set; }
    [ObservableProperty] public partial double DownloadProgress { get; set; }
    [ObservableProperty] public partial string DownloadText { get; set; } = string.Empty;
    [ObservableProperty] public partial string? DownloadError { get; set; }
    [ObservableProperty] public partial bool IsDownloading { get; set; }
    [ObservableProperty] public partial bool ModelInstalled { get; set; }

    public bool IsWelcomeStep => Step == 0;
    public bool IsPrivacyStep => Step == 1;
    public bool IsModelStep => Step == 2;
    public bool IsDownloadStep => Step == 3;
    public bool IsDoneStep => Step == 4;
    public bool CanDownload => SelectedModel is not null && !IsDownloading;
    public bool CanRetry => DownloadError is not null && !IsDownloading;

    partial void OnStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsWelcomeStep));
        OnPropertyChanged(nameof(IsPrivacyStep));
        OnPropertyChanged(nameof(IsModelStep));
        OnPropertyChanged(nameof(IsDownloadStep));
        OnPropertyChanged(nameof(IsDoneStep));
    }

    partial void OnSelectedModelChanged(ModelCardViewModel? value) => OnPropertyChanged(nameof(CanDownload));
    partial void OnIsDownloadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanRetry));
    }
    partial void OnDownloadErrorChanged(string? value) => OnPropertyChanged(nameof(CanRetry));

    public async Task InitializeAsync()
    {
        Step = 0;
        await _models.RefreshAsync();
        SelectedModel = Models.FirstOrDefault(m => m.IsRecommended && m.Status.Compatibility is ModelCompatibility.Recommended or ModelCompatibility.Supported)
            ?? Models.FirstOrDefault(m => m.Status.Compatibility is ModelCompatibility.Recommended or ModelCompatibility.Supported)
            ?? Models.FirstOrDefault();
        ModelInstalled = Models.Any(m => m.IsReady);
    }

    [RelayCommand]
    private void Next() => Step = Math.Min(4, Step + 1);

    [RelayCommand]
    private void Back() => Step = Math.Max(0, Step - 1);

    [RelayCommand]
    private void SelectModel(ModelCardViewModel card) => SelectedModel = card;

    [RelayCommand]
    private async Task DownloadAsync()
    {
        if (SelectedModel is not { } card)
        {
            return;
        }
        if (card.IsReady)
        {
            ModelInstalled = true;
            Step = 4;
            return;
        }

        Step = 3;
        DownloadError = null;
        IsDownloading = true;
        Track(card);
        var ok = await _models.StartDownloadAsync(card);
        IsDownloading = false;
        if (ok)
        {
            ModelInstalled = true;
            Step = 4;
        }
        else
        {
            DownloadError = card.Error ?? Loc.Get("Onboarding_DownloadPaused");
        }
    }

    [RelayCommand]
    private void PauseDownload()
    {
        if (SelectedModel is { } card)
        {
            _models.Pause(card);
        }
    }

    [RelayCommand]
    private async Task SkipAsync() => await FinishAsync();

    [RelayCommand]
    private async Task FinishAsync()
    {
        if (SelectedModel is { } card)
        {
            _models.Pause(card);
        }
        await _settings.UpdateAsync(s => s with { OnboardingCompleted = true }, CancellationToken.None);
        _shell.CompleteOnboarding();
    }

    private void Track(ModelCardViewModel card)
    {
        if (_tracked is not null)
        {
            _tracked.PropertyChanged -= OnCardChanged;
        }
        _tracked = card;
        card.PropertyChanged += OnCardChanged;
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ModelCardViewModel card)
        {
            return;
        }
        DownloadProgress = card.Progress;
        DownloadText = card.ProgressText;
    }
}
