using Microsoft.Extensions.DependencyInjection;
using Vyron.Core.Abstractions;

namespace Vyron.Optimizer;

public static class OptimizerServiceCollectionExtensions
{
    public static IServiceCollection AddVyronOptimizer(this IServiceCollection services)
    {
        services.AddSingleton<IProcessTerminator, ProcessTerminator>();
        services.AddSingleton<IOptimizationService, OptimizationService>();
        services.AddSingleton<IStartupManager, StartupManager>();
        services.AddSingleton<IAutomationService, AutomationService>();
        return services;
    }
}
