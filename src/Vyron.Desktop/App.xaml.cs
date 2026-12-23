using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Vyron.AI;
using Vyron.Core;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Desktop.Services;
using Vyron.Desktop.ViewModels;
using Vyron.Infrastructure;
using Vyron.Infrastructure.Logging;
using Vyron.Optimizer;
using Vyron.Security;
using Vyron.SystemMonitor;

namespace Vyron.Desktop;

public partial class App : Application
{
    private readonly string[] _args;
    private FileLoggerProvider? _fileLogger;
    private ILogger<App>? _logger;
    private MainWindow? _window;

    public App(string[] args)
    {
        _args = args;
        InitializeComponent();
        UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _logger?.LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            _logger?.LogCritical(e.ExceptionObject as Exception, "Fatal unhandled exception");
    }

    public static new App? Current => Application.Current as App;

    public static IServiceProvider Services { get; private set; } = null!;

    public bool StartMinimizedRequested => _args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var paths = new AppPaths();
        paths.EnsureCreated();
        _fileLogger = new FileLoggerProvider(paths.LogsDirectory);
        Services = ConfigureServices(paths, _fileLogger);
        _logger = Services.GetRequiredService<ILogger<App>>();
        _logger.LogInformation("Vyron {Version} starting on {OS}", typeof(App).Assembly.GetName().Version, Environment.OSVersion.VersionString);

        _window = Services.GetRequiredService<MainWindow>();
        Services.GetRequiredService<WindowService>().Attach(_window);
        _window.Closed += OnWindowClosed;
        _window.Activate();
        if (StartMinimizedRequested)
        {
            Services.GetRequiredService<WindowService>().Minimize();
        }

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        await Services.GetRequiredService<ShellViewModel>().InitializeAsync();
        Services.GetRequiredService<BackgroundModeService>().Initialize(startHidden: StartMinimizedRequested);
    }

    /// <summary>Exits for real, even when Vyron is set to keep running in the notification area.</summary>
    internal static void Shutdown() => Services.GetRequiredService<BackgroundModeService>().Exit();

    /// <summary>Starts a new instance (optionally elevated) and exits this one. Returns false if it could not start.</summary>
    internal static bool Restart(bool elevated = false)
    {
        if (Environment.ProcessPath is not { } exe)
        {
            return false;
        }
        Program.ReleaseInstance();
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, Verb = elevated ? "runas" : string.Empty });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Program.ReclaimInstance();
            Current?._logger?.LogWarning(ex, "Restart failed");
            return false;
        }
        Shutdown();
        return true;
    }

    internal void OnRedirectedActivation()
    {
        var window = Services?.GetService<WindowService>();
        window?.Dispatcher.TryEnqueue(window.BringToFront);
    }

    private static ServiceProvider ConfigureServices(AppPaths paths, FileLoggerProvider fileLogger)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(LogLevel.Debug);
            builder.AddProvider(fileLogger);
            builder.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
        });
        services.AddSingleton(fileLogger);

        services.AddVyronInfrastructure(paths);
        services.AddVyronCore();
        services.AddVyronSecurity();
        services.AddVyronSystemMonitor();
        services.AddVyronAi();
        services.AddVyronOptimizer();

        services.AddSingleton<WindowService>();
        services.AddSingleton<UiDispatcher>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<SignInLaunchService>();
        services.AddSingleton<ElevationService>();
        services.AddSingleton<PeriodicScanService>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<LanguageService>();
        services.AddSingleton<TrayIconService>();
        services.AddSingleton<BackgroundModeService>();

        services.AddSingleton<MainWindow>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<ScanViewModel>();
        services.AddSingleton<ProcessesViewModel>();
        services.AddSingleton<StartupViewModel>();
        services.AddSingleton<ServicesViewModel>();
        services.AddSingleton<AssistantViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<ModelManagerViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<OnboardingViewModel>();
        services.AddSingleton<OptimizationWorkflow>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled UI exception");
        // Keep the application alive for recoverable errors and tell the user what happened.
        e.Handled = true;
        Services?.GetService<NotificationService>()?.ShowError(Loc.Get("App_UnhandledErrorTitle"), e.Exception.Message);
    }

    private async void OnWindowClosed(object sender, WindowEventArgs args)
    {
        try
        {
            Services.GetService<TrayIconService>()?.Hide();
            Services.GetService<IAutomationService>()?.Stop();
            _logger?.LogInformation("Vyron exiting");
            if (Services is IAsyncDisposable disposable)
            {
                // Releases the model (native memory) and background loops; never block exit for long.
                await Task.WhenAny(disposable.DisposeAsync().AsTask(), Task.Delay(TimeSpan.FromSeconds(3)));
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error during shutdown");
        }
        finally
        {
            _fileLogger?.Dispose();
        }
    }

    internal static void ApplyLogLevel(AppSettings settings)
    {
        if (Services?.GetService<FileLoggerProvider>() is { } provider)
        {
            provider.MinimumLevel = settings.Logging.MinimumLevel switch
            {
                LogLevelSetting.Debug => LogLevel.Debug,
                LogLevelSetting.Warning => LogLevel.Warning,
                LogLevelSetting.Error => LogLevel.Error,
                _ => LogLevel.Information,
            };
            provider.RetentionDays = settings.Logging.RetentionDays;
            provider.MaxFileSizeBytes = settings.Logging.MaxFileSizeMb * 1024L * 1024L;
        }
    }
}
