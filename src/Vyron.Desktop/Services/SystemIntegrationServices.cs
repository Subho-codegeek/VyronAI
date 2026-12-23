using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Windows.UI;

namespace Vyron.Desktop.Services;

public sealed class ThemeService(WindowService window)
{
    public void Apply(ThemePreference preference)
    {
        if (window.RootElement is not { } root)
        {
            return;
        }
        root.RequestedTheme = preference switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        if (window.AppWindow?.TitleBar is { } titleBar)
        {
            var dark = root.ActualTheme == ElementTheme.Dark;
            titleBar.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
            titleBar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonHoverBackgroundColor = dark ? Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x20, 0, 0, 0);
        }
    }
}

/// <summary>Registers Vyron itself to start at sign-in when the user enables it (HKCU Run, current user only).</summary>
public sealed class SignInLaunchService(ILogger<SignInLaunchService> logger)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Vyron";

    public bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public void Apply(bool enabled, bool minimized)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled && Environment.ProcessPath is { } exe)
            {
                key.SetValue(ValueName, $"\"{exe}\"{(minimized ? " --minimized" : string.Empty)}", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            logger.LogWarning(ex, "Could not update sign-in launch registration");
        }
    }
}

/// <summary>Relaunches Vyron with administrator rights, only when the user explicitly asks.</summary>
public sealed class ElevationService(ISystemInfoProvider systemInfo)
{
    public bool IsElevated => systemInfo.IsElevated;

    public bool TryRestartElevated() => App.Restart(elevated: true);

    public static void OpenFolder(string path)
    {
        if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
    }

    public static void OpenServicesConsole() =>
        Process.Start(new ProcessStartInfo("mmc.exe") { ArgumentList = { "services.msc" }, UseShellExecute = true });

    public static void OpenTaskScheduler() =>
        Process.Start(new ProcessStartInfo("mmc.exe") { ArgumentList = { "taskschd.msc" }, UseShellExecute = true });

    public static void OpenFileLocation(string? filePath)
    {
        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", filePath }, UseShellExecute = false });
        }
    }

    public static void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }
}
