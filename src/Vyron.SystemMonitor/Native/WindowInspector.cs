using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Vyron.SystemMonitor.Native.NativeMethods;

namespace Vyron.SystemMonitor.Native;

internal sealed class WindowSnapshot
{
    public HashSet<int> VisibleWindowPids { get; } = [];
    public HashSet<int> HungPids { get; } = [];
    public int ForegroundPid { get; set; }
}

/// <summary>Enumerates top-level windows to determine which processes have user-visible UI.</summary>
internal static unsafe class WindowInspector
{
    private const string UwpFrameClass = "ApplicationFrameWindow";
    private const string UwpCoreWindowClass = "Windows.UI.Core.CoreWindow";

    private sealed class EnumState
    {
        public readonly WindowSnapshot Snapshot = new();
        public uint ParentPid;
    }

    public static WindowSnapshot Capture()
    {
        var state = new EnumState();
        var handle = GCHandle.Alloc(state);
        try
        {
            EnumWindows(&TopLevelCallback, GCHandle.ToIntPtr(handle));

            var foreground = GetForegroundWindow();
            if (foreground != 0)
            {
                GetWindowThreadProcessId(foreground, out var fgPid);
                state.Snapshot.ForegroundPid = (int)fgPid;
                if (IsClass(foreground, UwpFrameClass))
                {
                    state.ParentPid = fgPid;
                    EnumChildWindows(foreground, &ForegroundUwpChildCallback, GCHandle.ToIntPtr(handle));
                }
            }
        }
        finally
        {
            handle.Free();
        }
        return state.Snapshot;
    }

    [UnmanagedCallersOnly]
    private static int TopLevelCallback(nint hwnd, nint lParam)
    {
        try
        {
            var state = (EnumState)GCHandle.FromIntPtr(lParam).Target!;
            if (!IsUserVisibleWindow(hwnd))
            {
                return 1;
            }

            GetWindowThreadProcessId(hwnd, out var pid);
            state.Snapshot.VisibleWindowPids.Add((int)pid);
            if (IsHungAppWindow(hwnd))
            {
                state.Snapshot.HungPids.Add((int)pid);
            }

            // UWP apps render inside a frame owned by ApplicationFrameHost; attribute the window to the app process.
            if (IsClass(hwnd, UwpFrameClass))
            {
                state.ParentPid = pid;
                EnumChildWindows(hwnd, &UwpChildCallback, lParam);
            }
        }
        catch
        {
            // Never let an exception cross the native boundary.
        }
        return 1;
    }

    [UnmanagedCallersOnly]
    private static int UwpChildCallback(nint hwnd, nint lParam)
    {
        try
        {
            var state = (EnumState)GCHandle.FromIntPtr(lParam).Target!;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != state.ParentPid && IsClass(hwnd, UwpCoreWindowClass))
            {
                state.Snapshot.VisibleWindowPids.Add((int)pid);
            }
        }
        catch
        {
        }
        return 1;
    }

    [UnmanagedCallersOnly]
    private static int ForegroundUwpChildCallback(nint hwnd, nint lParam)
    {
        try
        {
            var state = (EnumState)GCHandle.FromIntPtr(lParam).Target!;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != state.ParentPid && IsClass(hwnd, UwpCoreWindowClass))
            {
                state.Snapshot.ForegroundPid = (int)pid;
                return 0;
            }
        }
        catch
        {
        }
        return 1;
    }

    private static bool IsUserVisibleWindow(nint hwnd)
    {
        if (!IsWindowVisible(hwnd))
        {
            return false;
        }
        if (GetWindow(hwnd, GW_OWNER) != 0)
        {
            return false;
        }
        var exStyle = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((exStyle & WS_EX_TOOLWINDOW) != 0)
        {
            return false;
        }
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }
        return GetWindowTextLength(hwnd) > 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsClass(nint hwnd, string className)
    {
        var buffer = stackalloc char[64];
        var length = GetClassName(hwnd, buffer, 64);
        return length > 0 && new ReadOnlySpan<char>(buffer, length).Equals(className, StringComparison.Ordinal);
    }
}
