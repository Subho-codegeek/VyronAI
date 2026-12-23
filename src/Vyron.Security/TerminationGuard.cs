using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Security;

/// <summary>
/// Final gate before a process is terminated. It re-validates identity against a fresh scan, re-applies
/// the safety policy, and enforces confirmation and automation policy. AI output is not an input here.
/// </summary>
public sealed class TerminationGuard : ITerminationGuard
{
    public GuardDecision Validate(TerminationRequest request, ProcessInfo? current, SafetyAssessment? currentSafety, AutomationSettings automation)
    {
        if (current is null)
        {
            return GuardDecision.Reject("The process is no longer running.");
        }

        if (!request.Target.Identity.Matches(current.Identity))
        {
            return GuardDecision.Reject("The process identity changed since it was analyzed (it restarted or its ID was reused). Scan again before optimizing.");
        }

        if (currentSafety is null)
        {
            return GuardDecision.Reject("A current safety assessment is not available.");
        }

        if (current.IsCurrentProcess)
        {
            return GuardDecision.Reject("Vyron cannot close itself.");
        }

        if (currentSafety.IsProtected)
        {
            return GuardDecision.Reject("Protected: " + string.Join(" ", currentSafety.ProtectionReasons));
        }

        if (current.HasVisibleWindow || current.IsChildOfActiveApplication || current.SupportsActiveApplication || current.HasActiveAudio)
        {
            return GuardDecision.Reject("The process is associated with an application you are actively using.");
        }

        if (!current.IsInCurrentSession || current.SessionId == 0)
        {
            return GuardDecision.Reject("Only processes in your own sign-in session can be closed.");
        }

        if (current.ExecutablePath is null)
        {
            return GuardDecision.Reject("The executable could not be identified, so the process identity cannot be verified.");
        }

        if (!currentSafety.IsTerminationEligible)
        {
            return GuardDecision.Reject(currentSafety.IneligibilityReason ?? "The process is not eligible for termination.");
        }

        var warnings = new List<string>();
        if (!current.Signature.IsValid)
        {
            warnings.Add(current.Signature.State == SignatureState.NotChecked
                ? "The digital signature was not checked."
                : "The executable is not validly signed.");
        }
        if (currentSafety.HasActiveWork)
        {
            warnings.Add("The process is currently active: " + string.Join(", ", currentSafety.ActiveWorkSignals) + ". Closing it could interrupt work in progress.");
        }
        if (currentSafety.IsSuspicious)
        {
            warnings.Add("The identity of this process could not be verified.");
        }

        switch (request.Origin)
        {
            case ActionOrigin.User:
            case ActionOrigin.Assisted:
                if (!request.UserConfirmed)
                {
                    return GuardDecision.Reject("Explicit user confirmation is required.");
                }
                return GuardDecision.Allow(warnings);

            case ActionOrigin.Automatic:
                return ValidateAutomatic(request, current, currentSafety, automation) is { } reason
                    ? GuardDecision.Reject(reason)
                    : GuardDecision.Allow(warnings);

            default:
                return GuardDecision.Reject("Unknown action origin.");
        }
    }

    private static string? ValidateAutomatic(TerminationRequest request, ProcessInfo current, SafetyAssessment safety, AutomationSettings automation)
    {
        if (!automation.Enabled)
        {
            return "Automatic optimization is turned off.";
        }
        if (automation.EmergencyStop)
        {
            return "The automation emergency stop is active.";
        }
        if (safety.IsSuspicious || safety.IsUserExcluded)
        {
            return "Suspicious or excluded processes are never closed automatically.";
        }
        if (safety.KnownApplication is not { } known || !safety.KnownApplicationVerified)
        {
            return "Only known applications with a verified publisher can be closed automatically.";
        }
        if (!known.AllowAutomation)
        {
            return $"{known.DisplayName} is not eligible for automatic closure.";
        }
        if (!automation.AllowedKinds.Contains(known.Kind) && !automation.AllowedApplicationIds.Contains(known.Id, StringComparer.OrdinalIgnoreCase))
        {
            return "Not permitted by your automation settings.";
        }
        if (automation.RequireSignedExecutables && !current.Signature.IsValid)
        {
            return "Automatic optimization requires a valid digital signature.";
        }
        if (safety.HasActiveWork)
        {
            return "The process is active, so it was left running.";
        }
        if (request.Target.Classification != ProcessClassification.SafeToReview || request.Target.Risk != RiskLevel.Low)
        {
            return "Only low-risk items classified as safe to review can be automated.";
        }
        return null;
    }
}
