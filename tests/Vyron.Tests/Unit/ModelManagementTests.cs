using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Vyron.AI.Models;
using Vyron.Core.Models;
using Vyron.Infrastructure;
using Vyron.Security;
using Vyron.Tests.TestSupport;

namespace Vyron.Tests.Unit;

public sealed class ModelCatalogTests
{
    private static readonly PathValidator Paths = new();

    private static ModelDescriptor Valid(string id = "qwen3-test", string url = "https://huggingface.co/x/y/resolve/abc/model.gguf") => new()
    {
        Id = id,
        Family = "qwen3-test",
        DisplayName = "Test",
        Version = "1.0.0",
        FileName = "model.gguf",
        SizeBytes = 100,
        DownloadUrl = url,
        Sha256 = new string('a', 64),
        Format = "GGUF",
    };

    private static ModelCatalog Catalog(params ModelDescriptor[] models) =>
        new(new ModelManifest { TrustedHosts = ["huggingface.co"], Models = models }, Paths, NullLogger.Instance);

    [Fact]
    public void Shipped_manifest_is_valid_and_pins_verified_qwen3_models()
    {
        using var paths = new TestAppPaths();
        var catalog = new ModelCatalog(paths, Paths, NullLogger<ModelCatalog>.Instance);
        Assert.Null(catalog.LoadError);
        Assert.Equal(3, catalog.Manifest.Models.Count);
        Assert.Single(catalog.Manifest.Models, m => m.Recommended);
        Assert.Contains(catalog.Manifest.Models, m => m.Family == "qwen3-1.7b" && m.Quantization == "Q4_K_M");
        Assert.Contains(catalog.Manifest.Models, m => m.Family == "qwen3-0.6b");
        Assert.All(catalog.Manifest.Models, m =>
        {
            Assert.StartsWith("https://huggingface.co/", m.DownloadUrl);
            Assert.DoesNotContain("/resolve/main/", m.DownloadUrl);
            Assert.Equal("Apache-2.0", m.License);
            Assert.True(m.MinimumMemoryBytes > 0);
        });
    }

    [Theory]
    [InlineData("http://huggingface.co/x/model.gguf")]
    [InlineData("https://evil.example.com/model.gguf")]
    [InlineData("file:///C:/model.gguf")]
    public void Untrusted_urls_are_rejected(string url)
    {
        var catalog = Catalog(Valid(url: url));
        Assert.Empty(catalog.Manifest.Models);
        Assert.NotNull(catalog.LoadError);
    }

    [Fact]
    public void Invalid_entries_are_rejected()
    {
        var catalog = Catalog(
            Valid("ok"),
            Valid("bad-sha") with { Sha256 = "1234" },
            Valid("bad-name") with { FileName = "..\\..\\evil.gguf" },
            Valid("bad-format") with { FileName = "model.bin" },
            Valid("bad-size") with { SizeBytes = 0 },
            Valid("../escape"));
        Assert.Single(catalog.Manifest.Models);
        Assert.Equal("ok", catalog.Manifest.Models[0].Id);
    }
}

public sealed class ModelDownloaderTests
{
    private static readonly byte[] Payload = Enumerable.Range(0, 300_000).Select(i => (byte)(i % 251)).ToArray();

    private static ModelDescriptor Descriptor(long? size = null) => new()
    {
        Id = "m",
        Family = "m",
        DisplayName = "m",
        Version = "1.0.0",
        FileName = "m.gguf",
        SizeBytes = size ?? Payload.Length,
        DownloadUrl = "https://huggingface.co/m/resolve/abc/m.gguf",
        Sha256 = new string('0', 64),
    };

    private static HttpResponseMessage Full() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) };

    private static HttpResponseMessage Partial(long from)
    {
        var content = new ByteArrayContent(Payload[(int)from..]);
        content.Headers.ContentRange = new ContentRangeHeaderValue(from, Payload.Length - 1, Payload.Length);
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }

    private static ModelDownloader Downloader(ScriptedHandler handler) =>
        new(new HttpClient(handler), NullLogger<ModelDownloader>.Instance) { RetryDelay = _ => TimeSpan.Zero };

    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"vyron-dl-{Guid.NewGuid():N}.partial");

    [Fact]
    public async Task Downloads_complete_file()
    {
        var path = TempFile();
        try
        {
            await Downloader(new ScriptedHandler((_, _) => Full())).DownloadAsync(Descriptor(), path, ["huggingface.co"], null, TestContext.Current.CancellationToken);
            Assert.Equal(Payload, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Resumes_partial_file_with_range_request()
    {
        var path = TempFile();
        await File.WriteAllBytesAsync(path, Payload[..100_000], TestContext.Current.CancellationToken);
        var handler = new ScriptedHandler((request, _) => request.Headers.Range is { } range ? Partial(range.Ranges.First().From!.Value) : Full());
        try
        {
            await Downloader(handler).DownloadAsync(Descriptor(), path, ["huggingface.co"], null, TestContext.Current.CancellationToken);
            Assert.Equal(100_000, handler.Requests[0].Headers.Range!.Ranges.First().From);
            Assert.Equal(Payload, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Restarts_when_server_ignores_range()
    {
        var path = TempFile();
        await File.WriteAllBytesAsync(path, [1, 2, 3], TestContext.Current.CancellationToken);
        try
        {
            await Downloader(new ScriptedHandler((_, _) => Full())).DownloadAsync(Descriptor(), path, ["huggingface.co"], null, TestContext.Current.CancellationToken);
            Assert.Equal(Payload, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Retries_transient_failures()
    {
        var path = TempFile();
        var handler = new ScriptedHandler((_, call) => call < 3 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Full());
        try
        {
            await Downloader(handler).DownloadAsync(Descriptor(), path, ["huggingface.co"], null, TestContext.Current.CancellationToken);
            Assert.Equal(3, handler.Calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Rejects_size_mismatch_and_untrusted_sources()
    {
        var path = TempFile();
        try
        {
            await Assert.ThrowsAsync<ModelDownloadException>(() =>
                Downloader(new ScriptedHandler((_, _) => Full())).DownloadAsync(Descriptor(size: 10), path, ["huggingface.co"], null, TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ModelDownloadException>(() =>
                Downloader(new ScriptedHandler((_, _) => Full())).DownloadAsync(Descriptor(), path, ["example.com"], null, TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ModelDownloadException>(() =>
                Downloader(new ScriptedHandler((_, _) => Full())).DownloadAsync(Descriptor() with { DownloadUrl = "http://huggingface.co/m.gguf" }, path, ["huggingface.co"], null, TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ModelDownloadException>(() =>
                Downloader(new ScriptedHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound))).DownloadAsync(Descriptor(), path, ["huggingface.co"], null, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Rejects_redirect_to_insecure_location()
    {
        var path = TempFile();
        var handler = new ScriptedHandler((_, _) =>
        {
            var response = Full();
            response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://insecure.example.com/m.gguf");
            return response;
        });
        try
        {
            await Assert.ThrowsAsync<ModelDownloadException>(() =>
                Downloader(handler).DownloadAsync(Descriptor(), path, ["huggingface.co"], null, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public sealed class ModelManagerTests : IDisposable
{
    private static readonly byte[] Payload = [.. "GGUF"u8, .. Enumerable.Range(0, 4096).Select(i => (byte)i)];
    private readonly TestAppPaths _paths = new();
    private readonly InMemoryModelRepository _repository = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeInferenceEngine _engine = new();

    private ModelManager Manager(byte[] downloadPayload, string? sha = null)
    {
        var descriptor = new ModelDescriptor
        {
            Id = "qwen3-test",
            Family = "qwen3-test",
            DisplayName = "Test model",
            Version = "1.0.0",
            FileName = "test.gguf",
            SizeBytes = Payload.Length,
            DownloadUrl = "https://huggingface.co/t/resolve/abc/test.gguf",
            Sha256 = sha ?? Convert.ToHexStringLower(SHA256.HashData(Payload)),
            MinimumMemoryBytes = 4L << 30,
            RecommendedMemoryBytes = 8L << 30,
        };
        var catalog = new ModelCatalog(new ModelManifest { TrustedHosts = ["huggingface.co"], Models = [descriptor] }, new PathValidator(), NullLogger.Instance);
        return new ModelManager(catalog, _repository, new FakeDownloader(downloadPayload), new FileHasher(), _engine, _settings,
            new FakeMetrics(), _paths, new PathValidator(), NullLogger<ModelManager>.Instance);
    }

    [Fact]
    public async Task Verified_and_healthy_model_becomes_ready_and_active()
    {
        var manager = Manager(Payload);
        var stages = new List<ModelDownloadStage>();
        var installed = await manager.DownloadAndInstallAsync("qwen3-test", new SyncProgress<ModelDownloadProgress>(p => stages.Add(p.Stage)), TestContext.Current.CancellationToken);

        Assert.Equal(ModelInstallState.Ready, installed.State);
        Assert.True(installed.HealthCheckPassed);
        Assert.True(File.Exists(installed.FilePath));
        Assert.False(File.Exists(installed.FilePath + ".partial"));
        Assert.Equal("qwen3-test", _settings.Current.ActiveModelId);
        Assert.Contains(ModelDownloadStage.Verifying, stages);
        Assert.Contains(ModelDownloadStage.HealthCheck, stages);
        // Checksum progress must be delivered in order, before the health check, never after completion.
        Assert.True(stages.LastIndexOf(ModelDownloadStage.Verifying) < stages.IndexOf(ModelDownloadStage.HealthCheck), string.Join(", ", stages));
        Assert.Equal(ModelDownloadStage.Completed, stages[^1]);
        Assert.Equal(1, _engine.HealthChecks);
    }

    [Fact]
    public async Task Manually_copied_model_is_verified_without_downloading_and_rejected_if_wrong()
    {
        var directory = Path.Combine(_paths.ModelsDirectory, "qwen3-test");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "test.gguf");

        var wrong = Payload.ToArray();
        wrong[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(path, wrong, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<ModelIntegrityException>(() => Manager(Payload).DownloadAndInstallAsync("qwen3-test", null, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".partial"));

        await File.WriteAllBytesAsync(path, Payload, TestContext.Current.CancellationToken);
        var installed = await Manager(new byte[Payload.Length]).DownloadAndInstallAsync("qwen3-test", null, TestContext.Current.CancellationToken);
        Assert.Equal(ModelInstallState.Ready, installed.State);
        Assert.Equal(Payload, await File.ReadAllBytesAsync(installed.FilePath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Checksum_mismatch_deletes_the_file_and_never_marks_ready()
    {
        var tampered = Payload.ToArray();
        tampered[^1] ^= 0xFF;
        var manager = Manager(tampered);

        await Assert.ThrowsAsync<ModelIntegrityException>(() => manager.DownloadAndInstallAsync("qwen3-test", null, TestContext.Current.CancellationToken));

        var record = await _repository.GetAsync("qwen3-test", TestContext.Current.CancellationToken);
        Assert.Equal(ModelInstallState.Corrupt, record!.State);
        Assert.Empty(Directory.GetFiles(_paths.ModelsDirectory, "*.gguf*", SearchOption.AllDirectories));
        Assert.Null(_settings.Current.ActiveModelId);
        Assert.Null(await manager.GetActiveModelAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, _engine.HealthChecks);
    }

    [Fact]
    public async Task Failed_health_check_is_never_marked_ready()
    {
        _engine.HealthResult = false;
        var manager = Manager(Payload);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.DownloadAndInstallAsync("qwen3-test", null, TestContext.Current.CancellationToken));
        Assert.Equal(ModelInstallState.Failed, (await _repository.GetAsync("qwen3-test", TestContext.Current.CancellationToken))!.State);
        Assert.Null(_settings.Current.ActiveModelId);
    }

    [Fact]
    public async Task Modified_model_file_is_detected_and_reverification_restores_or_rejects()
    {
        var manager = Manager(Payload);
        var installed = await manager.DownloadAndInstallAsync("qwen3-test", null, TestContext.Current.CancellationToken);

        await File.AppendAllTextAsync(installed.FilePath, "tamper", TestContext.Current.CancellationToken);
        var status = (await manager.GetModelStatusesAsync(TestContext.Current.CancellationToken)).Single();
        Assert.Equal(ModelInstallState.Corrupt, status.Installed!.State);
        Assert.Null(await manager.GetActiveModelAsync(TestContext.Current.CancellationToken));

        Assert.False(await manager.VerifyModelAsync("qwen3-test", null, TestContext.Current.CancellationToken));
        Assert.Equal(ModelInstallState.Corrupt, (await _repository.GetAsync("qwen3-test", TestContext.Current.CancellationToken))!.State);
    }

    [Fact]
    public async Task Removing_the_active_model_unloads_it_and_deletes_files()
    {
        var manager = Manager(Payload);
        var installed = await manager.DownloadAndInstallAsync("qwen3-test", null, TestContext.Current.CancellationToken);
        await manager.RemoveModelAsync("qwen3-test", TestContext.Current.CancellationToken);

        Assert.False(File.Exists(installed.FilePath));
        Assert.Null(await _repository.GetAsync("qwen3-test", TestContext.Current.CancellationToken));
        Assert.Null(_settings.Current.ActiveModelId);
        Assert.True(_engine.Unloads > 0);
    }

    [Fact]
    public void Compatibility_reflects_installed_memory()
    {
        var manager = Manager(Payload);
        var descriptor = new ModelDescriptor
        {
            Id = "x", Family = "x", DisplayName = "x", Version = "1", FileName = "x.gguf", SizeBytes = 1, DownloadUrl = "https://huggingface.co/x", Sha256 = new string('a', 64),
            MinimumMemoryBytes = 64L << 30, RecommendedMemoryBytes = 96L << 30,
        };
        Assert.Equal(ModelCompatibility.Insufficient, manager.EvaluateCompatibility(descriptor, out _));
        Assert.Equal(ModelCompatibility.Recommended, manager.EvaluateCompatibility(descriptor with { MinimumMemoryBytes = 4L << 30, RecommendedMemoryBytes = 8L << 30 }, out _));
    }

    public void Dispose() => _paths.Dispose();

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
