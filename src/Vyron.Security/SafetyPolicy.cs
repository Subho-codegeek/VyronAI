using System.Globalization;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.Security;

/// <summary>
/// Multi-signal protection policy. A process is protected when any independent signal indicates that
/// terminating it could destabilize Windows, weaken security, or interrupt the user's work.
/// The policy is deterministic and is never influenced by AI output.
/// </summary>
public sealed class SafetyPolicy : ISafetyPolicy
{
    private readonly IKnowledgeBase _knowledgeBase;

    public SafetyPolicy(IKnowledgeBase knowledgeBase) => _knowledgeBase = knowledgeBase;

    public SafetyAssessment Evaluate(ProcessInfo p, SafetyContext context)
    {
        var reasons = new List<string>();
        var warnings = new List<string>();
        var active = new List<string>();
        var kind = ApplicationKind.Unknown;
        var suspicious = false;
        var signatureChecked = p.Signature.State != SignatureState.NotChecked;
        var underWindows = ProtectedProcessRegistry.IsUnderWindowsDirectory(p.ExecutablePath);

        var verifiedPublisher = p.Signature.IsValid ? p.Signature.SignerName : null;
        var known = _knowledgeBase.Find(p.Name, verifiedPublisher, out var knownVerified);

        if (p.IsCurrentProcess || p.ProcessId == context.CurrentProcessId)
        {
            reasons.Add("This is Vyron itself.");
        }

        if (ProtectedProcessRegistry.IsKernelProcess(p.Name, p.ProcessId, p.ExecutablePath))
        {
            kind = ApplicationKind.WindowsCore;
            reasons.Add("Windows kernel, memory manager or virtualization process.");
        }
        else if (ProtectedProcessRegistry.IsCriticalName(p.Name))
        {
            if (p.ExecutablePath is null || underWindows)
            {
                kind = ApplicationKind.WindowsCore;
                reasons.Add("Critical Windows system process.");
                if (p.ExecutablePath is not null && signatureChecked
                    && (p.Signature.State is SignatureState.NotSigned or SignatureState.Invalid || (p.Signature.IsValid && !p.Signature.IsMicrosoft)))
                {
                    suspicious = true;
                    warnings.Add($"{p.Name} is located in the Windows folder but is not validly signed by Microsoft.");
                }
            }
            else
            {
                suspicious = true;
                warnings.Add($"\"{p.Name}\" is a Windows system process name, but this copy runs from \"{Format.AnonymizePath(p.ExecutablePath)}\" instead of the Windows folder. This is a common malware disguise.");
            }
        }

        if (known?.Kind == ApplicationKind.Security)
        {
            kind = ApplicationKind.Security;
            reasons.Add($"Security or network-protection software ({known.DisplayName}).");
            var signatureContradicts = p.Signature.State is SignatureState.NotSigned or SignatureState.Invalid
                || (p.Signature.IsValid && !knownVerified);
            if (signatureContradicts && p.ExecutablePath is not null && !underWindows)
            {
                warnings.Add($"The name matches {known.DisplayName}, but the publisher signature could not be verified.");
            }
        }
        else if (ProtectedProcessRegistry.IsDefenderPath(p.ExecutablePath))
        {
            if (p.Signature.State is SignatureState.NotSigned or SignatureState.Invalid || (p.Signature.IsValid && !p.Signature.IsMicrosoft))
            {
                suspicious = true;
                warnings.Add("This file is in a Microsoft Defender folder but is not validly signed by Microsoft.");
            }
            kind = ApplicationKind.Security;
            reasons.Add("Microsoft Defender security component.");
        }
        else if (p.Signature.IsValid && ProtectedProcessRegistry.IsSecurityVendor(p.Signature.SignerName))
        {
            kind = ApplicationKind.Security;
            reasons.Add($"Security, VPN or IT-management software signed by {p.Signature.SignerName}.");
        }

        if (p.HostsServices)
        {
            if (kind == ApplicationKind.Unknown)
            {
                kind = ApplicationKind.ServiceHost;
            }
            reasons.Add($"Hosts Windows service(s): {string.Join(", ", p.ServiceNames.Take(4))}{(p.ServiceNames.Count > 4 ? ", ..." : string.Empty)}. Vyron never stops services.");
        }

        if (p.SessionId == 0)
        {
            reasons.Add("Runs in the Windows services session.");
        }
        else if (p.SessionId != context.CurrentSessionId)
        {
            reasons.Add("Belongs to another user's sign-in session.");
        }

        if (underWindows && kind is ApplicationKind.Unknown or ApplicationKind.ServiceHost)
        {
            if (signatureChecked && p.Signature.State is SignatureState.NotSigned or SignatureState.Invalid)
            {
                suspicious = true;
                warnings.Add("This file is inside the Windows folder but is not validly signed.");
            }
            if (kind == ApplicationKind.Unknown)
            {
                kind = ApplicationKind.WindowsComponent;
            }
            reasons.Add("Windows component located in the Windows folder.");
        }

        if (p.HasVisibleWindow)
        {
            kind = ApplicationKind.ActiveApplication;
            reasons.Add(p.IsForeground
                ? "You are using this application right now."
                : "Has an open window; closing it could lose unsaved work.");
        }
        if (p.IsChildOfActiveApplication)
        {
            reasons.Add($"Part of an open application ({p.ActiveApplicationName}).");
        }
        if (p.SupportsActiveApplication)
        {
            reasons.Add($"Required by an open application ({p.ActiveApplicationName}).");
        }
        if (p.HasActiveAudio)
        {
            reasons.Add("Is currently playing audio.");
            active.Add("playing audio");
        }

        var isExcluded = false;
        foreach (var rule in context.UserRules)
        {
            if (!rule.Matches(p.Name, p.ExecutablePath))
            {
                continue;
            }
            if (rule.Kind == ApplicationRuleKind.Protected)
            {
                reasons.Add("Protected by you in Settings.");
            }
            else
            {
                isExcluded = true;
            }
        }

        if (p.HasCpuSample)
        {
            if (p.CpuPercent >= context.ActiveCpuThresholdPercent)
            {
                active.Add($"using {p.CpuPercent.ToString("0.#", CultureInfo.CurrentCulture)}% CPU");
            }
            if (p.IoTotalBytesPerSec >= context.ActiveIoThresholdBytesPerSec)
            {
                active.Add($"{Format.Rate(p.IoTotalBytesPerSec)} of I/O");
            }
        }

        if (known is not null && knownVerified && known.ProtectWhenActive && known.Kind == ApplicationKind.CloudSync
            && p.HasCpuSample && (p.IoTotalBytesPerSec >= context.SyncIoThresholdBytesPerSec || p.CpuPercent >= 1.0))
        {
            reasons.Add($"{known.DisplayName} is actively synchronizing files.");
            active.Add("file synchronization in progress");
        }

        if (!p.IsResponding)
        {
            warnings.Add("The application is not responding.");
        }

        if (kind == ApplicationKind.Unknown && known is not null)
        {
            kind = known.Kind;
        }

        var isProtected = reasons.Count > 0;
        string? ineligibility = null;
        if (isProtected)
        {
            ineligibility = reasons[0];
        }
        else if (!p.IsInCurrentSession)
        {
            ineligibility = "Not part of your sign-in session.";
        }
        else if (p.ExecutablePath is null)
        {
            ineligibility = "The executable could not be identified, so its identity cannot be re-verified safely.";
        }
        else if (p.IsAccessRestricted && !context.IsElevated)
        {
            ineligibility = "Windows denied access to this process (it may run with administrator rights).";
        }

        return new SafetyAssessment
        {
            IsProtected = isProtected,
            ProtectionReasons = reasons,
            Warnings = warnings,
            ActiveWorkSignals = active,
            IsTerminationEligible = ineligibility is null,
            IneligibilityReason = ineligibility,
            IsSuspicious = suspicious,
            IsUserExcluded = isExcluded,
            IsIdentityKnown = knownVerified || (p.Signature.IsValid && (p.Description is not null || p.ProductName is not null)),
            Kind = kind,
            KnownApplication = known,
            KnownApplicationVerified = knownVerified,
        };
    }
}
