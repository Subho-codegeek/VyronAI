using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Vyron.Core.Models;
using Vyron.Optimizer;
using Vyron.Security;
using Vyron.Tests.TestSupport;

namespace Vyron.Tests.Security;

/// <summary>
/// Security tests that use a harmless child process started by the test itself (ping.exe) so that real
/// termination can be exercised without touching any existing process on the machine.
/// </summary>
public sealed class ProcessTerminationSecurityTests
{
    private static readonly string PingPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "PING.EXE");

    private static Process StartDisposableChild()
    {
        var process = Process.Start(new ProcessStartInfo(PingPath, "-n 120 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        return process;
    }

    // Process.MainModule can be null right after start (module list not loaded yet), so use the launched path.
    private static ProcessInfo Describe(Process process) => Fixtures.Process(
        "PING.EXE", PingPath, pid: process.Id, createTime: process.StartTime.ToFileTime());

    private static TerminationRequest Request(ProcessIdentity identity) => new()
    {
        Target = new TerminationTarget(identity, "PING.EXE", ProcessClassification.SafeToReview, RiskLevel.Low),
        Origin = ActionOrigin.User,
        UserConfirmed = true,
    };

    [Fact]
    public async Task Terminator_refuses_when_creation_time_does_not_match_pid_reuse_guard()
    {
        using var child = StartDisposableChild();
        try
        {
            var info = Describe(child);
            var forged = info.Identity with { CreateTimeFileTime = info.CreateTimeFileTime - 1 };
            var terminator = new ProcessTerminator(NullLogger<ProcessTerminator>.Instance);

            var result = await terminator.TerminateAsync(Request(forged), info, TestContext.Current.CancellationToken);

            Assert.Equal(ActionOutcome.Rejected, result.Outcome);
            Assert.False(child.HasExited);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }

    [Fact]
    public async Task Terminator_refuses_when_executable_path_does_not_match()
    {
        using var child = StartDisposableChild();
        try
        {
            var info = Describe(child);
            var forged = info.Identity with { ExecutablePath = @"C:\Windows\System32\notepad.exe" };
            var result = await new ProcessTerminator(NullLogger<ProcessTerminator>.Instance).TerminateAsync(Request(forged), info, TestContext.Current.CancellationToken);

            Assert.Equal(ActionOutcome.Rejected, result.Outcome);
            Assert.False(child.HasExited);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }

    [Fact]
    public async Task Terminator_ends_the_exact_process_and_verifies_exit()
    {
        using var child = StartDisposableChild();
        var info = Describe(child);
        var result = await new ProcessTerminator(NullLogger<ProcessTerminator>.Instance).TerminateAsync(Request(info.Identity), info, TestContext.Current.CancellationToken);

        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
        Assert.True(child.WaitForExit(5000));
    }

    [Fact]
    public async Task Terminator_reports_already_exited_processes_without_failing()
    {
        using var child = StartDisposableChild();
        var info = Describe(child);
        child.Kill();
        child.WaitForExit(5000);

        var result = await new ProcessTerminator(NullLogger<ProcessTerminator>.Instance).TerminateAsync(Request(info.Identity), info, TestContext.Current.CancellationToken);
        Assert.NotEqual(ActionOutcome.Succeeded, result.Outcome);
    }
}

public sealed class PrivilegeAndInteropSecurityTests
{
    private static readonly string[] ForbiddenEntryPoints =
    [
        "AdjustTokenPrivileges", "LookupPrivilegeValueW", "LookupPrivilegeValue", "CreateProcessAsUserW", "CreateProcessWithTokenW",
        "ImpersonateLoggedOnUser", "SetTokenInformation", "ChangeServiceConfigW", "ControlService", "DeleteService", "StartServiceW",
        "WinExec", "ShellExecuteW", "ShellExecuteExW", "CreateRemoteThread", "WriteProcessMemory", "NtTerminateProcess",
    ];

    private static IEnumerable<Assembly> ProductAssemblies() =>
    [
        typeof(Vyron.Core.Models.ProcessInfo).Assembly,
        typeof(Vyron.SystemMonitor.ProcessScanner).Assembly,
        typeof(Vyron.Security.SafetyPolicy).Assembly,
        typeof(Vyron.AI.Models.ModelManager).Assembly,
        typeof(Vyron.Optimizer.ProcessTerminator).Assembly,
        typeof(Vyron.Infrastructure.AppPaths).Assembly,
    ];

    [Fact]
    public void No_product_assembly_imports_privilege_escalation_or_service_control_apis()
    {
        var imports = ProductAssemblies()
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(m => m.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.EntryPoint ?? m.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.NotEmpty(imports);
        Assert.Empty(imports.Intersect(ForbiddenEntryPoints, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Termination_requests_only_minimal_process_access_rights()
    {
        var type = typeof(ProcessTerminator).Assembly.GetType("Vyron.Optimizer.Native.TerminationNative")!;
        var access = (uint)type.GetField("TerminationAccess", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        const uint PROCESS_TERMINATE = 0x0001, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, SYNCHRONIZE = 0x00100000;
        Assert.Equal(PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, access);
    }

    [Fact]
    public void Service_scanner_requests_only_read_rights()
    {
        var type = typeof(Vyron.SystemMonitor.ServiceScanner).Assembly.GetType("Vyron.SystemMonitor.Native.ScmNative")!;
        uint Field(string name) => (uint)type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        Assert.Equal(0x0001u, Field("SC_MANAGER_CONNECT"));
        Assert.Equal(0x0004u, Field("SC_MANAGER_ENUMERATE_SERVICE"));
        Assert.Equal(0x0001u, Field("SERVICE_QUERY_CONFIG"));
    }

    [Fact]
    public void Desktop_manifest_runs_as_invoker()
    {
        var manifest = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Vyron.Desktop", "app.manifest"));
        Assert.Contains("level=\"asInvoker\"", manifest);
        Assert.DoesNotContain("requireAdministrator", manifest);
        Assert.DoesNotContain("uiAccess=\"true\"", manifest);
    }

    [Fact]
    public void Ai_assembly_has_no_process_or_shell_execution_capability()
    {
        var ai = typeof(Vyron.AI.Models.ModelManager).Assembly;
        var referenced = ai.GetReferencedAssemblies().Select(a => a.Name).ToList();
        Assert.DoesNotContain("Vyron.Optimizer", referenced);
        Assert.DoesNotContain("System.Management.Automation", referenced);
        Assert.DoesNotContain(ai.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)),
            m => m.Attributes.HasFlag(MethodAttributes.PinvokeImpl));
    }

    internal static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Vyron.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}

public sealed class PathValidationTests
{
    private readonly PathValidator _paths = new();

    [Theory]
    [InlineData("Qwen3-1.7B-Q4_K_M.gguf", true)]
    [InlineData("model.gguf", true)]
    [InlineData("..\\evil.gguf", false)]
    [InlineData("../evil.gguf", false)]
    [InlineData("a..b.gguf", false)]
    [InlineData("C:\\Windows\\evil.gguf", false)]
    [InlineData("CON.gguf", false)]
    [InlineData("nul", false)]
    [InlineData("", false)]
    [InlineData(".hidden", false)]
    public void Safe_file_names(string name, bool expected) => Assert.Equal(expected, _paths.IsSafeFileName(name));

    [Fact]
    public void Directory_containment_rejects_traversal()
    {
        var root = Path.Combine(Path.GetTempPath(), "vyron-root");
        Assert.True(_paths.IsWithinDirectory(Path.Combine(root, "a", "b.gguf"), root));
        Assert.False(_paths.IsWithinDirectory(Path.Combine(root, "..", "outside.gguf"), root));
        Assert.False(_paths.IsWithinDirectory(root + "-sibling\\x.gguf", root));
    }

    [Theory]
    [InlineData(@"C:\Program Files\App\app.exe", true)]
    [InlineData(@"\\server\share\app.exe", false)]
    [InlineData(@"relative\app.exe", false)]
    [InlineData(@"C:\Program Files\App\app.dll", false)]
    public void Executable_path_normalization(string input, bool valid) => Assert.Equal(valid, _paths.NormalizeExecutablePath(input) is not null);

    [Theory]
    [InlineData("app.exe", true)]
    [InlineData("My App.exe", true)]
    [InlineData(@"C:\Tools\tool.exe", true)]
    [InlineData("app*.exe", false)]
    [InlineData("app", false)]
    [InlineData(@"\\server\x.exe", false)]
    public void Application_rules_are_validated(string input, bool valid)
    {
        Assert.Equal(valid, ApplicationRuleValidator.TryCreate(ApplicationRuleKind.Protected, input, _paths, out var rule, out _));
        Assert.Equal(valid, rule is not null);
    }

    [Fact]
    public void Excluding_a_critical_windows_process_is_refused()
    {
        Assert.False(ApplicationRuleValidator.TryCreate(ApplicationRuleKind.Excluded, "lsass.exe", _paths, out _, out var error));
        Assert.NotNull(error);
    }
}
