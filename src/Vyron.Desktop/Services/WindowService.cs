using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Vyron.Desktop.Services;

/// <summary>Tracks main-window visibility so live monitoring can pause while the window is hidden or minimized.</summary>
public sealed class WindowService
{
    private MainWindow? _window;

    public event EventHandler<bool>? VisibilityChanged;

    public DispatcherQueue Dispatcher { get; private set; } = DispatcherQueue.GetForCurrentThread();

    public bool IsVisible { get; private set; } = true;

    public nint Handle => _window is null ? 0 : WindowNative.GetWindowHandle(_window);

    public XamlRoot? XamlRoot => _window?.Content?.XamlRoot;

    public FrameworkElement? RootElement => _window?.Content as FrameworkElement;

    public AppWindow? AppWindow => _window?.AppWindow;

    public void Attach(MainWindow window)
    {
        _window = window;
        Dispatcher = window.DispatcherQueue;
        window.VisibilityChanged += (_, e) => Update(e.Visible && !IsMinimized());
        window.AppWindow.Changed += (_, e) =>
        {
            if (e.DidPresenterChange || e.DidSizeChange || e.DidVisibilityChange)
            {
                Update(window.AppWindow.IsVisible && !IsMinimized());
            }
        };
    }

    public void HideToTray() => _window?.AppWindow.Hide();

    public void Close() => _window?.Close();

    public void Minimize()
    {
        if (_window?.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Minimize();
        }
    }

    public void BringToFront()
    {
        if (_window is null)
        {
            return;
        }
        if (!_window.AppWindow.IsVisible)
        {
            _window.AppWindow.Show();
        }
        if (_window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        _window.Activate();
    }

    private bool IsMinimized() =>
        _window?.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };

    private void Update(bool visible)
    {
        if (visible == IsVisible)
        {
            return;
        }
        IsVisible = visible;
        VisibilityChanged?.Invoke(this, visible);
    }
}

public sealed class UiDispatcher(WindowService window)
{
    public void Post(Action action)
    {
        var queue = window.Dispatcher;
        if (queue.HasThreadAccess)
        {
            action();
        }
        else
        {
            queue.TryEnqueue(() => action());
        }
    }

    public Task RunAsync(Action action)
    {
        var queue = window.Dispatcher;
        if (queue.HasThreadAccess)
        {
            action();
            return Task.CompletedTask;
        }
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.TryEnqueue(() =>
        {
            try
            {
                action();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }))
        {
            tcs.SetCanceled();
        }
        return tcs.Task;
    }
}
