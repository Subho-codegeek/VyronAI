using System.Runtime.InteropServices;
using System.Text;

namespace Vyron.SystemMonitor.Native;

/// <summary>Resolves .lnk shortcut targets via the Shell's IShellLink implementation.</summary>
internal static class ShellLinkResolver
{
    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass;

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, nint findData, uint flags);
        [PreserveSig] int GetIDList(out nint pidl);
        [PreserveSig] int SetIDList(nint pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
    }

    public static (string? Target, string? Arguments) Resolve(string shortcutPath)
    {
        object? link = null;
        try
        {
            link = new ShellLinkCoClass();
            if (((IPersistFile)link).Load(shortcutPath, 0) != 0)
            {
                return (null, null);
            }

            var shell = (IShellLinkW)link;
            var path = new StringBuilder(1024);
            var args = new StringBuilder(2048);
            var target = shell.GetPath(path, path.Capacity, 0, 0) == 0 && path.Length > 0 ? path.ToString() : null;
            var arguments = shell.GetArguments(args, args.Capacity) == 0 && args.Length > 0 ? args.ToString() : null;
            return (target, arguments);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            return (null, null);
        }
        finally
        {
            if (link is not null)
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }
}
