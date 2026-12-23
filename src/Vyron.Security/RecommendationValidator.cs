using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Security;

/// <summary>
/// Independently validates AI suggestions. The AI can add explanation, make a recommendation more
/// conservative, or (only when strict evidence conditions hold) promote an item to "safe to review".
/// It can never change a protected, suspicious or user-excluded process, and it can never authorize an action.
/// </summary>
public sealed class RecommendationValidator : IRecommendationValidator
{
    public const double MinimumPromotionConfidence = 0.75;

    public ProcessRecommendation Merge(ProcessRecommendation rule, AiAssessment ai, ProcessInfo process, SafetyAssessment safety)
    {
        if (rule.Classification == ProcessClassification.Protected || safety.IsProtected || safety.IsSuspicious || safety.IsUserExcluded)
        {
            return rule with
            {
                Ai = ai,
                AiOverrideReason = ai.Classification != rule.Classification
                    ? "Deterministic safety rules take precedence over the AI suggestion."
                    : null,
            };
        }

        if (!string.Equals(ai.ProcessName, process.Name, StringComparison.OrdinalIgnoreCase))
        {
            return rule with { AiOverrideReason = "The AI response referred to a different process and was ignored." };
        }

        if (!IsResourceReportConsistent(ai, process))
        {
            return rule with
            {
                Ai = ai,
                AiOverrideReason = "The AI response misreported this process's resource usage, so its suggestion was not used.",
            };
        }

        var hasEvidence = safety.IsIdentityKnown;
        var aiPurposeUsable = hasEvidence && !IsUnknownPurpose(ai.Purpose);
        var purpose = !rule.IsPurposeKnown && aiPurposeUsable ? ai.Purpose : rule.Purpose;
        var purposeKnown = rule.IsPurposeKnown || aiPurposeUsable;

        switch (ai.Classification)
        {
            case ProcessClassification.Protected:
            case ProcessClassification.RequiresAttention:
            {
                var downgraded = rule.Classification == ProcessClassification.SafeToReview;
                var action = ai.Classification == ProcessClassification.Protected
                    ? RecommendedAction.Keep
                    : ai.RecommendedAction is RecommendedAction.Monitor or RecommendedAction.Investigate or RecommendedAction.Keep
                        ? ai.RecommendedAction
                        : RecommendedAction.Monitor;
                return rule with
                {
                    Classification = ProcessClassification.RequiresAttention,
                    Action = downgraded || rule.Classification == ProcessClassification.RequiresAttention ? action : rule.Action,
                    Risk = Max(rule.Risk, ai.RiskLevel),
                    Purpose = purpose,
                    IsPurposeKnown = purposeKnown,
                    Reason = downgraded
                        ? $"Local AI advises caution: {ai.Reason} ({rule.Reason})"
                        : aiPurposeUsable && rule.Source == RecommendationSource.Heuristics ? ai.Reason : rule.Reason,
                    Source = downgraded || (aiPurposeUsable && rule.Source == RecommendationSource.Heuristics) ? RecommendationSource.LocalAi : rule.Source,
                    Ai = ai,
                };
            }

            case ProcessClassification.SafeToReview when rule.Classification == ProcessClassification.SafeToReview:
                return rule with
                {
                    Confidence = Math.Max(rule.Confidence, ai.Confidence),
                    Purpose = purpose,
                    IsPurposeKnown = purposeKnown,
                    Ai = ai,
                };

            case ProcessClassification.SafeToReview:
            {
                var blocker = PromotionBlocker(ai, process, safety, hasEvidence);
                if (blocker is not null)
                {
                    return rule with
                    {
                        Purpose = purpose,
                        IsPurposeKnown = purposeKnown,
                        Ai = ai,
                        AiOverrideReason = "The AI suggested this is safe to close, but " + blocker,
                    };
                }

                return rule with
                {
                    Classification = ProcessClassification.SafeToReview,
                    Action = RecommendedAction.ReviewTermination,
                    Risk = RiskLevel.Medium,
                    Confidence = ai.Confidence,
                    Purpose = purpose,
                    IsPurposeKnown = purposeKnown,
                    Reason = ai.Reason,
                    Source = RecommendationSource.LocalAi,
                    Ai = ai,
                };
            }

            default:
                return rule with { Ai = ai };
        }
    }

    internal static string? PromotionBlocker(AiAssessment ai, ProcessInfo process, SafetyAssessment safety, bool hasEvidence)
    {
        if (!hasEvidence)
        {
            return "Vyron could not verify the publisher and purpose of this process, so it stays under review.";
        }
        if (IsUnknownPurpose(ai.Purpose))
        {
            return "the AI could not identify its purpose.";
        }
        if (safety.HasActiveWork)
        {
            return $"the process is currently active ({string.Join(", ", safety.ActiveWorkSignals)}).";
        }
        if (!safety.IsTerminationEligible)
        {
            return safety.IneligibilityReason ?? "it is not eligible for termination.";
        }
        if (ai.Confidence < MinimumPromotionConfidence)
        {
            return $"the AI's confidence ({ai.Confidence:P0}) is below the required threshold.";
        }
        if (ai.RiskLevel != RiskLevel.Low)
        {
            return "the AI did not rate the closure as low risk.";
        }
        if (process.HostsServices || !process.IsInCurrentSession)
        {
            return "it is a system or service process.";
        }
        return null;
    }

    internal static bool IsResourceReportConsistent(AiAssessment ai, ProcessInfo process)
    {
        var memoryMb = process.WorkingSetMb;
        var memoryTolerance = Math.Max(64, memoryMb * 0.25);
        var cpuTolerance = Math.Max(5, process.CpuPercent * 0.5);
        return Math.Abs(ai.ReportedMemoryMb - memoryMb) <= memoryTolerance
            && Math.Abs(ai.ReportedCpuPercent - process.CpuPercent) <= cpuTolerance;
    }

    internal static bool IsUnknownPurpose(string? purpose) =>
        string.IsNullOrWhiteSpace(purpose)
        || purpose.Trim().StartsWith("unknown", StringComparison.OrdinalIgnoreCase)
        || purpose.Contains("insufficient", StringComparison.OrdinalIgnoreCase)
        || purpose.Contains("cannot determine", StringComparison.OrdinalIgnoreCase)
        || purpose.Contains("not enough information", StringComparison.OrdinalIgnoreCase);

    private static RiskLevel Max(RiskLevel a, RiskLevel b) => (RiskLevel)Math.Max((int)a, (int)b);
}
