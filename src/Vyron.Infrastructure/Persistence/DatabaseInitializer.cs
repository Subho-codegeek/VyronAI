using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;

namespace Vyron.Infrastructure.Persistence;

/// <summary>
/// Applies EF Core migrations. If the database file is corrupt or not a database, it is moved aside
/// (never deleted) and a fresh database is created so the application can keep working.
/// </summary>
public sealed class DatabaseInitializer : IDatabaseInitializer
{
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private readonly IDbContextFactory<VyronDbContext> _factory;
    private readonly IAppPaths _paths;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(IDbContextFactory<VyronDbContext> factory, IAppPaths paths, ILogger<DatabaseInitializer> logger)
    {
        _factory = factory;
        _paths = paths;
        _logger = logger;
    }

    public async Task<DatabaseInitResult> InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.DatabasePath)!);
        string? backup = null;
        var recovered = false;

        if (File.Exists(_paths.DatabasePath) && !await IsHealthyAsync(cancellationToken).ConfigureAwait(false))
        {
            backup = MoveAside();
            recovered = true;
        }

        try
        {
            await MigrateAsync(cancellationToken).ConfigureAwait(false);
            return new DatabaseInitResult(true, recovered, backup, null);
        }
        catch (SqliteException ex) when (!recovered && ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
        {
            _logger.LogError(ex, "Database corrupt during migration; recreating");
            backup = MoveAside();
            await MigrateAsync(cancellationToken).ConfigureAwait(false);
            return new DatabaseInitResult(true, true, backup, null);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Database initialization failed");
            return new DatabaseInitResult(false, recovered, backup, ex.Message);
        }
    }

    private async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _paths.DatabasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check;";
            var result = (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))?.ToString();
            var healthy = string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
            if (!healthy)
            {
                _logger.LogError("Database integrity check failed: {Result}", result);
            }
            return healthy;
        }
        catch (SqliteException ex)
        {
            _logger.LogError(ex, "Database could not be opened for integrity check");
            return false;
        }
    }

    private string MoveAside()
    {
        SqliteConnection.ClearAllPools();
        var backup = $"{_paths.DatabasePath}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
        File.Move(_paths.DatabasePath, backup, overwrite: true);
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var sidecar = _paths.DatabasePath + suffix;
            if (File.Exists(sidecar))
            {
                File.Move(sidecar, backup + suffix, overwrite: true);
            }
        }
        _logger.LogWarning("Corrupt database moved to {Backup}", Path.GetFileName(backup));
        return backup;
    }
}
