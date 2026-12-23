using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Infrastructure.Persistence;

namespace Vyron.Infrastructure.Repositories;

internal static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };
}

public sealed class SettingsService : ISettingsService
{
    private const string Key = "app";
    private readonly IDbContextFactory<VyronDbContext> _factory;
    private readonly ILogger<SettingsService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _current = new();

    public SettingsService(IDbContextFactory<VyronDbContext> factory, ILogger<SettingsService> logger)
    {
        _factory = factory;
        _logger = logger;
    }

    public event EventHandler<AppSettings>? SettingsChanged;

    public AppSettings Current => _current;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == Key, cancellationToken).ConfigureAwait(false);
            if (row is not null)
            {
                _current = (JsonSerializer.Deserialize<AppSettings>(row.Json, JsonDefaults.Options) ?? new AppSettings()).Normalize();
            }
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Stored settings are invalid; defaults will be used");
            _current = new AppSettings();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var normalized = settings.Normalize();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == Key, cancellationToken).ConfigureAwait(false);
            var json = JsonSerializer.Serialize(normalized, JsonDefaults.Options);
            if (row is null)
            {
                db.Settings.Add(new SettingEntity { Key = Key, Json = json, UpdatedAt = DateTimeOffset.Now });
            }
            else
            {
                row.Json = json;
                row.UpdatedAt = DateTimeOffset.Now;
            }
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _current = normalized;
        }
        finally
        {
            _gate.Release();
        }
        SettingsChanged?.Invoke(this, normalized);
    }

    public Task UpdateAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken) =>
        SaveAsync(update(_current), cancellationToken);
}

public sealed class ApplicationRuleRepository : IApplicationRuleRepository
{
    private readonly IDbContextFactory<VyronDbContext> _factory;
    private IReadOnlyList<ApplicationRule> _cached = [];

    public ApplicationRuleRepository(IDbContextFactory<VyronDbContext> factory) => _factory = factory;

    public event EventHandler? RulesChanged;

    public IReadOnlyList<ApplicationRule> Cached => _cached;

    public async Task<IReadOnlyList<ApplicationRule>> GetAllAsync(CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.ApplicationRules.AsNoTracking().OrderBy(r => r.Pattern).ToListAsync(cancellationToken).ConfigureAwait(false);
        _cached = rows
            .Where(r => Enum.TryParse<ApplicationRuleKind>(r.Kind, out _))
            .Select(r => new ApplicationRule
            {
                Id = r.Id,
                Kind = Enum.Parse<ApplicationRuleKind>(r.Kind),
                Pattern = r.Pattern,
                CreatedAt = r.CreatedAt,
            })
            .ToList();
        return _cached;
    }

    public async Task AddAsync(ApplicationRule rule, CancellationToken cancellationToken)
    {
        await using (var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            var kind = rule.Kind.ToString();
            if (!await db.ApplicationRules.AnyAsync(r => r.Kind == kind && r.Pattern == rule.Pattern, cancellationToken).ConfigureAwait(false))
            {
                db.ApplicationRules.Add(new ApplicationRuleEntity { Id = rule.Id, Kind = kind, Pattern = rule.Pattern, CreatedAt = rule.CreatedAt });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        await GetAllAsync(cancellationToken).ConfigureAwait(false);
        RulesChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        await using (var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            await db.ApplicationRules.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
        await GetAllAsync(cancellationToken).ConfigureAwait(false);
        RulesChanged?.Invoke(this, EventArgs.Empty);
    }
}

public sealed class ModelRepository : IModelRepository
{
    private readonly IDbContextFactory<VyronDbContext> _factory;

    public ModelRepository(IDbContextFactory<VyronDbContext> factory) => _factory = factory;

    public async Task<IReadOnlyList<InstalledModel>> GetAllAsync(CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.InstalledModels.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(Map).ToList();
    }

    public async Task<InstalledModel?> GetAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.InstalledModels.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null ? null : Map(row);
    }

    public async Task UpsertAsync(InstalledModel model, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.InstalledModels.FirstOrDefaultAsync(m => m.Id == model.Id, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            row = new InstalledModelEntity { Id = model.Id };
            db.InstalledModels.Add(row);
        }
        row.Version = model.Version;
        row.FilePath = model.FilePath;
        row.Sha256 = model.Sha256;
        row.SizeBytes = model.SizeBytes;
        row.InstalledAt = model.InstalledAt;
        row.LastVerifiedAt = model.LastVerifiedAt;
        row.FileLastWriteUtc = model.FileLastWriteUtc;
        row.State = model.State.ToString();
        row.HealthCheckPassed = model.HealthCheckPassed;
        row.LastError = model.LastError;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.InstalledModels.Where(m => m.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private static InstalledModel Map(InstalledModelEntity e) => new()
    {
        Id = e.Id,
        Version = e.Version,
        FilePath = e.FilePath,
        Sha256 = e.Sha256,
        SizeBytes = e.SizeBytes,
        InstalledAt = e.InstalledAt,
        LastVerifiedAt = e.LastVerifiedAt,
        FileLastWriteUtc = DateTime.SpecifyKind(e.FileLastWriteUtc, DateTimeKind.Utc),
        State = Enum.TryParse<ModelInstallState>(e.State, out var s) ? s : ModelInstallState.Failed,
        HealthCheckPassed = e.HealthCheckPassed,
        LastError = e.LastError,
    };
}
