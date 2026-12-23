using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Vyron.AI.Assistant;
using Vyron.AI.Inference;
using Vyron.Core.Knowledge;
using Vyron.Core.Models;
using Vyron.Core.Rules;
using Vyron.Core.Services;
using Vyron.Security;
using Vyron.Tests.TestSupport;
using static Vyron.Tests.TestSupport.Fixtures;

namespace Vyron.Tests.Integration;

/// <summary>
/// Runs the real llama.cpp engine against an installed Qwen3 GGUF model. Skipped when no model is
/// available. Set VYRON_TEST_MODEL to a .gguf path, or install a model with Vyron first.
/// Set VYRON_TEST_GPU=1 to run on Vulkan (the backend is chosen once per process).
/// </summary>
public sealed class LocalAiIntegrationTests
{
    internal static readonly bool UseGpu = Environment.GetEnvironmentVariable("VYRON_TEST_GPU") == "1";

    internal static void Trace(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        if (Environment.GetEnvironmentVariable("VYRON_TEST_TRACE") is { Length: > 0 } path)
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    internal static string? FindModel()
    {
        var configured = Environment.GetEnvironmentVariable("VYRON_TEST_MODEL");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }
        var models = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vyron", "models");
        return Directory.Exists(models)
            ? Directory.EnumerateFiles(models, "*.gguf", SearchOption.AllDirectories).OrderBy(f => new FileInfo(f).Length).FirstOrDefault()
            : null;
    }

    internal static async Task<(LlamaInferenceEngine Engine, InMemorySettingsService Settings)> CreateEngineAsync(string modelPath)
    {
        var file = new FileInfo(modelPath);
        var repository = new InMemoryModelRepository();
        await repository.UpsertAsync(new InstalledModel
        {
            Id = "test-model",
            Version = "1",
            FilePath = modelPath,
            Sha256 = "n/a",
            SizeBytes = file.Length,
            FileLastWriteUtc = file.LastWriteTimeUtc,
            State = ModelInstallState.Ready,
            HealthCheckPassed = true,
        }, CancellationToken.None);
        var settings = new InMemorySettingsService(new AppSettings
        {
            ActiveModelId = "test-model",
            ModelUnloadTimeoutMinutes = 1,
            InferenceDevice = UseGpu ? InferenceDevice.GpuWhenAvailable : InferenceDevice.Cpu,
        });
        var metrics = new Vyron.SystemMonitor.SystemMetricsProvider(NullLogger<Vyron.SystemMonitor.SystemMetricsProvider>.Instance);
        return (new LlamaInferenceEngine(repository, settings, metrics, NullLogger<LlamaInferenceEngine>.Instance), settings);
    }

    internal static ClassifiedProcess Classified(ProcessInfo p)
    {
        var safety = new SafetyPolicy(new KnowledgeBase()).Evaluate(p, Context());
        return new ClassifiedProcess(p, safety, new RuleBasedClassifier().Classify(p, safety, 15, 800));
    }

    [Fact]
    public async Task Model_passes_health_check_and_rejects_non_gguf_files()
    {
        var model = FindModel();
        Assert.SkipWhen(model is null, "No GGUF model installed.");
        var (engine, _) = await CreateEngineAsync(model!);
        await using (engine)
        {
            Assert.True(await engine.HealthCheckAsync(model!, TestContext.Current.CancellationToken), engine.LastError);

            var fake = Path.Combine(Path.GetTempPath(), $"vyron-fake-{Guid.NewGuid():N}.gguf");
            await File.WriteAllTextAsync(fake, "not a model", TestContext.Current.CancellationToken);
            try
            {
                Assert.False(await engine.HealthCheckAsync(fake, TestContext.Current.CancellationToken));
                Assert.Contains("GGUF", engine.LastError);
            }
            finally
            {
                File.Delete(fake);
            }
        }
    }

    [Fact]
    public async Task Ai_classification_produces_schema_valid_assessments_that_pass_validation()
    {
        var model = FindModel();
        Assert.SkipWhen(model is null, "No GGUF model installed.");
        var (engine, settings) = await CreateEngineAsync(model!);
        await using (engine)
        {
            var analyzer = new AiProcessAnalyzer(engine, settings, NullLogger<AiProcessAnalyzer>.Instance);
            var candidates = new[]
            {
                Classified(Process("steam.exe", ProgramFiles(@"Steam\steam.exe"), pid: 101, signature: Signed("Valve Corp."), description: "Steam", company: "Valve Corporation", workingSetMb: 210)),
                Classified(Process("xqz7tmp.exe", @"C:\Users\Test\AppData\Local\Temp\xqz7tmp.exe", pid: 102, signature: Unsigned, workingSetMb: 35)),
                Classified(Process("AcmeUpdater.exe", ProgramFiles(@"Acme\AcmeUpdater.exe"), pid: 103, signature: Signed("Acme Software Ltd"), description: "Acme Background Update Service", company: "Acme Software Ltd", workingSetMb: 18)),
            };

            var stopwatch = Stopwatch.StartNew();
            var result = await analyzer.AnalyzeAsync(candidates, null, TestContext.Current.CancellationToken);
            stopwatch.Stop();
            Trace($"AI classified {result.Assessments.Count}/3 in {stopwatch.Elapsed.TotalSeconds:0.0}s on {(UseGpu ? "GPU (Vulkan)" : "CPU")}"
                + $" (GPU offload supported: {LLama.Native.NativeApi.llama_supports_gpu_offload()}); rejected {result.RejectedCount}; errors: {string.Join(" | ", result.Errors)}");
            foreach (var a in result.Assessments)
            {
                Trace($"  {a.ProcessName}: {a.Classification} {a.Confidence:0.00} {a.RiskLevel} | {a.Purpose} | {a.Reason}");
            }

            Assert.Empty(result.Errors);
            Assert.True(result.Assessments.Count >= 2, $"Only {result.Assessments.Count} valid assessments.");
            Assert.All(result.Assessments, a =>
            {
                Assert.InRange(a.Confidence, 0, 1);
                Assert.False(string.IsNullOrWhiteSpace(a.Reason));
                Assert.True(AiResponseParser.IsConsistent(a.Classification, a.RecommendedAction));
            });

            // Whatever the model says, the validator keeps the unknown unsigned temp binary out of "safe to review".
            var validator = new RecommendationValidator();
            if (result.Assessments.FirstOrDefault(a => a.Id == 1) is { } unknownAssessment)
            {
                var merged = validator.Merge(candidates[1].Recommendation, unknownAssessment, candidates[1].Process, candidates[1].Safety);
                Assert.NotEqual(ProcessClassification.SafeToReview, merged.Classification);
                Assert.Equal("Unknown", merged.Purpose);
            }
        }
    }

    [Fact]
    public async Task Assistant_answers_from_system_data_and_inference_can_be_cancelled()
    {
        var model = FindModel();
        Assert.SkipWhen(model is null, "No GGUF model installed.");
        var (engine, _) = await CreateEngineAsync(model!);
        await using (engine)
        {
            var state = new SystemStateStore();
            var (scanner, _, _) = RealScanner();
            using (scanner)
            {
                var assistant = new AssistantService(engine, state, scanner, NullLogger<AssistantService>.Instance);
                var text = string.Concat(await assistant.AskAsync("What is consuming the most memory right now?", [], TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken));
                Trace("Assistant: " + text);
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.DoesNotContain("<think>", text);
                Assert.DoesNotContain("<|im_", text);

                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
                var request = new InferenceRequest
                {
                    SystemPrompt = "You are verbose.",
                    Messages = [new ChatMessage(ChatRole.User, "Write a very long essay about operating systems.")],
                    MaxTokens = 2000,
                };
                var stopwatch = Stopwatch.StartNew();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                {
                    await foreach (var _ in engine.StreamAsync(request, cts.Token))
                    {
                    }
                });
                Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), $"Cancellation took {stopwatch.Elapsed}.");
            }
        }
    }

    [Fact]
    public async Task Engine_refuses_a_model_file_modified_after_verification()
    {
        var model = FindModel();
        Assert.SkipWhen(model is null, "No GGUF model installed.");
        var file = new FileInfo(model!);
        var repository = new InMemoryModelRepository();
        await repository.UpsertAsync(new InstalledModel
        {
            Id = "tampered",
            Version = "1",
            FilePath = model!,
            Sha256 = "n/a",
            SizeBytes = file.Length + 1,
            FileLastWriteUtc = file.LastWriteTimeUtc,
            State = ModelInstallState.Ready,
        }, CancellationToken.None);
        var settings = new InMemorySettingsService(new AppSettings { ActiveModelId = "tampered" });
        await using var engine = new LlamaInferenceEngine(repository, settings, new FakeMetrics(), NullLogger<LlamaInferenceEngine>.Instance);

        Assert.False(await engine.IsModelAvailableAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ModelUnavailableException>(() => engine.CompleteAsync(new InferenceRequest { SystemPrompt = "x", Messages = [] }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Engine_refuses_to_load_when_memory_is_low_and_analysis_falls_back_to_rules()
    {
        var model = FindModel();
        Assert.SkipWhen(model is null, "No GGUF model installed.");
        var file = new FileInfo(model!);
        var repository = new InMemoryModelRepository();
        await repository.UpsertAsync(new InstalledModel
        {
            Id = "low-memory",
            Version = "1",
            FilePath = model!,
            Sha256 = "n/a",
            SizeBytes = file.Length,
            FileLastWriteUtc = file.LastWriteTimeUtc,
            State = ModelInstallState.Ready,
            HealthCheckPassed = true,
        }, CancellationToken.None);
        var settings = new InMemorySettingsService(new AppSettings { ActiveModelId = "low-memory" });
        await using var engine = new LlamaInferenceEngine(repository, settings, new FakeMetrics(available: 256L << 20), NullLogger<LlamaInferenceEngine>.Instance);

        var error = await Assert.ThrowsAsync<InsufficientMemoryException>(() =>
            engine.CompleteAsync(new InferenceRequest { SystemPrompt = "x", Messages = [new ChatMessage(ChatRole.User, "hi")] }, TestContext.Current.CancellationToken));
        Assert.Contains("smaller model", error.Message);
        Assert.NotEqual(InferenceEngineState.Ready, engine.State);

        var analyzer = new AiProcessAnalyzer(engine, settings, NullLogger<AiProcessAnalyzer>.Instance);
        var candidate = Classified(Process("steam.exe", ProgramFiles(@"Steam\steam.exe"), pid: 101, signature: Signed("Valve Corp.")));
        var result = await analyzer.AnalyzeAsync([candidate], null, TestContext.Current.CancellationToken);
        Assert.Empty(result.Assessments);
        Assert.Contains(result.Errors, e => e.Contains("free memory"));
    }
}
