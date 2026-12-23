using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Vyron.Optimizer.Native;

internal static unsafe partial class TerminationNative
{
    internal const uint PROCESS_TERMINATE = 0x0001;
    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    internal const uint SYNCHRONIZE = 0x00100000;
    internal const uint WAIT_OBJECT_0 = 0;
    internal const uint WAIT_TIMEOUT = 0x102;
    internal const uint STILL_ACTIVE = 259;
    internal const uint WM_CLOSE = 0x0010;
    internal const int ERROR_ACCESS_DENIED = 5;
    internal const int ERROR_INVALID_PARAMETER = 87;

    /// <summary>The only access rights Vyron ever requests on another process.</summary>
    internal const uint TerminationAccess = PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetProcessTimes(SafeProcessHandle process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* exeName, ref uint size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    internal static string? QueryImagePath(SafeProcessHandle handle)
    {
        const int capacity = 1024;
        var buffer = stackalloc char[capacity];
        uint size = capacity;
        return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    internal static List<nint> GetTopLevelWindows(int processId)
    {
        var state = new WindowSearch((uint)processId);
        var handle = GCHandle.Alloc(state);
        try
        {
            EnumWindows(&Callback, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return state.Windows;
    }

    private sealed class WindowSearch(uint processId)
    {
        public uint ProcessId { get; } = processId;
        public List<nint> Windows { get; } = [];
    }

    [UnmanagedCallersOnly]
    private static int Callback(nint hwnd, nint lParam)
    {
        try
        {
            var state = (WindowSearch)GCHandle.FromIntPtr(lParam).Target!;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == state.ProcessId)
            {
                state.Windows.Add(hwnd);
            }
        }
        catch
        {
        }
        return 1;
    }
}
