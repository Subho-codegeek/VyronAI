using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Security;
using Vyron.SystemMonitor;
using Vyron.SystemMonitor.Native;
using Vyron.Tests.TestSupport;

namespace Vyron.Tests.Integration;

/// <summary>Read-only integration tests against the real Windows APIs of the test machine.</summary>
public sealed class SystemMonitorIntegrationTests
{
    [Fact]
    public void SystemProcessInformation_layout_matches_Windows_x64()
    {
        Assert.Equal(256, Marshal.SizeOf<NativeMethods.SYSTEM_PROCESS_INFORMATION>());
    }

    [Fact]
    public async Task Quick_scan_finds_current_process_with_identity()
    {
        var (scanner, _, _) = Fixtures.RealScanner();
        using (scanner)
        {
            var result = await scanner.ScanAsync(ScanOptions.Quick, TestContext.Current.CancellationToken);
            var self = Assert.Single(result.Processes, p => p.ProcessId == Environment.ProcessId);

            Assert.True(self.IsCurrentProcess);
            Assert.Equal(Environment.ProcessPath, self.ExecutablePath, ignoreCase: true);
            Assert.True(self.CreateTimeFileTime > 0);
            Assert.True(self.WorkingSetBytes > 0);
            Assert.Contains(result.Processes, p => p.ProcessId == 4 && p.Name == "System");
            Assert.DoesNotContain(result.Processes, p => p.ProcessId == 0);
            Assert.True(result.Metrics.MemoryTotalBytes > 0);
        }
    }

    [Fact]
    public async Task Process_creation_time_matches_kernel_value()
    {
        var (scanner, _, _) = Fixtures.RealScanner();
        using (scanner)
        {
            var result = await scanner.ScanAsync(ScanOptions.Quick, TestContext.Current.CancellationToken);
            var self = result.Processes.Single(p => p.ProcessId == Environment.ProcessId);
            using var current = Process.GetCurrentProcess();
            Assert.Equal(current.StartTime.ToFileTime(), self.CreateTimeFileTime);
        }
    }

    [Fact]
    public async Task Full_scan_samples_cpu_and_identifies_inaccessible_system_processes()
    {
        var (scanner, _, _) = Fixtures.RealScanner();
        using (scanner)
        {
            var result = await scanner.ScanAsync(ScanOptions.Full with { SampleWindow = TimeSpan.FromMilliseconds(500) }, TestContext.Current.CancellationToken);

            Assert.True(result.IncludesSignatures);
            Assert.All(result.Processes, p => Assert.InRange(p.CpuPercent, 0, 100));
            Assert.Contains(result.Processes, p => p.HasCpuSample);
            Assert.InRange(result.Metrics.CpuPercent, 0, 100);

            // Session-0 system processes are identified even when they cannot be opened.
            var services = result.Processes.Where(p => p.Name.Equals("services.exe", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.NotEmpty(services);
            Assert.All(services, s => Assert.EndsWith(@"\System32\services.exe", s.ExecutablePath ?? string.Empty, StringComparison.OrdinalIgnoreCase));

            // Service processes are mapped.
            Assert.Contains(result.Processes, p => p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) && p.HostsServices);
        }
    }

    [Fact]
    public async Task Safety_policy_protects_every_real_system_and_service_process()
    {
        var (scanner, _, info) = Fixtures.RealScanner();
        using (scanner)
        {
            var result = await scanner.ScanAsync(ScanOptions.Full with { SampleWindow = TimeSpan.FromMilliseconds(300) }, TestContext.Current.CancellationToken);
            var policy = Fixtures.Policy();
            var context = new SafetyContext
            {
                CurrentProcessId = Environment.ProcessId,
                CurrentSessionId = info.CurrentSessionId,
                IsElevated = info.IsElevated,
            };

            foreach (var p in result.Processes)
            {
                var safety = policy.Evaluate(p, context);
                if (p.SessionId == 0 || p.HostsServices || p.ProcessId == 4
                    || ProtectedProcessRegistry.IsCriticalName(p.Name) && ProtectedProcessRegistry.IsUnderWindowsDirectory(p.ExecutablePath))
                {
                    Assert.True(safety.IsProtected, $"{p.Name} (PID {p.ProcessId}) must be protected");
                    Assert.False(safety.IsTerminationEligible, $"{p.Name} (PID {p.ProcessId}) must not be eligible");
                }
                if (p.IsCurrentProcess)
                {
                    Assert.True(safety.IsProtected);
                }
            }
        }
    }

    [Fact]
    public void Metrics_provider_reports_memory_and_cpu()
    {
        using var metrics = new SystemMetricsProvider(NullLogger<SystemMetricsProvider>.Instance);
        metrics.Sample();
        Thread.Sleep(300);
        var sample = metrics.Sample();

        Assert.True(sample.MemoryTotalBytes > 0);
        Assert.InRange(sample.MemoryAvailableBytes, 1, sample.MemoryTotalBytes);
        Assert.InRange(sample.CpuPercent, 0, 100);
        Assert.True(sample.ProcessCount > 10);
        Assert.True(sample.Uptime > TimeSpan.Zero);
        if (sample.DiskActivePercent is { } disk)
        {
            Assert.InRange(disk, 0, 100);
        }
    }

    [Fact]
    public async Task Service_scanner_reads_services_without_modifying_them()
    {
        var scanner = new ServiceScanner(NullLogger<ServiceScanner>.Instance);
        var services = await scanner.ScanAsync(TestContext.Current.CancellationToken);

        Assert.True(services.Count > 50);
        var eventLog = Assert.Single(services, s => s.Name.Equals("EventLog", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(ServiceRunState.Running, eventLog.State);
        Assert.Equal(ServiceCategory.Critical, eventLog.Category);
        Assert.True(eventLog.ProcessId > 0);
        Assert.False(string.IsNullOrWhiteSpace(eventLog.Description));
        Assert.DoesNotContain("@", eventLog.Description![..1]);

        var map = scanner.GetRunningServiceProcessMap();
        Assert.Contains(map, kv => kv.Value.Contains("EventLog", StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Startup_scanner_enumerates_without_errors()
    {
        var (scanner, _, info) = Fixtures.RealScanner();
        using (scanner)
        {
            var startup = new StartupScanner(Fixtures.Verifier(), scanner, info, NullLogger<StartupScanner>.Instance);
            var entries = await startup.ScanAsync(TestContext.Current.CancellationToken);

            Assert.All(entries, e =>
            {
                Assert.False(string.IsNullOrEmpty(e.Id));
                Assert.False(string.IsNullOrEmpty(e.Name));
                if (e.Kind is StartupLocationKind.ScheduledTask or StartupLocationKind.RegistryRunOnce)
                {
                    Assert.False(e.CanModify);
                }
            });
            Assert.Equal(entries.Count, entries.Select(e => e.Id).Distinct().Count());
        }
    }

    [Fact]
    public void Signature_verifier_validates_catalog_signed_windows_binaries_offline()
    {
        var verifier = Fixtures.Verifier();
        var notepad = verifier.Verify(Fixtures.System32("notepad.exe"));
        var kernel = verifier.Verify(Fixtures.System32("kernel32.dll"));

        Assert.Equal(SignatureState.Valid, kernel.State);
        Assert.True(kernel.IsMicrosoft, $"Signer was '{kernel.SignerName}'");
        if (File.Exists(Fixtures.System32("notepad.exe")))
        {
            Assert.NotEqual(SignatureState.Invalid, notepad.State);
        }
    }

    [Fact]
    public void Signature_verifier_reports_unsigned_and_missing_files()
    {
        var verifier = Fixtures.Verifier();
        var temp = Path.Combine(Path.GetTempPath(), $"vyron-unsigned-{Guid.NewGuid():N}.exe");
        File.WriteAllBytes(temp, [0x4D, 0x5A, 0, 0, 1, 2, 3, 4]);
        try
        {
            Assert.NotEqual(SignatureState.Valid, verifier.Verify(temp).State);
            Assert.Equal(SignatureState.Unavailable, verifier.Verify(temp + ".missing").State);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
