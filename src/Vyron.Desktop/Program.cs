using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Vyron.Desktop;

/// <summary>
/// Custom entry point: enforces a single running instance (a second launch activates the first window)
/// and checks the minimum supported Windows version before any UI is created.
/// </summary>
public static partial class Program
{
    public const int MinimumWindowsBuild = 19041;
    private const string InstanceKey = "Vyron-Main-Instance";

    [STAThread]
    private static int Main(string[] args)
    {
        if (Environment.OSVersion.Version.Build < MinimumWindowsBuild)
        {
            MessageBox(0, "Vyron requires Windows 10 version 2004 (build 19041) or later, or Windows 11.", "Vyron", 0x10);
            return 1;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();

        var mainInstance = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (!mainInstance.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Redirect on a worker thread to avoid blocking the STA while COM marshals the call.
            Task.Run(() => mainInstance.RedirectActivationToAsync(activation).AsTask()).Wait(TimeSpan.FromSeconds(10));
            return 0;
        }

        mainInstance.Activated += (_, _) => App.Current?.OnRedirectedActivation();
        Services.LanguageService.ApplyAtStartup(new Infrastructure.AppPaths().DataDirectory);

        Application.Start(callbackParams =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App(args);
        });
        return 0;
    }

    /// <summary>Lets a replacement process (restart) become the main instance instead of redirecting to this one.</summary>
    internal static void ReleaseInstance() => AppInstance.GetCurrent().UnregisterKey();

    internal static void ReclaimInstance() => AppInstance.FindOrRegisterForKey(InstanceKey);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int MessageBox(nint hwnd, string text, string caption, uint type);
}
