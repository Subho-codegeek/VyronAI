namespace Vyron.Core.Models;

public enum ProcessClassification
{
    SafeToReview = 0,
    RequiresAttention = 1,
    Protected = 2,
}

public enum RiskLevel
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3,
}

public enum RecommendedAction
{
    Keep,
    Monitor,
    Investigate,
    ReviewTermination,
}

public enum RecommendationSource
{
    SafetyRules,
    KnowledgeBase,
    Heuristics,
    LocalAi,
}

public enum ApplicationKind
{
    WindowsCore,
    WindowsComponent,
    Security,
    ServiceHost,
    ActiveApplication,
    BackgroundApplication,
    Updater,
    GameLauncher,
    CloudSync,
    Communication,
    HardwareUtility,
    MediaPlayer,
    DeveloperTool,
    Unknown,
}

/// <summary>Output of the safety policy. Computed deterministically and never influenced by the AI.</summary>
public sealed record SafetyAssessment
{
    public bool IsProtected { get; init; }
    public IReadOnlyList<string> ProtectionReasons { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> ActiveWorkSignals { get; init; } = [];
    public bool IsTerminationEligible { get; init; }
    public string? IneligibilityReason { get; init; }
    public bool IsSuspicious { get; init; }
    public bool IsUserExcluded { get; init; }
    public bool IsIdentityKnown { get; init; }
    public ApplicationKind Kind { get; init; } = ApplicationKind.Unknown;
    public KnownApplication? KnownApplication { get; init; }
    public bool KnownApplicationVerified { get; init; }

    public bool HasActiveWork => ActiveWorkSignals.Count > 0;
}

/// <summary>A validated AI assessment for one process. Advisory only.</summary>
public sealed record AiAssessment
{
    public required int Id { get; init; }
    public required string ProcessName { get; init; }
    public required ProcessClassification Classification { get; init; }
    public required double Confidence { get; init; }
    public required string Purpose { get; init; }
    public required string Reason { get; init; }
    public double ReportedCpuPercent { get; init; }
    public double ReportedMemoryMb { get; init; }
    public required RecommendedAction RecommendedAction { get; init; }
    public required RiskLevel RiskLevel { get; init; }
    public string ModelId { get; init; } = string.Empty;
}

public sealed record ProcessRecommendation
{
    public required ProcessIdentity Identity { get; init; }
    public required string ProcessName { get; init; }
    public required ProcessClassification Classification { get; init; }
    public required RiskLevel Risk { get; init; }
    public required RecommendedAction Action { get; init; }
    public double Confidence { get; init; }
    public required string Purpose { get; init; }
    public required string Reason { get; init; }
    public ApplicationKind Kind { get; init; } = ApplicationKind.Unknown;
    public RecommendationSource Source { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> ProtectionReasons { get; init; } = [];
    public bool RequiresUserConfirmation { get; init; } = true;
    public bool IsTerminationEligible { get; init; }
    public string? IneligibilityReason { get; init; }
    public bool IsPurposeKnown { get; init; }
    public AiAssessment? Ai { get; init; }
    public string? AiOverrideReason { get; init; }
    public bool IsUserExcluded { get; init; }
}

public sealed record ClassifiedProcess(ProcessInfo Process, SafetyAssessment Safety, ProcessRecommendation Recommendation);

public sealed class AnalysisResult
{
    public required DateTimeOffset Timestamp { get; init; }
    public required ProcessScanResult Scan { get; init; }
    public required IReadOnlyList<ClassifiedProcess> Processes { get; init; }
    public bool AiUsed { get; init; }
    public string? AiModelId { get; init; }
    public string? AiStatusMessage { get; init; }
    public int AiAssessedCount { get; init; }
    public int AiRejectedCount { get; init; }
    public TimeSpan Duration { get; init; }

    public int SafeToReviewCount => Processes.Count(p => p.Recommendation.Classification == ProcessClassification.SafeToReview && !p.Recommendation.IsUserExcluded);
    public int RequiresAttentionCount => Processes.Count(p => p.Recommendation.Classification == ProcessClassification.RequiresAttention);
    public int ProtectedCount => Processes.Count(p => p.Recommendation.Classification == ProcessClassification.Protected);
}

public sealed record KnownApplication(
    string Id,
    string DisplayName,
    ApplicationKind Kind,
    string Purpose,
    IReadOnlyList<string> ExecutableNames,
    IReadOnlyList<string> PublisherHints,
    ProcessClassification IdleClassification,
    RiskLevel IdleRisk,
    string IdleAdvice,
    bool ProtectWhenActive = false,
    bool AllowAutomation = false);
