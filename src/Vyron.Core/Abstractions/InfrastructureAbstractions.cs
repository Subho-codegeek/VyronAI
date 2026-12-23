using Vyron.Core.Models;

namespace Vyron.Core.Abstractions;

public interface IAppPaths
{
    string DataDirectory { get; }
    string ModelsDirectory { get; }
    string LogsDirectory { get; }
    string DatabasePath { get; }
    string ApplicationDirectory { get; }
    string ManifestPath { get; }
}

public interface ISettingsService
{
    event EventHandler<AppSettings>? SettingsChanged;
    AppSettings Current { get; }
    Task LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken);
    Task UpdateAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken);
}

public interface IApplicationRuleRepository
{
    event EventHandler? RulesChanged;
    Task<IReadOnlyList<ApplicationRule>> GetAllAsync(CancellationToken cancellationToken);
    IReadOnlyList<ApplicationRule> Cached { get; }
    Task AddAsync(ApplicationRule rule, CancellationToken cancellationToken);
    Task RemoveAsync(Guid id, CancellationToken cancellationToken);
}

public interface IHistoryRepository
{
    Task SaveReportAsync(OptimizationReport report, CancellationToken cancellationToken);
    Task<IReadOnlyList<OptimizationReport>> GetReportsAsync(int take, CancellationToken cancellationToken);
    Task SaveStartupChangeAsync(StartupChange change, CancellationToken cancellationToken);
    Task<StartupChange?> GetStartupChangeAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<StartupChange>> GetStartupChangesAsync(int take, CancellationToken cancellationToken);
    Task MarkStartupChangeRestoredAsync(Guid id, CancellationToken cancellationToken);
    Task SaveScanAsync(ScanRecord record, CancellationToken cancellationToken);
    Task<IReadOnlyList<ScanRecord>> GetScansAsync(int take, CancellationToken cancellationToken);
    Task SavePerformanceSnapshotAsync(SystemMetricsSample sample, CancellationToken cancellationToken);
    Task<IReadOnlyList<SystemMetricsSample>> GetPerformanceSnapshotsAsync(DateTimeOffset since, CancellationToken cancellationToken);
    Task ApplyRetentionAsync(int retentionDays, CancellationToken cancellationToken);
    Task ClearAllAsync(CancellationToken cancellationToken);
}

public interface IModelRepository
{
    Task<IReadOnlyList<InstalledModel>> GetAllAsync(CancellationToken cancellationToken);
    Task<InstalledModel?> GetAsync(string id, CancellationToken cancellationToken);
    Task UpsertAsync(InstalledModel model, CancellationToken cancellationToken);
    Task DeleteAsync(string id, CancellationToken cancellationToken);
}

public interface IDatabaseInitializer
{
    /// <summary>Applies migrations; recovers from a corrupt database by backing it up and recreating it.</summary>
    Task<DatabaseInitResult> InitializeAsync(CancellationToken cancellationToken);
}

public sealed record DatabaseInitResult(bool Succeeded, bool RecoveredFromCorruption, string? BackupPath, string? Error);
