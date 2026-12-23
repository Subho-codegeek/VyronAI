using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.AI.Models;

/// <summary>
/// Loads the model manifest shipped with the application. Every entry is validated: HTTPS URL on a
/// trusted host, 64-hex SHA-256, safe file name and positive size. Invalid entries are rejected.
/// </summary>
public sealed partial class ModelCatalog : IModelCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    [GeneratedRegex("^[a-f0-9]{64}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Regex();

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdRegex();

    private readonly Dictionary<string, ModelDescriptor> _byId = new(StringComparer.OrdinalIgnoreCase);

    public ModelCatalog(IAppPaths paths, IPathValidator pathValidator, ILogger<ModelCatalog> logger)
        : this(LoadFile(paths.ManifestPath, logger, out var error), pathValidator, logger, error)
    {
    }

    public ModelCatalog(ModelManifest? manifest, IPathValidator pathValidator, ILogger logger, string? loadError = null)
    {
        var errors = new List<string>();
        if (loadError is not null)
        {
            errors.Add(loadError);
        }

        manifest ??= new ModelManifest();
        var trusted = manifest.TrustedHosts.Select(h => h.Trim().ToLowerInvariant()).Where(h => h.Length > 0).ToHashSet();
        var valid = new List<ModelDescriptor>();
        foreach (var model in manifest.Models)
        {
            var problem = Validate(model, trusted, pathValidator);
            if (problem is not null)
            {
                logger.LogWarning("Rejected model manifest entry {Id}: {Problem}", model.Id, problem);
                errors.Add($"{model.Id}: {problem}");
                continue;
            }
            if (_byId.TryAdd(model.Id, model))
            {
                valid.Add(model);
            }
        }

        Manifest = manifest with { TrustedHosts = trusted.ToList(), Models = valid };
        LoadError = errors.Count == 0 ? null : string.Join(" ", errors);
    }

    public ModelManifest Manifest { get; }

    public string? LoadError { get; }

    public ModelDescriptor? Find(string modelId) => _byId.GetValueOrDefault(modelId);

    internal static string? Validate(ModelDescriptor model, IReadOnlySet<string> trustedHosts, IPathValidator pathValidator)
    {
        if (string.IsNullOrWhiteSpace(model.Id) || !IdRegex().IsMatch(model.Id))
        {
            return "invalid id";
        }
        if (!pathValidator.IsSafeFileName(model.FileName) || !model.FileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            return "file name must be a plain .gguf file name";
        }
        if (!Sha256Regex().IsMatch(model.Sha256 ?? string.Empty))
        {
            return "SHA-256 checksum must be 64 hexadecimal characters";
        }
        if (model.SizeBytes <= 0)
        {
            return "size must be positive";
        }
        if (!Uri.TryCreate(model.DownloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return "download URL must be an absolute HTTPS URL";
        }
        if (!trustedHosts.Contains(uri.Host.ToLowerInvariant()))
        {
            return $"download host {uri.Host} is not in the trusted host list";
        }
        if (!string.Equals(model.Format, "GGUF", StringComparison.OrdinalIgnoreCase))
        {
            return "only GGUF models are supported";
        }
        return null;
    }

    private static ModelManifest? LoadFile(string path, ILogger logger, out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(path))
            {
                error = "The model manifest file is missing.";
                logger.LogError("Model manifest not found at {Path}", path);
                return null;
            }
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<ModelManifest>(stream, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Model manifest could not be read");
            error = "The model manifest could not be read: " + ex.Message;
            return null;
        }
    }
}
