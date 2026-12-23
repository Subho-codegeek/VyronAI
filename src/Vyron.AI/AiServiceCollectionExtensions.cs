using Microsoft.Extensions.DependencyInjection;
using Vyron.AI.Assistant;
using Vyron.AI.Inference;
using Vyron.AI.Models;
using Vyron.Core.Abstractions;

namespace Vyron.AI;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddVyronAi(this IServiceCollection services)
    {
        services.AddSingleton<IModelCatalog, ModelCatalog>();
        services.AddSingleton<IFileHasher, FileHasher>();
        services.AddSingleton<IModelDownloader, ModelDownloader>();
        services.AddSingleton<ILocalInferenceEngine, LlamaInferenceEngine>();
        services.AddSingleton<IModelManager, ModelManager>();
        services.AddSingleton<IAiProcessAnalyzer, AiProcessAnalyzer>();
        services.AddSingleton<IAssistantService, AssistantService>();
        return services;
    }
}
