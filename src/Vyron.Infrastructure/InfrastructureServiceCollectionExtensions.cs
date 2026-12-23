using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vyron.Core.Abstractions;
using Vyron.Infrastructure.Persistence;
using Vyron.Infrastructure.Repositories;

namespace Vyron.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddVyronInfrastructure(this IServiceCollection services, AppPaths paths)
    {
        paths.EnsureCreated();
        services.AddSingleton<IAppPaths>(paths);

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
        }.ToString();

        services.AddDbContextFactory<VyronDbContext>(options => options.UseSqlite(connectionString));
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IApplicationRuleRepository, ApplicationRuleRepository>();
        services.AddSingleton<IHistoryRepository, HistoryRepository>();
        services.AddSingleton<IModelRepository, ModelRepository>();
        services.AddSingleton<Updates.UpdateChecker>();
        return services;
    }
}
