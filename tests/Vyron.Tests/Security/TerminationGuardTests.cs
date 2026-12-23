using Vyron.Core.Models;
using Vyron.Security;
using static Vyron.Tests.TestSupport.Fixtures;

namespace Vyron.Tests.Security;

/// <summary>Termination guard: identity re-validation, protection, confirmation and automation policy.</summary>
public sealed class TerminationGuardTests
{
    private readonly TerminationGuard _guard = new();
    private readonly SafetyPolicy _policy = Policy();

    private static readonly string LauncherPath = ProgramFiles(@"Steam\steam.exe");

    private static ProcessInfo Launcher(double cpu = 0, SignatureInfo? signature = null, bool window = false, long createTime = 133_000_000_000_000_000) =>
        Process("steam.exe", LauncherPath, signature: signature ?? Signed("Valve Corp."), cpu: cpu, window: window, createTime: createTime);

    private static TerminationRequest Request(ProcessInfo p, ActionOrigin origin, bool confirmed, ProcessClassification classification = ProcessClassification.SafeToReview, RiskLevel risk = RiskLevel.Low) => new()
    {
        Target = new TerminationTarget(p.Identity, p.Name, classification, risk),
        Origin = origin,
        UserConfirmed = confirmed,
    };

    private GuardDecision Validate(TerminationRequest request, ProcessInfo? current, AutomationSettings? automation = null) =>
        _guard.Validate(request, current, current is null ? null : _policy.Evaluate(current, Context()), automation ?? new AutomationSettings());

    [Fact]
    public void Rejects_when_process_has_exited()
    {
        Assert.False(Validate(Request(Launcher(), ActionOrigin.User, true), null).Allowed);
    }

    [Fact]
    public void Rejects_pid_reuse_with_different_creation_time()
    {
        var analyzed = Launcher(createTime: 100);
        var reused = Launcher(createTime: 200);
        var decision = Validate(Request(analyzed, ActionOrigin.User, true), reused);
        Assert.False(decision.Allowed);
        Assert.Contains(decision.Reasons, r => r.Contains("reused", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Rejects_when_executable_path_changed()
    {
        var analyzed = Launcher();
        var current = Process("steam.exe", @"C:\Temp\steam.exe", signature: Signed("Valve Corp."));
        Assert.False(Validate(Request(analyzed, ActionOrigin.User, true), current).Allowed);
    }

    [Fact]
    public void Rejects_protected_and_active_processes_even_when_confirmed()
    {
        var windowed = Launcher(window: true);
        Assert.False(Validate(Request(windowed, ActionOrigin.User, true), windowed).Allowed);

        var system = Process("winlogon.exe", System32("winlogon.exe"), signature: Signed("Microsoft Windows"));
        Assert.False(Validate(Request(system, ActionOrigin.User, true), system).Allowed);

        var service = Process("svc.exe", ProgramFiles(@"V\svc.exe"), services: ["VSvc"]);
        Assert.False(Validate(Request(service, ActionOrigin.User, true), service).Allowed);
    }

    [Fact]
    public void Rejects_processes_of_other_sessions()
    {
        var other = Process("tool.exe", ProgramFiles(@"T\tool.exe"), session: 3);
        Assert.False(Validate(Request(other, ActionOrigin.User, true), other).Allowed);
    }

    [Fact]
    public void Requires_explicit_user_confirmation()
    {
        var p = Launcher();
        Assert.False(Validate(Request(p, ActionOrigin.User, confirmed: false), p).Allowed);
        Assert.False(Validate(Request(p, ActionOrigin.Assisted, confirmed: false), p).Allowed);
        Assert.True(Validate(Request(p, ActionOrigin.User, confirmed: true), p).Allowed);
    }

    [Fact]
    public void Confirmed_actions_on_active_processes_carry_warnings()
    {
        var busy = Launcher(cpu: 30);
        var decision = Validate(Request(busy, ActionOrigin.User, true), busy);
        Assert.True(decision.Allowed);
        Assert.Contains(decision.Warnings, w => w.Contains("active"));
    }

    [Fact]
    public void Automatic_actions_require_automation_to_be_enabled_and_not_stopped()
    {
        var p = Launcher();
        Assert.False(Validate(Request(p, ActionOrigin.Automatic, false), p, new AutomationSettings { Enabled = false, AllowedKinds = [ApplicationKind.GameLauncher] }).Allowed);
        Assert.False(Validate(Request(p, ActionOrigin.Automatic, false), p, AutomationEnabled(ApplicationKind.GameLauncher) with { EmergencyStop = true }).Allowed);
        Assert.True(Validate(Request(p, ActionOrigin.Automatic, false), p, AutomationEnabled(ApplicationKind.GameLauncher)).Allowed);
    }

    [Fact]
    public void Automatic_actions_never_target_unknown_or_unpermitted_processes()
    {
        var unknown = Process("unknown.exe", ProgramFiles(@"U\unknown.exe"), signature: Signed("Unknown Ltd"));
        Assert.False(Validate(Request(unknown, ActionOrigin.Automatic, false), unknown, AutomationEnabled(ApplicationKind.GameLauncher, ApplicationKind.Unknown)).Allowed);

        var launcher = Launcher();
        Assert.False(Validate(Request(launcher, ActionOrigin.Automatic, false), launcher, AutomationEnabled(ApplicationKind.Updater)).Allowed);
    }

    [Fact]
    public void Automatic_actions_require_signature_idle_state_and_low_risk()
    {
        var automation = AutomationEnabled(ApplicationKind.GameLauncher);
        var unsigned = Launcher(signature: Unsigned);
        Assert.False(Validate(Request(unsigned, ActionOrigin.Automatic, false), unsigned, automation).Allowed);

        var busy = Launcher(cpu: 10);
        Assert.False(Validate(Request(busy, ActionOrigin.Automatic, false), busy, automation).Allowed);

        var idle = Launcher();
        Assert.False(Validate(Request(idle, ActionOrigin.Automatic, false, risk: RiskLevel.Medium), idle, automation).Allowed);
        Assert.False(Validate(Request(idle, ActionOrigin.Automatic, false, ProcessClassification.RequiresAttention), idle, automation).Allowed);
    }

    [Fact]
    public void Process_identity_matching_is_exact()
    {
        var a = new ProcessIdentity(10, 5, @"C:\A.exe");
        Assert.True(a.Matches(new ProcessIdentity(10, 5, @"c:\a.EXE")));
        Assert.False(a.Matches(new ProcessIdentity(10, 6, @"C:\A.exe")));
        Assert.False(a.Matches(new ProcessIdentity(11, 5, @"C:\A.exe")));
        Assert.False(a.Matches(new ProcessIdentity(10, 5, @"C:\B.exe")));
    }
}
