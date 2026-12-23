using Microsoft.Extensions.Logging;
using Vyron.AI.Prompts;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.AI.Inference;

/// <summary>
/// Classifies processes with the local model in small batches. Output is constrained by a per-batch
/// grammar and then strictly validated; anything invalid is discarded and the rule-based result stands.
/// </summary>
public sealed class AiProcessAnalyzer : IAiProcessAnalyzer
{
    internal const int BatchSize = 4;
    private readonly ILocalInferenceEngine _engine;
    private readonly ISettingsService _settings;
    private readonly ILogger<AiProcessAnalyzer> _logger;

    public AiProcessAnalyzer(ILocalInferenceEngine engine, ISettingsService settings, ILogger<AiProcessAnalyzer> logger)
    {
        _engine = engine;
        _settings = settings;
        _logger = logger;
    }

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => _engine.IsModelAvailableAsync(cancellationToken);

    public async Task<AiBatchResult> AnalyzeAsync(IReadOnlyList<ClassifiedProcess> candidates, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        var accepted = new List<AiAssessment>();
        var errors = new List<string>();
        var rejected = 0;
        var modelId = _settings.Current.ActiveModelId ?? string.Empty;
        var now = DateTimeOffset.Now;

        for (var offset = 0; offset < candidates.Count; offset += BatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = candidates.Skip(offset).Take(BatchSize).ToList();
            var expected = batch.Select((c, i) => new ExpectedItem(offset + i, c.Process.Name, Evidence(c))).ToList();
            var request = new InferenceRequest
            {
                SystemPrompt = PromptLibrary.ClassificationSystemPrompt,
                Messages = [new ChatMessage(ChatRole.User, PromptLibrary.BuildClassificationUserMessage(batch, offset, now))],
                Grammar = PromptLibrary.BuildClassificationGrammar(batch.Select((c, i) =>
                    (offset + i, c.Process.Name, (double?)Math.Round(c.Process.CpuPercent, 1), (long?)Math.Round(c.Process.WorkingSetMb))).ToList()),
                MaxTokens = 190 * batch.Count + 32,
                Temperature = 0.2f,
                Timeout = TimeSpan.FromMinutes(4),
            };

            string raw;
            try
            {
                raw = await _engine.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add("Local AI analysis timed out; remaining processes use rule-based results.");
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "AI inference failed for batch starting at {Offset}", offset);
                errors.Add(ex is InsufficientMemoryException or ModelUnavailableException ? ex.Message : "Local AI analysis failed: " + ex.Message);
                break;
            }

            var parsed = AiResponseParser.Parse(raw, expected, _engine.LoadedModelId ?? modelId);
            if (parsed.RootError is not null)
            {
                rejected += expected.Count;
                _logger.LogWarning("Rejected AI batch: {Error}", parsed.RootError);
            }
            else
            {
                rejected += parsed.Rejections.Count(r => !r.StartsWith("No valid result", StringComparison.Ordinal));
                foreach (var rejection in parsed.Rejections)
                {
                    _logger.LogInformation("Rejected AI item: {Reason}", rejection);
                }
                accepted.AddRange(parsed.Accepted);
            }

            progress?.Report(Math.Min(candidates.Count, offset + batch.Count));
        }

        return new AiBatchResult(accepted, rejected, errors, _engine.LoadedModelId ?? modelId);
    }

    private static List<string> Evidence(ClassifiedProcess c) =>
    [
        .. new[]
        {
            c.Process.Name, c.Process.Publisher, c.Process.Description, c.Process.ProductName,
            c.Safety.KnownApplication?.DisplayName, c.Safety.KnownApplication?.Purpose, Vyron.Core.Utilities.Format.AnonymizePath(c.Process.ExecutablePath),
        }.OfType<string>(),
    ];
}
