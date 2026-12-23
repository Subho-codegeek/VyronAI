using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.SystemMonitor;

/// <summary>Hardware and OS inventory (via WMI, queried once and cached) plus privilege information.</summary>
public sealed class SystemInfoProvider : ISystemInfoProvider
{
    private readonly ILogger<SystemInfoProvider> _logger;
    private readonly Lazy<bool> _isElevated;
    private readonly Lazy<int> _sessionId;
    private Task<SystemInfo>? _cached;

    public SystemInfoProvider(ILogger<SystemInfoProvider> logger)
    {
        _logger = logger;
        _isElevated = new Lazy<bool>(() =>
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        });
        _sessionId = new Lazy<int>(() =>
        {
            using var self = Process.GetCurrentProcess();
            return self.SessionId;
        });
    }

    public bool IsElevated => _isElevated.Value;

    public int CurrentSessionId => _sessionId.Value;

    public Task<SystemInfo> GetSystemInfoAsync(CancellationToken cancellationToken) =>
        _cached ??= Task.Run(Query, CancellationToken.None);

    private SystemInfo Query()
    {
        var os = RuntimeInformation.OSDescription;
        var version = Environment.OSVersion.Version.ToString();
        var build = Environment.OSVersion.Version.Build;
        var cpu = "Unknown processor";
        var gpus = new List<string>();

        try
        {
            using (var searcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber FROM Win32_OperatingSystem"))
            {
                foreach (var item in searcher.Get())
                {
                    using (item)
                    {
                        os = item["Caption"]?.ToString()?.Trim() ?? os;
                        version = item["Version"]?.ToString() ?? version;
                        if (int.TryParse(item["BuildNumber"]?.ToString(), out var b))
                        {
                            build = b;
                        }
                    }
                }
            }

            using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor"))
            {
                foreach (var item in searcher.Get())
                {
                    using (item)
                    {
                        cpu = item["Name"]?.ToString()?.Trim() ?? cpu;
                    }
                }
            }

            using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
            {
                foreach (var item in searcher.Get())
                {
                    using (item)
                    {
                        if (item["Name"]?.ToString() is { Length: > 0 } name)
                        {
                            gpus.Add(name.Trim());
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "WMI hardware inventory unavailable; using fallback values");
        }

        var status = new Native.NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.NativeMethods.MEMORYSTATUSEX>() };
        Native.NativeMethods.GlobalMemoryStatusEx(ref status);

        return new SystemInfo(
            os, version, build, cpu, Environment.ProcessorCount, (long)status.ullTotalPhys, gpus, IsElevated,
            RuntimeInformation.OSArchitecture.ToString());
    }
}
