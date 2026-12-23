using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using static Vyron.Desktop.Native.TrayNative;

namespace Vyron.Desktop.Services;

public enum TrayCommand
{
    Open = 1,
    StopAutomation = 2,
    Exit = 3,
}

public sealed record TrayMenuItem(TrayCommand Command, string Text);

/// <summary>
/// Notification-area icon backed by a hidden Win32 owner window. All members must be called on the UI thread,
/// which also pumps this window's messages.
/// </summary>
public sealed unsafe class TrayIconService(ILogger<TrayIconService> logger) : IDisposable
{
    private const string WindowClassName = "Vyron.TrayOwner";
    private const uint IconId = 1;
    private const uint CallbackMessage = WM_APP + 1;
    private static TrayIconService? s_current;

    private readonly ILogger<TrayIconService> _logger = logger;
    private nint _hwnd;
    private nint _icon;
    private uint _taskbarCreatedMessage;
    private string _tooltip = "Vyron";

    /// <summary>Raised when the user picks a menu item or clicks the icon (<see cref="TrayCommand.Open"/>).</summary>
    public event EventHandler<TrayCommand>? CommandInvoked;

    /// <summary>Supplies the context menu each time it opens, so the text and items reflect the current state.</summary>
    public Func<IReadOnlyList<TrayMenuItem>>? MenuProvider { get; set; }

    public bool IsVisible { get; private set; }

    public void Show(string tooltip)
    {
        _tooltip = tooltip;
        if (IsVisible || !EnsureWindow())
        {
            return;
        }
        var data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        CopyText(data.szTip, _tooltip, 128);
        if (!Shell_NotifyIcon(NIM_ADD, &data))
        {
            _logger.LogWarning("Could not add the notification-area icon");
            return;
        }
        data.uVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIcon(NIM_SETVERSION, &data);
        IsVisible = true;
    }

    public void Hide()
    {
        if (!IsVisible)
        {
            return;
        }
        var data = CreateData(0);
        Shell_NotifyIcon(NIM_DELETE, &data);
        IsVisible = false;
    }

    public void ShowBalloon(string title, string text)
    {
        if (!IsVisible)
        {
            return;
        }
        var data = CreateData(NIF_INFO);
        data.dwInfoFlags = NIIF_INFO | NIIF_RESPECT_QUIET_TIME;
        CopyText(data.szInfoTitle, title, 64);
        CopyText(data.szInfo, text, 256);
        Shell_NotifyIcon(NIM_MODIFY, &data);
    }

    public void Dispose()
    {
        Hide();
        if (_hwnd != 0)
        {
            DestroyWindow(_hwnd);
            _hwnd = 0;
        }
        if (_icon != 0)
        {
            DestroyIcon(_icon);
            _icon = 0;
        }
        if (s_current == this)
        {
            s_current = null;
        }
    }

    private bool EnsureWindow()
    {
        if (_hwnd != 0)
        {
            return true;
        }
        var instance = GetModuleHandle(null);
        fixed (char* className = WindowClassName)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WindowProc,
                hInstance = instance,
                lpszClassName = className,
            };
            // Returns 0 when the class already exists (e.g. after Dispose); CreateWindowEx still succeeds then.
            RegisterClassEx(&windowClass);
        }
        s_current = this;
        _hwnd = CreateWindowEx(0, WindowClassName, "Vyron", WS_POPUP, 0, 0, 0, 0, 0, 0, instance, 0);
        if (_hwnd == 0)
        {
            _logger.LogWarning("Could not create the notification-area owner window (error {Error})", Marshal.GetLastPInvokeError());
            return false;
        }
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        var size = GetSystemMetrics(SM_CXSMICON);
        _icon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "Vyron.ico"), IMAGE_ICON, size, size, LR_LOADFROMFILE);
        return true;
    }

    private NOTIFYICONDATAW CreateData(uint flags) => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = _hwnd,
        uID = IconId,
        uFlags = flags,
    };

    private static void CopyText(char* destination, string text, int capacity)
    {
        var length = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, length).CopyTo(new Span<char>(destination, capacity));
        destination[length] = '\0';
    }

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        if (s_current is { } tray && hwnd == tray._hwnd)
        {
            try
            {
                if (tray.HandleMessage(message, wParam, lParam))
                {
                    return 0;
                }
            }
            catch (Exception ex)
            {
                // Exceptions must not cross the native boundary.
                tray._logger.LogError(ex, "Notification-area message handling failed");
                return 0;
            }
        }
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private bool HandleMessage(uint message, nint wParam, nint lParam)
    {
        if (message == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            // Explorer restarted: the icon is gone and must be added again.
            if (IsVisible)
            {
                IsVisible = false;
                Show(_tooltip);
            }
            return true;
        }
        if (message != CallbackMessage)
        {
            return false;
        }
        switch ((uint)(lParam & 0xFFFF))
        {
            case NIN_SELECT:
            case NIN_KEYSELECT:
            case NIN_BALLOONUSERCLICK:
                CommandInvoked?.Invoke(this, TrayCommand.Open);
                return true;
            case WM_CONTEXTMENU:
                ShowMenu((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF));
                return true;
            default:
                return false;
        }
    }

    private void ShowMenu(int x, int y)
    {
        var items = MenuProvider?.Invoke() ?? [];
        if (items.Count == 0)
        {
            return;
        }
        var menu = CreatePopupMenu();
        try
        {
            foreach (var item in items)
            {
                if (item.Command == TrayCommand.Exit)
                {
                    AppendMenu(menu, MF_SEPARATOR, 0, null);
                }
                AppendMenu(menu, MF_STRING, (nuint)item.Command, item.Text);
            }
            SetMenuDefaultItem(menu, (uint)TrayCommand.Open, 0);
            // The owner must be foreground or the menu will not close when the user clicks elsewhere.
            SetForegroundWindow(_hwnd);
            var selected = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_BOTTOMALIGN | TPM_RETURNCMD, x, y, _hwnd, 0);
            PostMessage(_hwnd, WM_NULL, 0, 0);
            if (selected > 0)
            {
                CommandInvoked?.Invoke(this, (TrayCommand)selected);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }
}
