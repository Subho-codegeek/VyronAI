using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.AI.Models;

public sealed class ModelIntegrityException(string message) : Exception(message);

/// <summary>
/// Owns the model lifecycle: download, SHA-256 verification, health check, activation, update and removal.
/// A model is only marked Ready after its checksum matches the manifest and it passes a health check.
/// </summary>
public sealed class ModelManager : IModelManager
{
    private const long DiskSafetyMarginBytes = 200L * 1024 * 1024;

    private readonly IModelCatalog _catalog;
    private readonly IModelRepository _repository;
    private readonly IModelDownloader _downloader;
    private readonly IFileHasher _hasher;
    private readonly ILocalInferenceEngine _engine;
    private readonly ISettingsService _settings;
    private readonly ISystemMetricsProvider _metrics;
    private readonly IPathValidator _paths;
    private readonly ILogger<ModelManager> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public ModelManager(
        IModelCatalog catalog,
        IModelRepository repository,
        IModelDownloader downloader,
        IFileHasher hasher,
        ILocalInferenceEngine engine,
        ISettingsService settings,
        ISystemMetricsProvider metrics,
        IAppPaths appPaths,
        IPathValidator paths,
        ILogger<ModelManager> logger)
    {
        _catalog = catalog;
        _repository = repository;
        _downloader = downloader;
        _hasher = hasher;
        _engine = engine;
        _settings = settings;
        _metrics = metrics;
        _paths = paths;
        _logger = logger;
        ModelsDirectory = appPaths.ModelsDirectory;
    }

    public event EventHandler? ModelsChanged;

    public string ModelsDirectory { get; }

    public async Task<IReadOnlyList<ModelStatus>> GetModelStatusesAsync(CancellationToken cancellationToken)
    {
        var installed = (await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var activeId = _settings.Current.ActiveModelId;
        var statuses = new List<ModelStatus>();

        foreach (var descriptor in _catalog.Manifest.Models)
        {
            installed.TryGetValue(descriptor.Id, out var model);
            model = Reconcile(model);
            var compatibility = EvaluateCompatibility(descriptor, out var message);
            var update = model is null ? null : FindUpdate(descriptor);
            statuses.Add(new ModelStatus(descriptor, model, compatibility, message,
                IsActive: model?.State == ModelInstallState.Ready && string.Equals(activeId, descriptor.Id, StringComparison.OrdinalIgnoreCase),
                UpdateAvailable: update is not null && !installed.ContainsKey(update.Id),
                UpdateDescriptor: update));
        }

        // Installed models that are no longer in the manifest remain visible so they can be removed.
        foreach (var orphan in installed.Values.Where(m => _catalog.Find(m.Id) is null))
        {
            var descriptor = new ModelDescriptor
            {
                Id = orphan.Id,
                Family = orphan.Id,
                DisplayName = orphan.Id + " (no longer listed)",
                Version = orphan.Version,
                FileName = Path.GetFileName(orphan.FilePath),
                SizeBytes = orphan.SizeBytes,
                DownloadUrl = string.Empty,
                Sha256 = orphan.Sha256,
            };
            statuses.Add(new ModelStatus(descriptor, Reconcile(orphan), ModelCompatibility.Supported, "This model is no longer in the manifest.",
                string.Equals(activeId, orphan.Id, StringComparison.OrdinalIgnoreCase), false, null));
        }

        return statuses;
    }

    public async Task<InstalledModel?> GetActiveModelAsync(CancellationToken cancellationToken)
    {
        var id = _settings.Current.ActiveModelId;
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }
        var model = Reconcile(await _repository.GetAsync(id, cancellationToken).ConfigureAwait(false));
        return model?.State == ModelInstallState.Ready ? model : null;
    }

    public ModelCompatibility EvaluateCompatibility(ModelDescriptor descriptor, out string message)
    {
        var total = _metrics.GetMemory().TotalBytes;
        var totalGb = total / 1024d / 1024d / 1024d;
        var recommended = descriptor.RecommendedMemoryBytes > 0 ? descriptor.RecommendedMemoryBytes : descriptor.MinimumMemoryBytes;
        if (total <= 0 || descriptor.MinimumMemoryBytes <= 0)
        {
            message = "Compatibility could not be determined.";
            return ModelCompatibility.Supported;
        }
        if (total >= recommended)
        {
            message = $"Runs well on this PC ({totalGb:0.#} GB RAM).";
            return ModelCompatibility.Recommended;
        }
        if (total >= descriptor.MinimumMemoryBytes)
        {
            message = $"Supported, but {Format.Bytes(recommended)} RAM is recommended (this PC has {totalGb:0.#} GB).";
            return ModelCompatibility.Supported;
        }
        if (total >= descriptor.MinimumMemoryBytes * 3 / 4)
        {
            message = $"Not recommended: needs {Format.Bytes(descriptor.MinimumMemoryBytes)} RAM (this PC has {totalGb:0.#} GB).";
            return ModelCompatibility.NotRecommended;
        }
        message = $"This PC does not have enough memory ({totalGb:0.#} GB) for this model.";
        return ModelCompatibility.Insufficient;
    }

    public async Task<InstalledModel> DownloadAndInstallAsync(string modelId, IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var descriptor = _catalog.Find(modelId) ?? throw new InvalidOperationException($"Model '{modelId}' is not in the manifest.");
        var gate = _locks.GetOrAdd(descriptor.Id, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("This model is already being downloaded.");
        }

        try
        {
            var (directory, finalPath, partialPath) = ResolvePaths(descriptor);
            Directory.CreateDirectory(directory);
            await AdoptManuallyCopiedFileAsync(descriptor, finalPath, partialPath, cancellationToken).ConfigureAwait(false);
            progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Preparing, 0, descriptor.SizeBytes, 0, null, "Preparing download"));

            EnsureDiskSpace(directory, descriptor, partialPath);
            await SaveStateAsync(descriptor, finalPath, ModelInstallState.Downloading, null, cancellationToken).ConfigureAwait(false);

            try
            {
                await _downloader.DownloadAsync(descriptor, partialPath, _catalog.Manifest.TrustedHosts, progress, cancellationToken).ConfigureAwait(false);

                progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Verifying, descriptor.SizeBytes, descriptor.SizeBytes, 0, null, "Verifying SHA-256 checksum"));
                await SaveStateAsync(descriptor, finalPath, ModelInstallState.Verifying, null, cancellationToken).ConfigureAwait(false);
                var hashProgress = progress is null ? null : new InlineProgress<double>(f =>
                    progress.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Verifying, (long)(descriptor.SizeBytes * f), descriptor.SizeBytes, 0, null, "Verifying SHA-256 checksum")));
                var hash = await _hasher.ComputeSha256Async(partialPath, hashProgress, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(hash, descriptor.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(partialPath);
                    await SaveStateAsync(descriptor, finalPath, ModelInstallState.Corrupt, "Checksum mismatch: the downloaded file was deleted.", cancellationToken).ConfigureAwait(false);
                    _logger.LogError("Model {Id} failed SHA-256 verification (expected {Expected}, got {Actual})", descriptor.Id, descriptor.Sha256, hash);
                    throw new ModelIntegrityException("The downloaded model failed SHA-256 verification and was deleted. Please try again.");
                }

                File.Move(partialPath, finalPath, overwrite: true);
                var file = new FileInfo(finalPath);
                var installed = new InstalledModel
                {
                    Id = descriptor.Id,
                    Version = descriptor.Version,
                    FilePath = finalPath,
                    Sha256 = hash,
                    SizeBytes = file.Length,
                    InstalledAt = DateTimeOffset.Now,
                    LastVerifiedAt = DateTimeOffset.Now,
                    FileLastWriteUtc = file.LastWriteTimeUtc,
                    State = ModelInstallState.Installed,
                };
                await _repository.UpsertAsync(installed, cancellationToken).ConfigureAwait(false);

                progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.HealthCheck, descriptor.SizeBytes, descriptor.SizeBytes, 0, null, "Initializing the local AI engine"));
                var healthy = await _engine.HealthCheckAsync(finalPath, cancellationToken).ConfigureAwait(false);
                if (!healthy)
                {
                    var error = _engine.LastError ?? "The model failed its health check.";
                    await _repository.UpsertAsync(installed with { State = ModelInstallState.Failed, LastError = error }, cancellationToken).ConfigureAwait(false);
                    throw new InvalidOperationException("The model was downloaded and verified, but could not be initialized: " + error);
                }

                installed = installed with { State = ModelInstallState.Ready, HealthCheckPassed = true, LastError = null };
                await _repository.UpsertAsync(installed, cancellationToken).ConfigureAwait(false);

                if (await GetActiveModelAsync(cancellationToken).ConfigureAwait(false) is null)
                {
                    await _settings.UpdateAsync(s => s with { ActiveModelId = descriptor.Id }, cancellationToken).ConfigureAwait(false);
                }

                progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Completed, descriptor.SizeBytes, descriptor.SizeBytes, 0, TimeSpan.Zero, "Model ready"));
                _logger.LogInformation("Model {Id} {Version} installed and ready", descriptor.Id, descriptor.Version);
                ModelsChanged?.Invoke(this, EventArgs.Empty);
                return installed;
            }
            catch (OperationCanceledException)
            {
                await SaveStateAsync(descriptor, finalPath, ModelInstallState.Paused, "Download paused. It will resume where it stopped.", CancellationToken.None).ConfigureAwait(false);
                progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Cancelled, 0, descriptor.SizeBytes, 0, null, "Download paused"));
                ModelsChanged?.Invoke(this, EventArgs.Empty);
                throw;
            }
            catch (Exception ex) when (ex is not ModelIntegrityException)
            {
                var current = await _repository.GetAsync(descriptor.Id, CancellationToken.None).ConfigureAwait(false);
                if (current?.State is not ModelInstallState.Failed)
                {
                    await SaveStateAsync(descriptor, finalPath, ModelInstallState.Failed, ex.Message, CancellationToken.None).ConfigureAwait(false);
                }
                progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Failed, 0, descriptor.SizeBytes, 0, null, ex.Message));
                ModelsChanged?.Invoke(this, EventArgs.Empty);
                throw;
            }
            catch (ModelIntegrityException ex)
            {
                progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Failed, 0, descriptor.SizeBytes, 0, null, ex.Message));
                ModelsChanged?.Invoke(this, EventArgs.Empty);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SetActiveModelAsync(string modelId, CancellationToken cancellationToken)
    {
        var model = Reconcile(await _repository.GetAsync(modelId, cancellationToken).ConfigureAwait(false));
        if (model?.State != ModelInstallState.Ready)
        {
            throw new InvalidOperationException("Only installed, verified models can be activated.");
        }
        await _engine.UnloadAsync().ConfigureAwait(false);
        await _settings.UpdateAsync(s => s with { ActiveModelId = model.Id }, cancellationToken).ConfigureAwait(false);
        ModelsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RemoveModelAsync(string modelId, CancellationToken cancellationToken)
    {
        var model = await _repository.GetAsync(modelId, cancellationToken).ConfigureAwait(false);
        if (string.Equals(_settings.Current.ActiveModelId, modelId, StringComparison.OrdinalIgnoreCase) || _engine.LoadedModelId == modelId)
        {
            await _engine.UnloadAsync().ConfigureAwait(false);
        }

        var directory = Path.Combine(ModelsDirectory, modelId);
        if (_paths.IsSafeFileName(modelId) && _paths.IsWithinDirectory(directory, ModelsDirectory) && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
        else if (model is not null && _paths.IsWithinDirectory(model.FilePath, ModelsDirectory))
        {
            TryDelete(model.FilePath);
            TryDelete(model.FilePath + ".partial");
        }

        await _repository.DeleteAsync(modelId, cancellationToken).ConfigureAwait(false);

        if (string.Equals(_settings.Current.ActiveModelId, modelId, StringComparison.OrdinalIgnoreCase))
        {
            var replacement = (await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false))
                .Select(Reconcile)
                .FirstOrDefault(m => m?.State == ModelInstallState.Ready);
            await _settings.UpdateAsync(s => s with { ActiveModelId = replacement?.Id }, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Model {Id} removed", modelId);
        ModelsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> VerifyModelAsync(string modelId, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var model = await _repository.GetAsync(modelId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The model is not installed.");
        var expected = _catalog.Find(modelId)?.Sha256 ?? model.Sha256;

        if (!File.Exists(model.FilePath))
        {
            await _repository.UpsertAsync(model with { State = ModelInstallState.Corrupt, LastError = "The model file is missing." }, cancellationToken).ConfigureAwait(false);
            ModelsChanged?.Invoke(this, EventArgs.Empty);
            return false;
        }

        var hash = await _hasher.ComputeSha256Async(model.FilePath, progress, cancellationToken).ConfigureAwait(false);
        var ok = string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase);
        var file = new FileInfo(model.FilePath);
        if (!ok && _engine.LoadedModelId == modelId)
        {
            await _engine.UnloadAsync().ConfigureAwait(false);
        }

        await _repository.UpsertAsync(model with
        {
            State = ok ? (model.HealthCheckPassed ? ModelInstallState.Ready : ModelInstallState.Installed) : ModelInstallState.Corrupt,
            LastVerifiedAt = DateTimeOffset.Now,
            FileLastWriteUtc = ok ? file.LastWriteTimeUtc : model.FileLastWriteUtc,
            SizeBytes = file.Length,
            LastError = ok ? null : "Checksum mismatch: the model file is damaged or was modified. Remove and download it again.",
        }, cancellationToken).ConfigureAwait(false);

        ModelsChanged?.Invoke(this, EventArgs.Empty);
        return ok;
    }

    private ModelDescriptor? FindUpdate(ModelDescriptor descriptor) => _catalog.Manifest.Models
        .Where(m => !string.Equals(m.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(m.Family, descriptor.Family, StringComparison.OrdinalIgnoreCase)
            && string.Equals(m.Quantization, descriptor.Quantization, StringComparison.OrdinalIgnoreCase)
            && CompareVersions(m.Version, descriptor.Version) > 0)
        .OrderByDescending(m => m.Version, Comparer<string>.Create(CompareVersions))
        .FirstOrDefault();

    internal static int CompareVersions(string a, string b) =>
        Version.TryParse(a, out var va) && Version.TryParse(b, out var vb)
            ? va.CompareTo(vb)
            : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reflects on-disk reality: a "ready" model whose file vanished or changed is not ready.</summary>
    private static InstalledModel? Reconcile(InstalledModel? model)
    {
        if (model is null || model.State is not (ModelInstallState.Ready or ModelInstallState.Installed))
        {
            return model;
        }
        try
        {
            var file = new FileInfo(model.FilePath);
            if (!file.Exists)
            {
                return model with { State = ModelInstallState.Corrupt, LastError = "The model file is missing." };
            }
            if (file.Length != model.SizeBytes || Math.Abs((file.LastWriteTimeUtc - model.FileLastWriteUtc).TotalSeconds) > 2)
            {
                return model with { State = ModelInstallState.Corrupt, LastError = "The model file changed after it was verified. Verify it again before use." };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return model with { State = ModelInstallState.Corrupt, LastError = ex.Message };
        }
        return model;
    }

    private (string Directory, string FinalPath, string PartialPath) ResolvePaths(ModelDescriptor descriptor)
    {
        if (!_paths.IsSafeFileName(descriptor.Id) || !_paths.IsSafeFileName(descriptor.FileName))
        {
            throw new InvalidOperationException("The model manifest entry contains an unsafe identifier or file name.");
        }
        var directory = Path.Combine(ModelsDirectory, descriptor.Id);
        var finalPath = Path.Combine(directory, descriptor.FileName);
        if (!_paths.IsWithinDirectory(finalPath, ModelsDirectory))
        {
            throw new InvalidOperationException("The model path escapes the models directory.");
        }
        return (directory, finalPath, finalPath + ".partial");
    }

    // A full-size file copied in by the user (offline install) goes through the same SHA-256 and health check as a download.
    private async Task AdoptManuallyCopiedFileAsync(ModelDescriptor descriptor, string finalPath, string partialPath, CancellationToken cancellationToken)
    {
        if (File.Exists(partialPath) || !File.Exists(finalPath) || new FileInfo(finalPath).Length != descriptor.SizeBytes)
        {
            return;
        }
        var record = await _repository.GetAsync(descriptor.Id, cancellationToken).ConfigureAwait(false);
        if (record?.State is ModelInstallState.Ready or ModelInstallState.Installed)
        {
            return;
        }
        File.Move(finalPath, partialPath);
        _logger.LogInformation("Found a manually copied file for model {Id}; verifying it instead of downloading", descriptor.Id);
    }

    private static void EnsureDiskSpace(string directory, ModelDescriptor descriptor, string partialPath)
    {
        var existing = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
        var remaining = Math.Max(0, descriptor.SizeBytes - existing);
        var root = Path.GetPathRoot(Path.GetFullPath(directory));
        if (string.IsNullOrEmpty(root))
        {
            return;
        }
        var drive = new DriveInfo(root);
        if (drive.IsReady && drive.AvailableFreeSpace < remaining + DiskSafetyMarginBytes)
        {
            throw new IOException($"Not enough free disk space. The model needs {Format.Bytes(remaining + DiskSafetyMarginBytes)}, but only {Format.Bytes(drive.AvailableFreeSpace)} is available on {root}.");
        }
    }

    private async Task SaveStateAsync(ModelDescriptor descriptor, string finalPath, ModelInstallState state, string? error, CancellationToken cancellationToken)
    {
        var existing = await _repository.GetAsync(descriptor.Id, cancellationToken).ConfigureAwait(false);
        await _repository.UpsertAsync(new InstalledModel
        {
            Id = descriptor.Id,
            Version = descriptor.Version,
            FilePath = finalPath,
            Sha256 = descriptor.Sha256,
            SizeBytes = descriptor.SizeBytes,
            InstalledAt = existing?.InstalledAt ?? DateTimeOffset.Now,
            LastVerifiedAt = existing?.LastVerifiedAt,
            FileLastWriteUtc = existing?.FileLastWriteUtc ?? DateTime.MinValue,
            State = state,
            HealthCheckPassed = false,
            LastError = error,
        }, cancellationToken).ConfigureAwait(false);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
