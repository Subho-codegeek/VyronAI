using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Infrastructure.Persistence;

namespace Vyron.Infrastructure.Repositories;

public sealed class HistoryRepository : IHistoryRepository
{
    private readonly IDbContextFactory<VyronDbContext> _factory;

    public HistoryRepository(IDbContextFactory<VyronDbContext> factory) => _factory = factory;

    public async Task SaveReportAsync(OptimizationReport report, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.OptimizationReports.Add(new OptimizationReportEntity
        {
            Id = report.Id,
            StartedAt = report.StartedAt,
            CompletedAt = report.CompletedAt,
            Origin = report.Origin.ToString(),
            BeforeJson = report.Before is null ? null : JsonSerializer.Serialize(report.Before, JsonDefaults.Options),
            AfterJson = report.After is null ? null : JsonSerializer.Serialize(report.After, JsonDefaults.Options),
            WarningsJson = JsonSerializer.Serialize(report.Warnings, JsonDefaults.Options),
            MemoryHeldBytes = report.MemoryHeldByTerminatedProcessesBytes,
            Actions = report.Actions.Select(a => new ActionRecordEntity
            {
                Id = a.Id,
                ReportId = report.Id,
                Type = a.Type.ToString(),
                TargetName = a.TargetName,
                TargetPath = a.TargetPath,
                ProcessId = a.ProcessId,
                Origin = a.Origin.ToString(),
                Outcome = a.Outcome.ToString(),
                Message = a.Message,
                IsReversible = a.IsReversible,
                ReversalNote = a.ReversalNote,
                MemoryAtActionBytes = a.MemoryAtActionBytes,
                Timestamp = a.Timestamp,
            }).ToList(),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OptimizationReport>> GetReportsAsync(int take, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.OptimizationReports.AsNoTracking()
            .Include(r => r.Actions)
            .OrderByDescending(r => r.StartedAt)
            .Take(take)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return rows.Select(r => new OptimizationReport
        {
            Id = r.Id,
            StartedAt = r.StartedAt,
            CompletedAt = r.CompletedAt,
            Origin = Enum.TryParse<ActionOrigin>(r.Origin, out var o) ? o : ActionOrigin.User,
            Before = r.BeforeJson is null ? null : JsonSerializer.Deserialize<SystemMetricsSample>(r.BeforeJson, JsonDefaults.Options),
            After = r.AfterJson is null ? null : JsonSerializer.Deserialize<SystemMetricsSample>(r.AfterJson, JsonDefaults.Options),
            Warnings = JsonSerializer.Deserialize<List<string>>(r.WarningsJson, JsonDefaults.Options) ?? [],
            MemoryHeldByTerminatedProcessesBytes = r.MemoryHeldBytes,
            Actions = r.Actions.OrderBy(a => a.Timestamp).Select(a => new ActionRecord
            {
                Id = a.Id,
                Type = Enum.TryParse<OptimizationActionType>(a.Type, out var t) ? t : OptimizationActionType.TerminateProcess,
                TargetName = a.TargetName,
                TargetPath = a.TargetPath,
                ProcessId = a.ProcessId,
                Origin = Enum.TryParse<ActionOrigin>(a.Origin, out var ao) ? ao : ActionOrigin.User,
                Outcome = Enum.TryParse<ActionOutcome>(a.Outcome, out var oc) ? oc : ActionOutcome.Failed,
                Message = a.Message,
                IsReversible = a.IsReversible,
                ReversalNote = a.ReversalNote,
                MemoryAtActionBytes = a.MemoryAtActionBytes,
                Timestamp = a.Timestamp,
            }).ToList(),
        }).ToList();
    }

    public async Task SaveStartupChangeAsync(StartupChange change, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.StartupChanges.Add(new StartupChangeEntity
        {
            Id = change.Id,
            EntryId = change.EntryId,
            EntryName = change.EntryName,
            LocationDisplay = change.LocationDisplay,
            Scope = change.Scope.ToString(),
            ApprovedSubKey = change.ApprovedSubKey,
            ValueName = change.ValueName,
            Disabled = change.Disabled,
            PreviousValue = change.PreviousValue,
            NewValue = change.NewValue,
            Timestamp = change.Timestamp,
            Restored = change.Restored,
            RestoredAt = change.RestoredAt,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<StartupChange?> GetStartupChangeAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.StartupChanges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null ? null : Map(row);
    }

    public async Task<IReadOnlyList<StartupChange>> GetStartupChangesAsync(int take, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.StartupChanges.AsNoTracking().OrderByDescending(c => c.Timestamp).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(Map).ToList();
    }

    public async Task MarkStartupChangeRestoredAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.StartupChanges.FirstOrDefaultAsync(c => c.Id == id, cancellationToken).ConfigureAwait(false);
        if (row is not null)
        {
            row.Restored = true;
            row.RestoredAt = DateTimeOffset.Now;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SaveScanAsync(ScanRecord record, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.ScanRecords.Add(new ScanRecordEntity
        {
            Id = record.Id,
            Timestamp = record.Timestamp,
            ProcessCount = record.ProcessCount,
            BackgroundProcessCount = record.BackgroundProcessCount,
            SafeToReviewCount = record.SafeToReviewCount,
            RequiresAttentionCount = record.RequiresAttentionCount,
            ProtectedCount = record.ProtectedCount,
            CpuPercent = record.CpuPercent,
            MemoryUsedBytes = record.MemoryUsedBytes,
            MemoryTotalBytes = record.MemoryTotalBytes,
            AiUsed = record.AiUsed,
            AiModelId = record.AiModelId,
            DurationSeconds = record.DurationSeconds,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ScanRecord>> GetScansAsync(int take, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.ScanRecords.AsNoTracking().OrderByDescending(s => s.Timestamp).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(s => new ScanRecord
        {
            Id = s.Id,
            Timestamp = s.Timestamp,
            ProcessCount = s.ProcessCount,
            BackgroundProcessCount = s.BackgroundProcessCount,
            SafeToReviewCount = s.SafeToReviewCount,
            RequiresAttentionCount = s.RequiresAttentionCount,
            ProtectedCount = s.ProtectedCount,
            CpuPercent = s.CpuPercent,
            MemoryUsedBytes = s.MemoryUsedBytes,
            MemoryTotalBytes = s.MemoryTotalBytes,
            AiUsed = s.AiUsed,
            AiModelId = s.AiModelId,
            DurationSeconds = s.DurationSeconds,
        }).ToList();
    }

    public async Task SavePerformanceSnapshotAsync(SystemMetricsSample sample, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.PerformanceSnapshots.Add(new PerformanceSnapshotEntity
        {
            Timestamp = sample.Timestamp,
            CpuPercent = sample.CpuPercent,
            MemoryTotalBytes = sample.MemoryTotalBytes,
            MemoryAvailableBytes = sample.MemoryAvailableBytes,
            SystemCacheBytes = sample.SystemCacheBytes,
            DiskActivePercent = sample.DiskActivePercent,
            DiskReadBytesPerSec = sample.DiskReadBytesPerSec,
            DiskWriteBytesPerSec = sample.DiskWriteBytesPerSec,
            ProcessCount = sample.ProcessCount,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SystemMetricsSample>> GetPerformanceSnapshotsAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.PerformanceSnapshots.AsNoTracking()
            .Where(s => s.Timestamp >= since)
            .OrderBy(s => s.Timestamp)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(s => new SystemMetricsSample
        {
            Timestamp = s.Timestamp,
            CpuPercent = s.CpuPercent,
            MemoryTotalBytes = s.MemoryTotalBytes,
            MemoryAvailableBytes = s.MemoryAvailableBytes,
            SystemCacheBytes = s.SystemCacheBytes,
            DiskActivePercent = s.DiskActivePercent,
            DiskReadBytesPerSec = s.DiskReadBytesPerSec,
            DiskWriteBytesPerSec = s.DiskWriteBytesPerSec,
            ProcessCount = s.ProcessCount,
        }).ToList();
    }

    public async Task ApplyRetentionAsync(int retentionDays, CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.Now.AddDays(-Math.Max(1, retentionDays));
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.PerformanceSnapshots.Where(s => s.Timestamp < cutoff).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.ScanRecords.Where(s => s.Timestamp < cutoff).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        // Optimization reports and startup changes are kept longer: they are needed to restore startup entries.
        var reportCutoff = DateTimeOffset.Now.AddDays(-Math.Max(90, retentionDays));
        await db.OptimizationReports.Where(r => r.StartedAt < reportCutoff).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.PerformanceSnapshots.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.ScanRecords.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.ActionRecords.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.OptimizationReports.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        // Restorable startup changes are only removed once restored, so the user can always undo a change.
        await db.StartupChanges.Where(c => c.Restored).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private static StartupChange Map(StartupChangeEntity e) => new()
    {
        Id = e.Id,
        EntryId = e.EntryId,
        EntryName = e.EntryName,
        LocationDisplay = e.LocationDisplay,
        Scope = Enum.TryParse<StartupScope>(e.Scope, out var s) ? s : StartupScope.CurrentUser,
        ApprovedSubKey = e.ApprovedSubKey,
        ValueName = e.ValueName,
        Disabled = e.Disabled,
        PreviousValue = e.PreviousValue,
        NewValue = e.NewValue,
        Timestamp = e.Timestamp,
        Restored = e.Restored,
        RestoredAt = e.RestoredAt,
    };
}
