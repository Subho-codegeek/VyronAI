using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Vyron.Desktop.Services;

public sealed class DialogService(WindowService window)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<bool> ConfirmAsync(string title, object content, string primaryText, string? closeText = null, bool destructive = false)
    {
        var result = await ShowAsync(title, content, primaryText, closeText ?? Loc.Get("Common_Cancel"), destructive);
        return result == ContentDialogResult.Primary;
    }

    public async Task ShowMessageAsync(string title, object content, string? closeText = null) =>
        await ShowAsync(title, content, null, closeText ?? Loc.Get("Common_Close"), false);

    private async Task<ContentDialogResult> ShowAsync(string title, object content, string? primaryText, string closeText, bool destructive)
    {
        if (window.XamlRoot is null)
        {
            return ContentDialogResult.None;
        }

        await _gate.WaitAsync();
        try
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = content is string text
                    ? new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, MaxHeight = 480 }
                    : content,
                CloseButtonText = closeText,
                DefaultButton = primaryText is null ? ContentDialogButton.Close : destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
                XamlRoot = window.XamlRoot,
                RequestedTheme = window.RootElement?.ActualTheme ?? ElementTheme.Default,
            };
            if (primaryText is not null)
            {
                dialog.PrimaryButtonText = primaryText;
            }
            return await dialog.ShowAsync();
        }
        finally
        {
            _gate.Release();
        }
    }
}

public sealed class NotificationService(UiDispatcher dispatcher)
{
    private InfoBar? _bar;

    public void Attach(InfoBar bar) => _bar = bar;

    public void ShowInfo(string title, string message) => Show(InfoBarSeverity.Informational, title, message);

    public void ShowSuccess(string title, string message) => Show(InfoBarSeverity.Success, title, message);

    public void ShowWarning(string title, string message) => Show(InfoBarSeverity.Warning, title, message);

    public void ShowError(string title, string message) => Show(InfoBarSeverity.Error, title, message);

    private void Show(InfoBarSeverity severity, string title, string message) => dispatcher.Post(() =>
    {
        if (_bar is null)
        {
            return;
        }
        _bar.Severity = severity;
        _bar.Title = title;
        _bar.Message = message;
        _bar.IsOpen = true;
    });
}
