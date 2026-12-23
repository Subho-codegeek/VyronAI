using Microsoft.Extensions.DependencyInjection;
using Vyron.Core.Abstractions;
using Vyron.Core.Knowledge;
using Vyron.Core.Rules;
using Vyron.Core.Services;

namespace Vyron.Core;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddVyronCore(this IServiceCollection services)
    {
        services.AddSingleton<IKnowledgeBase, KnowledgeBase>();
        services.AddSingleton<IRuleBasedClassifier, RuleBasedClassifier>();
        services.AddSingleton<ISystemStateStore, SystemStateStore>();
        services.AddSingleton<IAnalysisService, AnalysisService>();
        return services;
    }
}
