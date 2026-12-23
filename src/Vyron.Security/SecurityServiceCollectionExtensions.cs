using Microsoft.Extensions.DependencyInjection;
using Vyron.Core.Abstractions;

namespace Vyron.Security;

public static class SecurityServiceCollectionExtensions
{
    public static IServiceCollection AddVyronSecurity(this IServiceCollection services)
    {
        services.AddSingleton<ISignatureVerifier, SignatureVerifier>();
        services.AddSingleton<ISafetyPolicy, SafetyPolicy>();
        services.AddSingleton<IRecommendationValidator, RecommendationValidator>();
        services.AddSingleton<ITerminationGuard, TerminationGuard>();
        services.AddSingleton<IPathValidator, PathValidator>();
        return services;
    }
}
