using Vyron.Core.Models;

namespace Vyron.Core.Abstractions;

public sealed record SafetyContext
{
    public required int CurrentProcessId { get; init; }
    public required int CurrentSessionId { get; init; }
    public required bool IsElevated { get; init; }
    public IReadOnlyList<ApplicationRule> UserRules { get; init; } = [];
    public double ActiveCpuThresholdPercent { get; init; } = 2.0;
    public double ActiveIoThresholdBytesPerSec { get; init; } = 256 * 1024;
    public double SyncIoThresholdBytesPerSec { get; init; } = 32 * 1024;
}

/// <summary>Deterministic protection policy. The AI cannot influence its output.</summary>
public interface ISafetyPolicy
{
    SafetyAssessment Evaluate(ProcessInfo process, SafetyContext context);
}

public interface IKnowledgeBase
{
    IReadOnlyList<KnownApplication> Applications { get; }
    /// <summary>Finds a known application; <paramref name="verified"/> is true only when the publisher also matches.</summary>
    KnownApplication? Find(string processName, string? publisher, out bool verified);
    KnownApplication? FindById(string id);
}

public interface IRuleBasedClassifier
{
    ProcessRecommendation Classify(ProcessInfo process, SafetyAssessment safety, double highCpuPercent, double highMemoryMb);
}

/// <summary>Independently validates AI suggestions against safety rules and evidence.</summary>
public interface IRecommendationValidator
{
    ProcessRecommendation Merge(ProcessRecommendation ruleRecommendation, AiAssessment ai, ProcessInfo process, SafetyAssessment safety);
}

/// <summary>Pre-execution validation for process termination (step 1-7 of the termination workflow).</summary>
public interface ITerminationGuard
{
    GuardDecision Validate(TerminationRequest request, ProcessInfo? current, SafetyAssessment? currentSafety, AutomationSettings automation);
}

public interface IPathValidator
{
    bool IsSafeFileName(string fileName);
    bool IsWithinDirectory(string candidatePath, string directory);
    string? NormalizeExecutablePath(string? path);
}
