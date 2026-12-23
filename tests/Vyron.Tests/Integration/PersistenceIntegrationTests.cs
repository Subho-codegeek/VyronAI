using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Infrastructure.Logging;
using Vyron.Infrastructure.Persistence;
using Vyron.Infrastructure.Repositories;
using Vyron.Tests.TestSupport;

namespace Vyron.Tests.Integration;

/// <summary>SQLite + EF Core integration tests against a temporary database file.</summary>
public sealed class PersistenceIntegrationTests : IDisposable
{
    private readonly TestAppPaths _paths = new();

    private PooledFactory Factory() => new(_paths.DatabasePath);

    private async Task<DatabaseInitResult> InitializeAsync() =>
        await new DatabaseInitializer(Factory(), _paths, NullLogger<DatabaseInitializer>.Instance).InitializeAsync(TestContext.Current.CancellationToken);

    [Fact]
    public async Task Migrations_create_schema_and_settings_round_trip()
    {
        Assert.True((await InitializeAsync()).Succeeded);
        var settings = new SettingsService(Factory(), NullLogger<SettingsService>.Instance);
        await settings.SaveAsync(new AppSettings
        {
            Theme = ThemePreference.Dark,
            OptimizationMode = OptimizationMode.Assisted,
            ModelUnloadTimeoutMinutes = 500,
            Automation = new AutomationSettings { Enabled = true, AllowedKinds = [ApplicationKind.GameLauncher] },
        }, TestContext.Current.CancellationToken);

        var reloaded = new SettingsService(Factory(), NullLogger<SettingsService>.Instance);
        await reloaded.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ThemePreference.Dark, reloaded.Current.Theme);
        Assert.Equal(OptimizationMode.Assisted, reloaded.Current.OptimizationMode);
        Assert.Equal(120, reloaded.Current.ModelUnloadTimeoutMinutes);
        Assert.Contains(ApplicationKind.GameLauncher, reloaded.Current.Automation.AllowedKinds);
    }

    [Fact]
    public async Task Optimization_reports_startup_changes_and_scans_are_persisted()
    {
        await InitializeAsync();
        var history = new HistoryRepository(Factory());
        var before = new SystemMetricsSample { Timestamp = DateTimeOffset.Now, MemoryTotalBytes = 100, MemoryAvailableBytes = 40, CpuPercent = 30 };
        var after = before with { MemoryAvailableBytes = 50, CpuPercent = 20 };
        var report = new OptimizationReport
        {
            StartedAt = DateTimeOffset.Now.AddSeconds(-5),
            CompletedAt = DateTimeOffset.Now,
            Origin = ActionOrigin.User,
            Before = before,
            After = after,
            Warnings = ["w1"],
            MemoryHeldByTerminatedProcessesBytes = 1234,
            Actions = [new ActionRecord { Type = OptimizationActionType.TerminateProcess, TargetName = "a.exe", Origin = ActionOrigin.User, Outcome = ActionOutcome.Succeeded, Message = "ok" }],
        };
        await history.SaveReportAsync(report, TestContext.Current.CancellationToken);
        var change = new StartupChange
        {
            EntryId = "e", EntryName = "App", LocationDisplay = "HKCU", Scope = StartupScope.CurrentUser,
            ApprovedSubKey = "Run", ValueName = "App", Disabled = true, PreviousValue = null, NewValue = [3, 0, 0, 0],
        };
        await history.SaveStartupChangeAsync(change, TestContext.Current.CancellationToken);
        await history.SaveScanAsync(new ScanRecord { Timestamp = DateTimeOffset.Now, ProcessCount = 300 }, TestContext.Current.CancellationToken);
        await history.SavePerformanceSnapshotAsync(before, TestContext.Current.CancellationToken);

        var reports = await history.GetReportsAsync(10, TestContext.Current.CancellationToken);
        var loaded = Assert.Single(reports);
        Assert.Equal(10, loaded.MemoryUsedDeltaBytes * -1);
        Assert.Equal(1234, loaded.MemoryHeldByTerminatedProcessesBytes);
        Assert.Single(loaded.Actions);
        Assert.Equal("w1", Assert.Single(loaded.Warnings));

        var changes = await history.GetStartupChangesAsync(10, TestContext.Current.CancellationToken);
        Assert.Null(Assert.Single(changes).PreviousValue);
        await history.MarkStartupChangeRestoredAsync(change.Id, TestContext.Current.CancellationToken);
        Assert.True((await history.GetStartupChangeAsync(change.Id, TestContext.Current.CancellationToken))!.Restored);

        Assert.Single(await history.GetScansAsync(10, TestContext.Current.CancellationToken));
        Assert.Single(await history.GetPerformanceSnapshotsAsync(DateTimeOffset.Now.AddHours(-1), TestContext.Current.CancellationToken));

        await history.ClearAllAsync(TestContext.Current.CancellationToken);
        Assert.Empty(await history.GetReportsAsync(10, TestContext.Current.CancellationToken));
        Assert.Empty(await history.GetStartupChangesAsync(10, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Unrestored_startup_changes_survive_history_clearing()
    {
        await InitializeAsync();
        var history = new HistoryRepository(Factory());
        var change = new StartupChange
        {
            EntryId = "e", EntryName = "App", LocationDisplay = "HKCU", Scope = StartupScope.CurrentUser,
            ApprovedSubKey = "Run", ValueName = "App", Disabled = true, NewValue = [3],
        };
        await history.SaveStartupChangeAsync(change, TestContext.Current.CancellationToken);
        await history.ClearAllAsync(TestContext.Current.CancellationToken);
        Assert.Single(await history.GetStartupChangesAsync(10, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Application_rules_and_installed_models_are_persisted()
    {
        await InitializeAsync();
        var rules = new ApplicationRuleRepository(Factory());
        await rules.AddAsync(new ApplicationRule { Kind = ApplicationRuleKind.Protected, Pattern = "keep.exe" }, TestContext.Current.CancellationToken);
        await rules.AddAsync(new ApplicationRule { Kind = ApplicationRuleKind.Protected, Pattern = "keep.exe" }, TestContext.Current.CancellationToken);
        Assert.Single(rules.Cached);
        await rules.RemoveAsync(rules.Cached[0].Id, TestContext.Current.CancellationToken);
        Assert.Empty(rules.Cached);

        var models = new ModelRepository(Factory());
        await models.UpsertAsync(new InstalledModel { Id = "m", Version = "1", FilePath = "x", Sha256 = "y", State = ModelInstallState.Ready, FileLastWriteUtc = DateTime.UtcNow }, TestContext.Current.CancellationToken);
        var model = await models.GetAsync("m", TestContext.Current.CancellationToken);
        Assert.Equal(ModelInstallState.Ready, model!.State);
        Assert.Equal(DateTimeKind.Utc, model.FileLastWriteUtc.Kind);
    }

    [Fact]
    public async Task Corrupted_database_is_backed_up_and_recreated()
    {
        await File.WriteAllTextAsync(_paths.DatabasePath, "this is not a sqlite database at all, just garbage bytes that must be recovered from", TestContext.Current.CancellationToken);

        var result = await InitializeAsync();

        Assert.True(result.Succeeded);
        Assert.True(result.RecoveredFromCorruption);
        Assert.True(File.Exists(result.BackupPath));
        var settings = new SettingsService(Factory(), NullLogger<SettingsService>.Instance);
        await settings.SaveAsync(new AppSettings(), TestContext.Current.CancellationToken);
    }

    public void Dispose() => _paths.Dispose();

    private sealed class PooledFactory(string path) : IDbContextFactory<VyronDbContext>
    {
        private readonly DbContextOptions<VyronDbContext> _options = new DbContextOptionsBuilder<VyronDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString())
            .Options;

        public VyronDbContext CreateDbContext() => new(_options);
    }
}

public sealed class FileLoggerTests
{
    [Fact]
    public async Task Writes_structured_json_lines_and_applies_retention()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vyron-logs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var old = Path.Combine(dir, "vyron-20000101.log");
        await File.WriteAllTextAsync(old, "old", TestContext.Current.CancellationToken);
        File.SetLastWriteTime(old, DateTime.Now.AddDays(-30));
        try
        {
            using (var provider = new FileLoggerProvider(dir, LogLevel.Information, retentionDays: 7))
            {
                Assert.False(File.Exists(old));
                var logger = provider.CreateLogger("Test");
                logger.LogInformation("Closed {Name} with {Count} items", "app.exe", 3);
                logger.LogDebug("Filtered out");
            }

            var line = Assert.Single(await File.ReadAllLinesAsync(Directory.GetFiles(dir, "vyron-*.log").Single(), TestContext.Current.CancellationToken));
            using var json = System.Text.Json.JsonDocument.Parse(line);
            Assert.Equal("Information", json.RootElement.GetProperty("level").GetString());
            Assert.Equal("app.exe", json.RootElement.GetProperty("Name").GetString());
            Assert.Equal(3, json.RootElement.GetProperty("Count").GetDouble());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
