using Vyron.Core.Models;

namespace Vyron.Core.Abstractions;

public interface IModelCatalog
{
    ModelManifest Manifest { get; }
    ModelDescriptor? Find(string modelId);
    string? LoadError { get; }
}

public interface IModelManager
{
    event EventHandler? ModelsChanged;
    Task<IReadOnlyList<ModelStatus>> GetModelStatusesAsync(CancellationToken cancellationToken);
    Task<InstalledModel?> GetActiveModelAsync(CancellationToken cancellationToken);
    Task<InstalledModel> DownloadAndInstallAsync(string modelId, IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken);
    Task SetActiveModelAsync(string modelId, CancellationToken cancellationToken);
    Task RemoveModelAsync(string modelId, CancellationToken cancellationToken);
    Task<bool> VerifyModelAsync(string modelId, IProgress<double>? progress, CancellationToken cancellationToken);
    ModelCompatibility EvaluateCompatibility(ModelDescriptor descriptor, out string message);
    string ModelsDirectory { get; }
}

public interface IModelDownloader
{
    Task DownloadAsync(ModelDescriptor descriptor, string partialFilePath, IReadOnlyList<string> trustedHosts,
        IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken);
}

public interface IFileHasher
{
    Task<string> ComputeSha256Async(string filePath, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>Local llama.cpp inference. Lazily loads the active model and unloads after inactivity.</summary>
public interface ILocalInferenceEngine : IAsyncDisposable
{
    InferenceEngineState State { get; }
    string? LoadedModelId { get; }
    string? LastError { get; }
    event EventHandler? StateChanged;
    Task<bool> IsModelAvailableAsync(CancellationToken cancellationToken);
    Task<string> CompleteAsync(InferenceRequest request, CancellationToken cancellationToken);
    IAsyncEnumerable<string> StreamAsync(InferenceRequest request, CancellationToken cancellationToken);
    Task UnloadAsync();
    Task<bool> HealthCheckAsync(string modelPath, CancellationToken cancellationToken);
}

public sealed record AiBatchResult(
    IReadOnlyList<AiAssessment> Assessments,
    int RejectedCount,
    IReadOnlyList<string> Errors,
    string? ModelId);

public interface IAiProcessAnalyzer
{
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);
    Task<AiBatchResult> AnalyzeAsync(IReadOnlyList<ClassifiedProcess> candidates, IProgress<int>? progress, CancellationToken cancellationToken);
}

public interface IAssistantService
{
    Task<bool> IsAiAvailableAsync(CancellationToken cancellationToken);
    IAsyncEnumerable<string> AskAsync(string question, IReadOnlyList<ChatMessage> history, CancellationToken cancellationToken);
}
