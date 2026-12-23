using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Vyron.Infrastructure.Persistence;

public sealed class VyronDbContext(DbContextOptions<VyronDbContext> options) : DbContext(options)
{
    public DbSet<SettingEntity> Settings => Set<SettingEntity>();
    public DbSet<ApplicationRuleEntity> ApplicationRules => Set<ApplicationRuleEntity>();
    public DbSet<InstalledModelEntity> InstalledModels => Set<InstalledModelEntity>();
    public DbSet<OptimizationReportEntity> OptimizationReports => Set<OptimizationReportEntity>();
    public DbSet<ActionRecordEntity> ActionRecords => Set<ActionRecordEntity>();
    public DbSet<StartupChangeEntity> StartupChanges => Set<StartupChangeEntity>();
    public DbSet<ScanRecordEntity> ScanRecords => Set<ScanRecordEntity>();
    public DbSet<PerformanceSnapshotEntity> PerformanceSnapshots => Set<PerformanceSnapshotEntity>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite cannot order or compare DateTimeOffset stored as text; store as sortable 64-bit values.
        // (Also applies to nullable DateTimeOffset properties.)
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SettingEntity>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(64);
        });

        modelBuilder.Entity<ApplicationRuleEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Pattern).HasMaxLength(520);
            e.HasIndex(x => new { x.Kind, x.Pattern }).IsUnique();
        });

        modelBuilder.Entity<InstalledModelEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.State).HasMaxLength(16);
            e.Property(x => x.Sha256).HasMaxLength(64);
        });

        modelBuilder.Entity<OptimizationReportEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.StartedAt);
            e.HasMany(x => x.Actions).WithOne().HasForeignKey(a => a.ReportId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ActionRecordEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ReportId);
        });

        modelBuilder.Entity<StartupChangeEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Timestamp);
        });

        modelBuilder.Entity<ScanRecordEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Timestamp);
        });

        modelBuilder.Entity<PerformanceSnapshotEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.HasIndex(x => x.Timestamp);
        });
    }
}

public sealed class SettingEntity
{
    public string Key { get; set; } = string.Empty;
    public string Json { get; set; } = "{}";
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ApplicationRuleEntity
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class InstalledModelEntity
{
    public string Id { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset InstalledAt { get; set; }
    public DateTimeOffset? LastVerifiedAt { get; set; }
    public DateTime FileLastWriteUtc { get; set; }
    public string State { get; set; } = string.Empty;
    public bool HealthCheckPassed { get; set; }
    public string? LastError { get; set; }
}

public sealed class OptimizationReportEntity
{
    public Guid Id { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset CompletedAt { get; set; }
    public string Origin { get; set; } = string.Empty;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public string WarningsJson { get; set; } = "[]";
    public long MemoryHeldBytes { get; set; }
    public List<ActionRecordEntity> Actions { get; set; } = [];
}

public sealed class ActionRecordEntity
{
    public Guid Id { get; set; }
    public Guid ReportId { get; set; }
    public string Type { get; set; } = string.Empty;
    public string TargetName { get; set; } = string.Empty;
    public string? TargetPath { get; set; }
    public int? ProcessId { get; set; }
    public string Origin { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsReversible { get; set; }
    public string? ReversalNote { get; set; }
    public long? MemoryAtActionBytes { get; set; }
    public DateTimeOffset Timestamp { get; set; }
}

public sealed class StartupChangeEntity
{
    public Guid Id { get; set; }
    public string EntryId { get; set; } = string.Empty;
    public string EntryName { get; set; } = string.Empty;
    public string LocationDisplay { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string ApprovedSubKey { get; set; } = string.Empty;
    public string ValueName { get; set; } = string.Empty;
    public bool Disabled { get; set; }
    public byte[]? PreviousValue { get; set; }
    public byte[]? NewValue { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public bool Restored { get; set; }
    public DateTimeOffset? RestoredAt { get; set; }
}

public sealed class ScanRecordEntity
{
    public Guid Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public int ProcessCount { get; set; }
    public int BackgroundProcessCount { get; set; }
    public int SafeToReviewCount { get; set; }
    public int RequiresAttentionCount { get; set; }
    public int ProtectedCount { get; set; }
    public double CpuPercent { get; set; }
    public long MemoryUsedBytes { get; set; }
    public long MemoryTotalBytes { get; set; }
    public bool AiUsed { get; set; }
    public string? AiModelId { get; set; }
    public double DurationSeconds { get; set; }
}

public sealed class PerformanceSnapshotEntity
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public double CpuPercent { get; set; }
    public long MemoryTotalBytes { get; set; }
    public long MemoryAvailableBytes { get; set; }
    public long SystemCacheBytes { get; set; }
    public double? DiskActivePercent { get; set; }
    public double? DiskReadBytesPerSec { get; set; }
    public double? DiskWriteBytesPerSec { get; set; }
    public int ProcessCount { get; set; }
}

/// <summary>Used only by the EF Core tools to generate migrations.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<VyronDbContext>
{
    public VyronDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<VyronDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
