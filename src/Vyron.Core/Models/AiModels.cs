using System.Text.Json.Serialization;

namespace Vyron.Core.Models;

public sealed record ModelManifest
{
    public int SchemaVersion { get; init; } = 1;
    public IReadOnlyList<string> TrustedHosts { get; init; } = [];
    public IReadOnlyList<ModelDescriptor> Models { get; init; } = [];
}

public sealed record ModelDescriptor
{
    public required string Id { get; init; }
    public required string Family { get; init; }
    public required string DisplayName { get; init; }
    public required string Version { get; init; }
    public string Parameters { get; init; } = string.Empty;
    public required string FileName { get; init; }
    public required long SizeBytes { get; init; }
    public required string DownloadUrl { get; init; }
    public required string Sha256 { get; init; }
    public string Format { get; init; } = "GGUF";
    public string Quantization { get; init; } = string.Empty;
    public long MinimumMemoryBytes { get; init; }
    public long RecommendedMemoryBytes { get; init; }
    public int ContextLength { get; init; } = 3072;
    public string License { get; init; } = string.Empty;
    public string LicenseUrl { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string SourceUrl { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool Recommended { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelInstallState
{
    NotInstalled,
    Downloading,
    Paused,
    Verifying,
    Installed,
    Ready,
    Failed,
    Corrupt,
}

public sealed record InstalledModel
{
    public required string Id { get; init; }
    public required string Version { get; init; }
    public required string FilePath { get; init; }
    public required string Sha256 { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset InstalledAt { get; init; }
    public DateTimeOffset? LastVerifiedAt { get; init; }
    public DateTime FileLastWriteUtc { get; init; }
    public ModelInstallState State { get; init; }
    public bool HealthCheckPassed { get; init; }
    public string? LastError { get; init; }
}

public enum ModelDownloadStage
{
    Preparing,
    Downloading,
    Verifying,
    HealthCheck,
    Completed,
    Failed,
    Cancelled,
}

public sealed record ModelDownloadProgress(
    string ModelId,
    ModelDownloadStage Stage,
    long BytesDownloaded,
    long TotalBytes,
    double BytesPerSecond,
    TimeSpan? EstimatedRemaining,
    string? Message = null)
{
    public double Fraction => TotalBytes <= 0 ? 0 : Math.Clamp((double)BytesDownloaded / TotalBytes, 0, 1);
}

public enum ModelCompatibility
{
    Recommended,
    Supported,
    NotRecommended,
    Insufficient,
}

public sealed record ModelStatus(
    ModelDescriptor Descriptor,
    InstalledModel? Installed,
    ModelCompatibility Compatibility,
    string CompatibilityMessage,
    bool IsActive,
    bool UpdateAvailable,
    ModelDescriptor? UpdateDescriptor);

public enum InferenceEngineState
{
    NoModel,
    Unloaded,
    Loading,
    Ready,
    Busy,
    Error,
}

public sealed record ChatMessage(ChatRole Role, string Content);

public enum ChatRole
{
    System,
    User,
    Assistant,
}

public sealed record InferenceRequest
{
    public required string SystemPrompt { get; init; }
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public int MaxTokens { get; init; } = 512;
    public float Temperature { get; init; } = 0.3f;
    /// <summary>Optional GBNF grammar constraining output.</summary>
    public string? Grammar { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(3);
}
