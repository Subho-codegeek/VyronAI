using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Tests.TestSupport;

internal sealed class InMemorySettingsService(AppSettings? initial = null) : ISettingsService
{
    public event EventHandler<AppSettings>? SettingsChanged;
    public AppSettings Current { get; private set; } = initial ?? new AppSettings();
    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        Current = settings.Normalize();
        SettingsChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken) => SaveAsync(update(Current), cancellationToken);
}

internal sealed class InMemoryModelRepository : IModelRepository
{
    private readonly Dictionary<string, InstalledModel> _models = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<InstalledModel>> GetAllAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<InstalledModel>>(_models.Values.ToList());
    public Task<InstalledModel?> GetAsync(string id, CancellationToken cancellationToken) => Task.FromResult(_models.GetValueOrDefault(id));

    public Task UpsertAsync(InstalledModel model, CancellationToken cancellationToken)
    {
        _models[model.Id] = model;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        _models.Remove(id);
        return Task.CompletedTask;
    }
}

internal sealed class FakeMetrics(long totalMemory = 32L << 30, long available = 16L << 30) : ISystemMetricsProvider
{
    public MemoryAvailability GetMemory() => new(totalMemory, available);
    public SystemMetricsSample Sample() => new() { Timestamp = DateTimeOffset.Now, MemoryTotalBytes = totalMemory, MemoryAvailableBytes = available };
}

internal sealed class FakeInferenceEngine : ILocalInferenceEngine
{
    public bool HealthResult { get; set; } = true;
    public int HealthChecks { get; private set; }
    public int Unloads { get; private set; }
    public string? NextResponse { get; set; }
    public List<InferenceRequest> Requests { get; } = [];
    public InferenceEngineState State => InferenceEngineState.Unloaded;
    public string? LoadedModelId => null;
    public string? LastError => HealthResult ? null : "health check failed (fake)";
    public bool Available { get; set; } = true;
#pragma warning disable CS0067
    public event EventHandler? StateChanged;
#pragma warning restore CS0067

    public Task<bool> IsModelAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(Available);

    public Task<string> CompleteAsync(InferenceRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(NextResponse ?? string.Empty);
    }

    public async IAsyncEnumerable<string> StreamAsync(InferenceRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Requests.Add(request);
        await Task.Yield();
        yield return NextResponse ?? string.Empty;
    }

    public Task UnloadAsync()
    {
        Unloads++;
        return Task.CompletedTask;
    }

    public Task<bool> HealthCheckAsync(string modelPath, CancellationToken cancellationToken)
    {
        HealthChecks++;
        return Task.FromResult(HealthResult);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Writes a fixed payload as the "download", optionally corrupting it.</summary>
internal sealed class FakeDownloader(byte[] payload) : IModelDownloader
{
    public int Calls { get; private set; }

    public async Task DownloadAsync(ModelDescriptor descriptor, string partialFilePath, IReadOnlyList<string> trustedHosts,
        IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        Calls++;
        if (File.Exists(partialFilePath) && new FileInfo(partialFilePath).Length == descriptor.SizeBytes)
        {
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(partialFilePath)!);
        await File.WriteAllBytesAsync(partialFilePath, payload, cancellationToken);
        progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Downloading, payload.Length, payload.Length, 1, TimeSpan.Zero));
    }
}

internal sealed class TestAppPaths : IAppPaths, IDisposable
{
    public TestAppPaths()
    {
        DataDirectory = Path.Combine(Path.GetTempPath(), "vyron-tests", Guid.NewGuid().ToString("N"));
        ModelsDirectory = Path.Combine(DataDirectory, "models");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        DatabasePath = Path.Combine(DataDirectory, "vyron.db");
        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    public string DataDirectory { get; }
    public string ModelsDirectory { get; }
    public string LogsDirectory { get; }
    public string DatabasePath { get; }
    public string ApplicationDirectory => AppContext.BaseDirectory;
    public string ManifestPath => Path.Combine(AppContext.BaseDirectory, "config", "models.manifest.json");

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Scripted HTTP handler for downloader tests (no network).</summary>
internal sealed class ScriptedHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
{
    public int Calls { get; private set; }
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        Requests.Add(request);
        var response = respond(request, Calls);
        response.RequestMessage ??= request;
        return Task.FromResult(response);
    }
}
