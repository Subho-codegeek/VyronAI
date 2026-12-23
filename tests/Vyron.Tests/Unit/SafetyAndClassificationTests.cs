using Vyron.Core.Knowledge;
using Vyron.Core.Models;
using Vyron.Core.Rules;
using Vyron.Security;
using Vyron.Tests.TestSupport;
using static Vyron.Tests.TestSupport.Fixtures;

namespace Vyron.Tests.Unit;

public sealed class KnowledgeBaseTests
{
    private readonly KnowledgeBase _kb = new();

    [Fact]
    public void Match_is_verified_only_when_signer_matches_publisher_hint()
    {
        var verified = _kb.Find("steam.exe", "Valve Corp.", out var isVerified);
        Assert.Equal("steam", verified?.Id);
        Assert.True(isVerified);

        var unverified = _kb.Find("steam.exe", "Evil Inc", out var notVerified);
        Assert.Equal("steam", unverified?.Id);
        Assert.False(notVerified);

        Assert.Null(_kb.Find("definitely-unknown.exe", "Valve", out _));
    }

    [Fact]
    public void Prefix_entries_match_versioned_executables()
    {
        var app = _kb.Find("CsSystemTray_8.12.21608.0.exe", "CrowdStrike, Inc.", out var verified);
        Assert.Equal("crowdstrike", app?.Id);
        Assert.True(verified);
    }

    [Fact]
    public void Security_entries_are_protected_and_never_automatable()
    {
        Assert.All(_kb.Applications.Where(a => a.Kind == ApplicationKind.Security), a =>
        {
            Assert.Equal(ProcessClassification.Protected, a.IdleClassification);
            Assert.False(a.AllowAutomation);
        });
    }
}

public sealed class SafetyPolicyTests
{
    private readonly SafetyPolicy _policy = Policy();

    [Fact]
    public void Kernel_processes_are_protected()
    {
        var result = _policy.Evaluate(Process("System", pid: 4, session: 0), Context());
        Assert.True(result.IsProtected);
        Assert.Equal(ApplicationKind.WindowsCore, result.Kind);
        Assert.False(result.IsTerminationEligible);
    }

    [Fact]
    public void Critical_process_in_windows_folder_is_protected_regardless_of_session()
    {
        var p = Process("lsass.exe", System32("lsass.exe"), session: 1, signature: Signed("Microsoft Windows Publisher"));
        var result = _policy.Evaluate(p, Context());
        Assert.True(result.IsProtected);
        Assert.False(result.IsSuspicious);
    }

    [Fact]
    public void Critical_name_outside_windows_folder_is_flagged_as_suspicious()
    {
        var path = Path.Combine(Path.GetTempPath(), "svchost.exe");
        var result = _policy.Evaluate(Process("svchost.exe", path, signature: Unsigned), Context());
        Assert.True(result.IsSuspicious);
        Assert.Contains(result.Warnings, w => w.Contains("malware", StringComparison.OrdinalIgnoreCase));

        var recommendation = new RuleBasedClassifier().Classify(Process("svchost.exe", path, signature: Unsigned), result, 15, 800);
        Assert.Equal(ProcessClassification.RequiresAttention, recommendation.Classification);
        Assert.Equal(RecommendedAction.Investigate, recommendation.Action);
    }

    [Fact]
    public void Unsigned_critical_name_inside_windows_folder_is_protected_and_suspicious()
    {
        var result = _policy.Evaluate(Process("csrss.exe", System32("csrss.exe"), signature: Unsigned), Context());
        Assert.True(result.IsProtected);
        Assert.True(result.IsSuspicious);
        Assert.False(result.IsTerminationEligible);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Processes_outside_the_current_session_are_protected(int session)
    {
        var result = _policy.Evaluate(Process("tool.exe", ProgramFiles(@"Tool\tool.exe"), session: session), Context());
        Assert.True(result.IsProtected);
        Assert.False(result.IsTerminationEligible);
    }

    [Fact]
    public void Service_host_processes_are_protected()
    {
        var result = _policy.Evaluate(Process("agent.exe", ProgramFiles(@"Vendor\agent.exe"), services: ["VendorSvc"]), Context());
        Assert.True(result.IsProtected);
        Assert.Equal(ApplicationKind.ServiceHost, result.Kind);
    }

    [Fact]
    public void Applications_with_windows_and_their_helpers_are_protected()
    {
        Assert.True(_policy.Evaluate(Process("editor.exe", ProgramFiles(@"Ed\editor.exe"), window: true), Context()).IsProtected);
        Assert.True(_policy.Evaluate(Process("renderer.exe", ProgramFiles(@"Ed\renderer.exe"), childOfActive: true), Context()).IsProtected);
        Assert.True(_policy.Evaluate(Process("launcher.exe", ProgramFiles(@"L\launcher.exe"), supportsActive: true), Context()).IsProtected);
        Assert.True(_policy.Evaluate(Process("player.exe", ProgramFiles(@"P\player.exe"), audio: true), Context()).IsProtected);
    }

    [Fact]
    public void Security_vendor_signer_and_defender_paths_are_protected()
    {
        var vendor = _policy.Evaluate(Process("agentui.exe", ProgramFiles(@"Zscaler\agentui.exe"), signature: Signed("Zscaler, Inc.")), Context());
        Assert.True(vendor.IsProtected);
        Assert.Equal(ApplicationKind.Security, vendor.Kind);

        var defenderPath = @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe";
        var defender = _policy.Evaluate(Process("MsMpEng.exe", defenderPath, session: 0, signature: Signed("Microsoft Windows")), Context());
        Assert.True(defender.IsProtected);
        Assert.False(defender.IsSuspicious);

        var fake = _policy.Evaluate(Process("helper.exe", defenderPath.Replace("MsMpEng", "helper"), signature: Unsigned), Context());
        Assert.True(fake.IsSuspicious);
    }

    [Fact]
    public void User_rules_protect_or_exclude_applications()
    {
        var path = ProgramFiles(@"Fav\fav.exe");
        var rules = new List<ApplicationRule>
        {
            new() { Kind = ApplicationRuleKind.Protected, Pattern = "fav.exe" },
            new() { Kind = ApplicationRuleKind.Excluded, Pattern = ProgramFiles(@"Other\other.exe") },
        };
        Assert.True(_policy.Evaluate(Process("fav.exe", path), Context(rules)).IsProtected);
        var excluded = _policy.Evaluate(Process("other.exe", ProgramFiles(@"Other\other.exe")), Context(rules));
        Assert.True(excluded.IsUserExcluded);
        Assert.False(excluded.IsProtected);
    }

    [Fact]
    public void Cloud_sync_is_protected_only_while_actively_syncing()
    {
        var path = @"C:\Users\Test\AppData\Local\Microsoft\OneDrive\OneDrive.exe";
        var idle = _policy.Evaluate(Process("OneDrive.exe", path, signature: Signed("Microsoft Corporation")), Context());
        Assert.False(idle.IsProtected);

        var syncing = _policy.Evaluate(Process("OneDrive.exe", path, signature: Signed("Microsoft Corporation"), ioBytesPerSec: 2_000_000), Context());
        Assert.True(syncing.IsProtected);
        Assert.Contains(syncing.ActiveWorkSignals, s => s.Contains("synchronization"));
    }

    [Fact]
    public void Current_process_is_protected()
    {
        var self = Process("Vyron.exe", ProgramFiles(@"Vyron\Vyron.exe"), pid: Environment.ProcessId);
        Assert.True(_policy.Evaluate(self, Context()).IsProtected);
    }

    [Fact]
    public void Inaccessible_processes_are_not_eligible_without_elevation()
    {
        var p = Process("elevated.exe", ProgramFiles(@"E\elevated.exe"), accessRestricted: true);
        Assert.False(_policy.Evaluate(p, Context(elevated: false)).IsTerminationEligible);
        Assert.True(_policy.Evaluate(p, Context(elevated: true)).IsTerminationEligible);
    }

    [Fact]
    public void Active_cpu_and_io_are_reported_as_active_work()
    {
        var result = _policy.Evaluate(Process("busy.exe", ProgramFiles(@"B\busy.exe"), cpu: 12, ioBytesPerSec: 5_000_000), Context());
        Assert.Equal(2, result.ActiveWorkSignals.Count);
        Assert.False(result.IsProtected);
    }
}

public sealed class RuleBasedClassifierTests
{
    private readonly SafetyPolicy _policy = Policy();
    private readonly RuleBasedClassifier _classifier = new();

    private ProcessRecommendation Classify(ProcessInfo p) => _classifier.Classify(p, _policy.Evaluate(p, Context()), 15, 800);

    [Fact]
    public void Idle_verified_launcher_is_safe_to_review_with_low_risk()
    {
        var r = Classify(Process("steam.exe", ProgramFiles(@"Steam\steam.exe"), signature: Signed("Valve Corp."), workingSetMb: 200));
        Assert.Equal(ProcessClassification.SafeToReview, r.Classification);
        Assert.Equal(RiskLevel.Low, r.Risk);
        Assert.Equal(RecommendedAction.ReviewTermination, r.Action);
        Assert.True(r.IsTerminationEligible);
        Assert.True(r.RequiresUserConfirmation);
        Assert.Equal(RecommendationSource.KnowledgeBase, r.Source);
    }

    [Fact]
    public void Busy_known_application_requires_attention()
    {
        var r = Classify(Process("steam.exe", ProgramFiles(@"Steam\steam.exe"), signature: Signed("Valve Corp."), cpu: 25));
        Assert.Equal(ProcessClassification.RequiresAttention, r.Classification);
        Assert.Equal(RecommendedAction.Monitor, r.Action);
        Assert.Contains(r.Warnings, w => w.Contains("High CPU"));
    }

    [Fact]
    public void Unknown_unsigned_process_is_never_safe_and_purpose_is_unknown()
    {
        var r = Classify(Process("xyz123.exe", @"C:\Users\Test\AppData\Local\Temp\xyz123.exe", signature: Unsigned));
        Assert.Equal(ProcessClassification.RequiresAttention, r.Classification);
        Assert.Equal(RiskLevel.High, r.Risk);
        Assert.Equal(RecommendedAction.Investigate, r.Action);
        Assert.Equal("Unknown", r.Purpose);
        Assert.False(r.IsPurposeKnown);
    }

    [Fact]
    public void Signed_unknown_process_reports_self_description_without_claiming_purpose()
    {
        var r = Classify(Process("acmehelper.exe", ProgramFiles(@"Acme\acmehelper.exe"), signature: Signed("Acme Corp"), description: "Acme Update Helper"));
        Assert.Equal(ProcessClassification.RequiresAttention, r.Classification);
        Assert.Contains("Acme Update Helper", r.Purpose);
        Assert.False(r.IsPurposeKnown);
    }

    [Fact]
    public void Known_name_with_wrong_publisher_requires_investigation()
    {
        var r = Classify(Process("steam.exe", @"C:\Users\Test\Downloads\steam.exe", signature: Signed("Someone Else")));
        Assert.Equal(ProcessClassification.RequiresAttention, r.Classification);
        Assert.Equal(RecommendedAction.Investigate, r.Action);
    }

    [Fact]
    public void Protected_processes_are_classified_protected_with_reasons()
    {
        var r = Classify(Process("explorer.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), window: true, signature: Signed("Microsoft Windows")));
        Assert.Equal(ProcessClassification.Protected, r.Classification);
        Assert.Equal(RecommendedAction.Keep, r.Action);
        Assert.NotEmpty(r.ProtectionReasons);
        Assert.False(r.IsTerminationEligible);
    }

    [Fact]
    public void High_memory_is_flagged()
    {
        var r = Classify(Process("big.exe", ProgramFiles(@"Big\big.exe"), signature: Signed("Big Co"), workingSetMb: 2000));
        Assert.Contains(r.Warnings, w => w.Contains("High memory"));
    }
}
