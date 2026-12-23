using System.Globalization;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.Core.Rules;

/// <summary>
/// Deterministic classifier. Produces a conservative recommendation for every process without the AI.
/// Unknown processes are never classified as safe to review by rules alone.
/// </summary>
public sealed class RuleBasedClassifier : IRuleBasedClassifier
{
    private static readonly HashSet<string> ShellParents = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "svchost.exe", "services.exe", "sihost.exe", "userinit.exe", "winlogon.exe", "wininit.exe",
        "RuntimeBroker.exe", "taskhostw.exe", "dllhost.exe",
    };

    public ProcessRecommendation Classify(ProcessInfo process, SafetyAssessment safety, double highCpuPercent, double highMemoryMb)
    {
        var warnings = new List<string>(safety.Warnings);
        if (process.HasCpuSample && process.CpuPercent >= highCpuPercent)
        {
            warnings.Add($"High CPU usage ({Format.Percent(process.CpuPercent)}).");
        }
        if (process.WorkingSetMb >= highMemoryMb)
        {
            warnings.Add($"High memory usage ({process.WorkingSetMb:N0} MB working set).");
        }

        var kb = safety.KnownApplication;
        var describedPurpose = DescribeFromMetadata(process);

        // Suspicious identity is surfaced first so the user sees it, even for processes that are also protected.
        if (safety.IsSuspicious)
        {
            return Build(process, safety, warnings,
                ProcessClassification.RequiresAttention, RiskLevel.High, RecommendedAction.Investigate,
                confidence: 0.9,
                purpose: "Unknown - identity could not be verified",
                reason: "This process resembles a known or system application, but its location or digital signature does not match. Investigate it with your security software before taking action.",
                source: RecommendationSource.SafetyRules,
                purposeKnown: false);
        }

        if (safety.IsProtected)
        {
            return Build(process, safety, warnings,
                ProcessClassification.Protected,
                safety.Kind is ApplicationKind.WindowsCore or ApplicationKind.Security ? RiskLevel.Critical : RiskLevel.High,
                RecommendedAction.Keep,
                confidence: 1.0,
                purpose: kb?.Purpose ?? describedPurpose ?? DefaultProtectedPurpose(safety.Kind),
                reason: string.Join(" ", safety.ProtectionReasons),
                source: RecommendationSource.SafetyRules,
                purposeKnown: kb is not null || describedPurpose is not null || safety.Kind == ApplicationKind.WindowsCore);
        }

        if (safety.IsUserExcluded)
        {
            return Build(process, safety, warnings,
                ProcessClassification.RequiresAttention, RiskLevel.Medium, RecommendedAction.Keep,
                confidence: 1.0,
                purpose: kb?.Purpose ?? describedPurpose ?? "Unknown",
                reason: "Excluded from recommendations and automatic optimization by your settings.",
                source: RecommendationSource.SafetyRules,
                purposeKnown: kb is not null || describedPurpose is not null);
        }

        if (kb is not null && safety.KnownApplicationVerified)
        {
            if (safety.HasActiveWork)
            {
                return Build(process, safety, warnings,
                    ProcessClassification.RequiresAttention, Max(kb.IdleRisk, RiskLevel.Medium), RecommendedAction.Monitor,
                    confidence: 0.85,
                    purpose: kb.Purpose,
                    reason: $"{kb.DisplayName} appears to be busy ({string.Join(", ", safety.ActiveWorkSignals)}). Closing it now could interrupt its work.",
                    source: RecommendationSource.KnowledgeBase,
                    purposeKnown: true);
            }

            var action = kb.IdleClassification switch
            {
                ProcessClassification.SafeToReview => RecommendedAction.ReviewTermination,
                ProcessClassification.RequiresAttention => RecommendedAction.Monitor,
                _ => RecommendedAction.Keep,
            };

            return Build(process, safety, warnings,
                kb.IdleClassification, kb.IdleRisk, action,
                confidence: 0.9,
                purpose: kb.Purpose,
                reason: $"{kb.IdleAdvice} Evidence: {Evidence(process)}.",
                source: RecommendationSource.KnowledgeBase,
                purposeKnown: true);
        }

        if (kb is not null)
        {
            return Build(process, safety, warnings,
                ProcessClassification.RequiresAttention, RiskLevel.Medium, RecommendedAction.Investigate,
                confidence: 0.6,
                purpose: $"Possibly {kb.DisplayName} (publisher not verified)",
                reason: "The file name matches a known application, but its digital signature does not confirm the publisher. Verify it before closing.",
                source: RecommendationSource.Heuristics,
                purposeKnown: false);
        }

        var signed = process.Signature.IsValid;
        var reason = signed
            ? $"Signed by {process.Signature.SignerName}, but Vyron has no verified information about what this process does. Review it before closing."
            : process.Signature.State == SignatureState.NotChecked
                ? "Not a known application, and its digital signature has not been checked yet. Its purpose cannot be confirmed."
                : "Not digitally signed and not a known application. Its purpose cannot be determined from the available metadata.";
        if (process.IsAccessRestricted)
        {
            reason += " Windows limited the information Vyron could read about it.";
        }
        if (safety.HasActiveWork)
        {
            reason += $" It is currently active ({string.Join(", ", safety.ActiveWorkSignals)}).";
        }
        if (!string.IsNullOrEmpty(process.ParentProcessName) && !ShellParents.Contains(process.ParentProcessName))
        {
            reason += $" It was started by {process.ParentProcessName}; if it is a helper, close that application instead.";
        }

        return Build(process, safety, warnings,
            ProcessClassification.RequiresAttention,
            signed ? RiskLevel.Medium : RiskLevel.High,
            signed ? RecommendedAction.Monitor : RecommendedAction.Investigate,
            confidence: 0.5,
            purpose: describedPurpose ?? "Unknown",
            reason: reason,
            source: RecommendationSource.Heuristics,
            purposeKnown: false);
    }

    internal static string Evidence(ProcessInfo p)
    {
        var parts = new List<string>
        {
            p.HasVisibleWindow ? "has a visible window" : "no visible window",
        };
        if (p.HasCpuSample)
        {
            parts.Add("CPU " + p.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%");
            parts.Add("I/O " + Format.Rate(p.IoTotalBytesPerSec));
        }
        parts.Add($"memory {p.WorkingSetMb:N0} MB");
        return string.Join(", ", parts);
    }

    private static string? DescribeFromMetadata(ProcessInfo p)
    {
        var description = !string.IsNullOrWhiteSpace(p.Description) ? p.Description.Trim() : p.ProductName?.Trim();
        if (string.IsNullOrWhiteSpace(description)
            || string.Equals(description, Path.GetFileNameWithoutExtension(p.Name), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return $"Described by its publisher as \"{Format.Truncate(description, 80)}\"";
    }

    private static string DefaultProtectedPurpose(ApplicationKind kind) => kind switch
    {
        ApplicationKind.WindowsCore => "Core Windows system process",
        ApplicationKind.WindowsComponent => "Windows component",
        ApplicationKind.Security => "Security software",
        ApplicationKind.ServiceHost => "Hosts one or more Windows services",
        ApplicationKind.ActiveApplication => "Application you are currently using",
        _ => "Unknown",
    };

    private static RiskLevel Max(RiskLevel a, RiskLevel b) => (RiskLevel)Math.Max((int)a, (int)b);

    private static ProcessRecommendation Build(
        ProcessInfo process, SafetyAssessment safety, List<string> warnings,
        ProcessClassification classification, RiskLevel risk, RecommendedAction action,
        double confidence, string purpose, string reason, RecommendationSource source, bool purposeKnown) => new()
    {
        Identity = process.Identity,
        ProcessName = process.Name,
        Classification = classification,
        Risk = risk,
        Action = action,
        Confidence = confidence,
        Purpose = purpose,
        Reason = reason,
        Kind = safety.Kind,
        Source = source,
        Warnings = warnings,
        ProtectionReasons = safety.ProtectionReasons,
        RequiresUserConfirmation = true,
        IsTerminationEligible = safety.IsTerminationEligible,
        IneligibilityReason = safety.IneligibilityReason,
        IsPurposeKnown = purposeKnown,
        IsUserExcluded = safety.IsUserExcluded,
    };
}
