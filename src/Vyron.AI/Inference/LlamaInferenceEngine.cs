using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;
using Microsoft.Extensions.Logging;
using Vyron.AI.Prompts;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.AI.Inference;

public sealed class ModelUnavailableException(string message) : Exception(message);

/// <summary>
/// In-process llama.cpp inference via LLamaSharp. The model is loaded lazily on the first request,
/// requests are serialized, and the model is unloaded after a configurable period of inactivity.
/// Every load re-checks the file against its verified size and timestamp.
/// </summary>
public sealed class LlamaInferenceEngine : ILocalInferenceEngine
{
    private const uint ContextSize = 3072;
    private const long KvBytesPerToken = 114_688;
    private const long ComputeOverheadBytes = 384L * 1024 * 1024;
    private static readonly Lock NativeConfigLock = new();
    private static bool _nativeConfigured;

    private readonly IModelRepository _repository;
    private readonly ISettingsService _settings;
    private readonly ISystemMetricsProvider _metrics;
    private readonly ILogger<LlamaInferenceEngine> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _unloadTimer;
    private LLamaWeights? _weights;
    private ModelParams? _params;
    private string? _loadedPath;
    private long _lastUsedTicks;
    private InferenceEngineState _state = InferenceEngineState.Unloaded;

    public LlamaInferenceEngine(IModelRepository repository, ISettingsService settings, ISystemMetricsProvider metrics, ILogger<LlamaInferenceEngine> logger)
    {
        _repository = repository;
        _settings = settings;
        _metrics = metrics;
        _logger = logger;
        _unloadTimer = new Timer(_ => _ = UnloadIfIdleAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event EventHandler? StateChanged;

    public InferenceEngineState State
    {
        get => _state;
        private set
        {
            if (_state != value)
            {
                _state = value;
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string? LoadedModelId { get; private set; }

    public string? LastError { get; private set; }

    public async Task<bool> IsModelAvailableAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ResolveActiveModelAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ModelUnavailableException)
        {
            return false;
        }
    }

    public async Task<string> CompleteAsync(InferenceRequest request, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        await foreach (var token in StreamAsync(request, cancellationToken).ConfigureAwait(false))
        {
            sb.Append(token);
        }
        return sb.ToString();
    }

    public async IAsyncEnumerable<string> StreamAsync(InferenceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(request.Timeout);
        var token = timeout.Token;

        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var weights = await EnsureLoadedAsync(token).ConfigureAwait(false);
            State = InferenceEngineState.Busy;
            var stopwatch = Stopwatch.StartNew();
            var produced = 0;

            var executor = new StatelessExecutor(weights, _params!, _logger) { ApplyTemplate = false };
            var inference = CreateInferenceParams(request);
            var prompt = ChatMlFormatter.Format(request);

            await foreach (var piece in executor.InferAsync(prompt, inference, token).ConfigureAwait(false))
            {
                produced++;
                yield return piece;
            }

            // LLamaSharp ends the stream quietly when cancelled; surface it so callers can tell a
            // cancelled or timed-out generation from a complete one.
            token.ThrowIfCancellationRequested();

            _logger.LogInformation("Inference completed: {Tokens} tokens in {Seconds:0.0}s ({Rate:0.0} tok/s)",
                produced, stopwatch.Elapsed.TotalSeconds, produced / Math.Max(0.001, stopwatch.Elapsed.TotalSeconds));
        }
        finally
        {
            if (_weights is not null)
            {
                State = InferenceEngineState.Ready;
            }
            Touch();
            _gate.Release();
        }
    }

    public async Task UnloadAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            UnloadCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> HealthCheckAsync(string modelPath, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        LLamaWeights? weights = null;
        var temporary = false;
        try
        {
            LastError = null;
            ValidateGguf(modelPath);
            EnsureMemory(new FileInfo(modelPath).Length);

            if (_weights is not null && string.Equals(_loadedPath, modelPath, StringComparison.OrdinalIgnoreCase))
            {
                weights = _weights;
            }
            else
            {
                var parameters = CreateModelParams(modelPath);
                weights = await LLamaWeights.LoadFromFileAsync(parameters, cancellationToken).ConfigureAwait(false);
                temporary = true;
            }

            if (weights.Metadata.TryGetValue("general.architecture", out var architecture)
                && !architecture.StartsWith("qwen", StringComparison.OrdinalIgnoreCase))
            {
                LastError = $"Unexpected model architecture '{architecture}'.";
                return false;
            }

            var request = new InferenceRequest
            {
                SystemPrompt = "You are a health check. Reply with JSON.",
                Messages = [new ChatMessage(ChatRole.User, "Reply with {\"status\":\"ok\"}.")],
                MaxTokens = 24,
                Temperature = 0.1f,
                Grammar = PromptLibrary.HealthCheckGrammar,
            };

            var executor = new StatelessExecutor(weights, CreateModelParams(modelPath), _logger) { ApplyTemplate = false };
            var output = new StringBuilder();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            await foreach (var piece in executor.InferAsync(ChatMlFormatter.Format(request), CreateInferenceParams(request), timeout.Token).ConfigureAwait(false))
            {
                output.Append(piece);
            }
            timeout.Token.ThrowIfCancellationRequested();

            var text = output.ToString();
            var ok = text.Contains("\"status\"", StringComparison.Ordinal);
            if (!ok)
            {
                LastError = "The model did not produce a valid response during the health check.";
            }
            _logger.LogInformation("Model health check {Result} for {Model}", ok ? "passed" : "failed", Path.GetFileName(modelPath));
            return ok;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LastError = Describe(ex);
            _logger.LogError(ex, "Model health check failed for {Model}", Path.GetFileName(modelPath));
            return false;
        }
        finally
        {
            if (temporary)
            {
                weights?.Dispose();
            }
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _unloadTimer.DisposeAsync().ConfigureAwait(false);
        await UnloadAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    private async Task<LLamaWeights> EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        var model = await ResolveActiveModelAsync(cancellationToken).ConfigureAwait(false);
        if (_weights is not null && LoadedModelId == model.Id && string.Equals(_loadedPath, model.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return _weights;
        }

        UnloadCore();
        State = InferenceEngineState.Loading;
        try
        {
            ValidateGguf(model.FilePath);
            EnsureMemory(model.SizeBytes);
            var parameters = CreateModelParams(model.FilePath);
            var stopwatch = Stopwatch.StartNew();
            _weights = await LLamaWeights.LoadFromFileAsync(parameters, cancellationToken).ConfigureAwait(false);
            _params = parameters;
            _loadedPath = model.FilePath;
            LoadedModelId = model.Id;
            LastError = null;
            State = InferenceEngineState.Ready;
            _logger.LogInformation("Loaded model {Model} in {Seconds:0.0}s (GPU layers: {Gpu})", model.Id, stopwatch.Elapsed.TotalSeconds, parameters.GpuLayerCount);
            return _weights;
        }
        catch (OperationCanceledException)
        {
            UnloadCore();
            throw;
        }
        catch (Exception ex)
        {
            UnloadCore();
            LastError = Describe(ex);
            State = InferenceEngineState.Error;
            _logger.LogError(ex, "Failed to load model {Model}", model.Id);
            throw ex is InsufficientMemoryException or ModelUnavailableException ? ex : new InvalidOperationException(LastError, ex);
        }
    }

    private async Task<InstalledModel> ResolveActiveModelAsync(CancellationToken cancellationToken)
    {
        var id = _settings.Current.ActiveModelId;
        if (string.IsNullOrEmpty(id))
        {
            throw new ModelUnavailableException("No AI model is selected. Download a model in AI Model Manager.");
        }
        var model = await _repository.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (model is null || model.State != ModelInstallState.Ready)
        {
            throw new ModelUnavailableException("The selected AI model is not installed and verified.");
        }

        var file = new FileInfo(model.FilePath);
        if (!file.Exists)
        {
            throw new ModelUnavailableException("The AI model file is missing. Download it again in AI Model Manager.");
        }
        if (file.Length != model.SizeBytes || Math.Abs((file.LastWriteTimeUtc - model.FileLastWriteUtc).TotalSeconds) > 2)
        {
            throw new ModelUnavailableException("The AI model file changed after it was verified. Verify it in AI Model Manager before use.");
        }
        return model;
    }

    private ModelParams CreateModelParams(string path)
    {
        ConfigureNativeLibrary();
        var settings = _settings.Current;
        var threads = settings.InferenceThreads > 0 ? settings.InferenceThreads : Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        return new ModelParams(path)
        {
            ContextSize = ContextSize,
            GpuLayerCount = settings.InferenceDevice == InferenceDevice.GpuWhenAvailable ? settings.GpuLayerCount : 0,
            Threads = threads,
            BatchThreads = threads,
            BatchSize = 512,
        };
    }

    private static InferenceParams CreateInferenceParams(InferenceRequest request) => new()
    {
        MaxTokens = request.MaxTokens,
        AntiPrompts = [ChatMlFormatter.EndOfTurn, "<|endoftext|>"],
        SamplingPipeline = new DefaultSamplingPipeline
        {
            Temperature = request.Temperature,
            TopP = 0.8f,
            TopK = 20,
            RepeatPenalty = 1.05f,
            Grammar = request.Grammar is null ? null : new Grammar(request.Grammar, "root"),
        },
    };

    private void ConfigureNativeLibrary()
    {
        lock (NativeConfigLock)
        {
            if (_nativeConfigured)
            {
                return;
            }
            _nativeConfigured = true;
            if (NativeLibraryConfig.LLama.LibraryHasLoaded)
            {
                return;
            }

            var useGpu = _settings.Current.InferenceDevice == InferenceDevice.GpuWhenAvailable;
            var logger = _logger;
            NativeLibraryConfig.All
                .WithCuda(false)
                .WithVulkan(useGpu)
                .WithAutoFallback(true)
                .WithLogCallback((level, message) =>
                {
                    if (level is LLamaLogLevel.Error or LLamaLogLevel.Warning)
                    {
                        logger.LogDebug("llama.cpp {Level}: {Message}", level, message.TrimEnd());
                    }
                });
        }
    }

    private void EnsureMemory(long modelBytes)
    {
        var required = (long)(modelBytes * 1.05) + (ContextSize * KvBytesPerToken) + ComputeOverheadBytes;
        var available = _metrics.GetMemory().AvailableBytes;
        if (available > 0 && available < required)
        {
            throw new InsufficientMemoryException(
                $"The AI model needs about {Format.Bytes(required)} of free memory, but only {Format.Bytes(available)} is available. Close some applications or choose the smaller model.");
        }
    }

    internal static void ValidateGguf(string path)
    {
        Span<byte> magic = stackalloc byte[4];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Read(magic) != 4 || magic[0] != (byte)'G' || magic[1] != (byte)'G' || magic[2] != (byte)'U' || magic[3] != (byte)'F')
        {
            throw new InvalidDataException("The model file is not a valid GGUF file.");
        }
    }

    private void Touch()
    {
        Interlocked.Exchange(ref _lastUsedTicks, Environment.TickCount64);
        var minutes = Math.Clamp(_settings.Current.ModelUnloadTimeoutMinutes, 1, 120);
        _unloadTimer.Change(TimeSpan.FromMinutes(minutes), Timeout.InfiniteTimeSpan);
    }

    private async Task UnloadIfIdleAsync()
    {
        var minutes = Math.Clamp(_settings.Current.ModelUnloadTimeoutMinutes, 1, 120);
        var idle = TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastUsedTicks));
        if (idle < TimeSpan.FromMinutes(minutes) || _weights is null)
        {
            return;
        }
        if (!await _gate.WaitAsync(0).ConfigureAwait(false))
        {
            Touch();
            return;
        }
        try
        {
            _logger.LogInformation("Unloading model after {Minutes} minutes of inactivity", minutes);
            UnloadCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void UnloadCore()
    {
        if (_weights is null)
        {
            return;
        }
        _weights.Dispose();
        _weights = null;
        _params = null;
        _loadedPath = null;
        LoadedModelId = null;
        State = InferenceEngineState.Unloaded;
    }

    private static string Describe(Exception ex) => ex switch
    {
        InsufficientMemoryException => ex.Message,
        ModelUnavailableException => ex.Message,
        InvalidDataException => ex.Message,
        LLama.Exceptions.LoadWeightsFailedException => "The model file could not be loaded. It may be damaged or incompatible with this version of Vyron.",
        LLama.Exceptions.RuntimeError => "The local AI runtime reported an error: " + ex.Message,
        DllNotFoundException or BadImageFormatException or EntryPointNotFoundException => "The local AI runtime (llama.cpp) could not be loaded on this PC.",
        _ => ex.Message,
    };
}
