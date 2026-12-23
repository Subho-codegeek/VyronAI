using Microsoft.Extensions.DependencyInjection;
using Vyron.Core.Abstractions;

namespace Vyron.SystemMonitor;

public static class SystemMonitorServiceCollectionExtensions
{
    public static IServiceCollection AddVyronSystemMonitor(this IServiceCollection services)
    {
        services.AddSingleton<ISystemInfoProvider, SystemInfoProvider>();
        services.AddSingleton<ISystemMetricsProvider, SystemMetricsProvider>();
        services.AddSingleton<IServiceScanner, ServiceScanner>();
        services.AddSingleton<IProcessScanner, ProcessScanner>();
        services.AddSingleton<IStartupScanner, StartupScanner>();
        services.AddSingleton<IMonitoringService, MonitoringService>();
        return services;
    }
}
