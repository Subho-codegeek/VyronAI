using Microsoft.Extensions.Logging.Abstractions;
using Vyron.Core.Abstractions;
using Vyron.Core.Knowledge;
using Vyron.Core.Models;
using Vyron.Security;
using Vyron.SystemMonitor;

namespace Vyron.Tests.TestSupport;

/// <summary>Factory helpers for controlled process fixtures. No real process is touched.</summary>
internal static class Fixtures
{
    public const int UserSession = 1;

    public static string ProgramFiles(string relative) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), relative);

    public static string System32(string file) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), file);

    public static ProcessInfo Process(
        string name,
        string? path = null,
        int pid = 4242,
        int session = UserSession,
        SignatureInfo? signature = null,
        bool window = false,
        double cpu = 0,
        double ioBytesPerSec = 0,
        long workingSetMb = 50,
        string? description = null,
        string? company = null,
        IReadOnlyList<string>? services = null,
        bool childOfActive = false,
        bool supportsActive = false,
        bool audio = false,
        bool accessRestricted = false,
        long createTime = 133_000_000_000_000_000) => new()
    {
        ProcessId = pid,
        ParentProcessId = 1000,
        Name = name,
        ExecutablePath = path,
        Description = description,
        CompanyName = company,
        Signature = signature ?? SignatureInfo.NotChecked,
        CreateTimeFileTime = createTime,
        StartTime = DateTimeOffset.Now.AddHours(-1),
        SessionId = session,
        WorkingSetBytes = workingSetMb * 1024 * 1024,
        PrivateBytes = workingSetMb * 1024 * 1024,
        CpuPercent = cpu,
        IoReadBytesPerSec = ioBytesPerSec,
        HasCpuSample = true,
        HasVisibleWindow = window,
        IsChildOfActiveApplication = childOfActive,
        SupportsActiveApplication = supportsActive,
        ActiveApplicationName = childOfActive || supportsActive ? "app.exe" : null,
        HasActiveAudio = audio,
        ServiceNames = services ?? [],
        IsInCurrentSession = session == UserSession,
        IsAccessRestricted = accessRestricted,
    };

    public static SignatureInfo Signed(string signer) => new(SignatureState.Valid, signer, false);

    public static SignatureInfo Unsigned => new(SignatureState.NotSigned, null, false);

    public static SafetyContext Context(IReadOnlyList<ApplicationRule>? rules = null, bool elevated = false) => new()
    {
        CurrentProcessId = Environment.ProcessId,
        CurrentSessionId = UserSession,
        IsElevated = elevated,
        UserRules = rules ?? [],
    };

    public static SafetyPolicy Policy() => new(new KnowledgeBase());

    public static AutomationSettings AutomationEnabled(params ApplicationKind[] kinds) => new()
    {
        Enabled = true,
        AllowedKinds = kinds,
        RequireSignedExecutables = true,
    };

    public static SignatureVerifier Verifier() => new(NullLogger<SignatureVerifier>.Instance);

    public static (ProcessScanner Scanner, SystemMetricsProvider Metrics, SystemInfoProvider Info) RealScanner()
    {
        var info = new SystemInfoProvider(NullLogger<SystemInfoProvider>.Instance);
        var metrics = new SystemMetricsProvider(NullLogger<SystemMetricsProvider>.Instance);
        var services = new ServiceScanner(NullLogger<ServiceScanner>.Instance);
        var scanner = new ProcessScanner(Verifier(), services, metrics, info, NullLogger<ProcessScanner>.Instance);
        return (scanner, metrics, info);
    }
}
