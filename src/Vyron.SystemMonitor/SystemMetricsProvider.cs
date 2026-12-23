using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using static Vyron.SystemMonitor.Native.NativeMethods;

namespace Vyron.SystemMonitor;

/// <summary>
/// System-wide CPU, memory and disk sampling using GetSystemTimes, GlobalMemoryStatusEx,
/// GetPerformanceInfo and the PhysicalDisk performance counters.
/// </summary>
public sealed class SystemMetricsProvider : ISystemMetricsProvider, IDisposable
{
    private readonly ILogger<SystemMetricsProvider> _logger;
    private readonly Lock _lock = new();
    private long _prevIdle, _prevKernel, _prevUser;
    private bool _hasPrev;
    private double _lastCpu;
    private DiskCounters? _disk;
    private bool _diskUnavailable;

    public SystemMetricsProvider(ILogger<SystemMetricsProvider> logger) => _logger = logger;

    public MemoryAvailability GetMemory()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status)
            ? new MemoryAvailability((long)status.ullTotalPhys, (long)status.ullAvailPhys)
            : new MemoryAvailability(0, 0);
    }

    public SystemMetricsSample Sample()
    {
        lock (_lock)
        {
            var cpu = SampleCpu();
            var memory = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
            GlobalMemoryStatusEx(ref memory);

            long cache = 0, commitTotal = 0, commitLimit = 0;
            int processes = 0, threads = 0, handles = 0;
            if (GetPerformanceInfo(out var perf, (uint)System.Runtime.InteropServices.Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
            {
                var page = (long)perf.PageSize;
                cache = (long)perf.SystemCache * page;
                commitTotal = (long)perf.CommitTotal * page;
                commitLimit = (long)perf.CommitLimit * page;
                processes = (int)perf.ProcessCount;
                threads = (int)perf.ThreadCount;
                handles = (int)perf.HandleCount;
            }

            var (diskActive, diskRead, diskWrite) = SampleDisk();

            return new SystemMetricsSample
            {
                Timestamp = DateTimeOffset.Now,
                CpuPercent = cpu,
                MemoryTotalBytes = (long)memory.ullTotalPhys,
                MemoryAvailableBytes = (long)memory.ullAvailPhys,
                SystemCacheBytes = cache,
                CommitTotalBytes = commitTotal,
                CommitLimitBytes = commitLimit,
                DiskActivePercent = diskActive,
                DiskReadBytesPerSec = diskRead,
                DiskWriteBytesPerSec = diskWrite,
                ProcessCount = processes,
                ThreadCount = threads,
                HandleCount = handles,
                Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
                LogicalProcessorCount = Environment.ProcessorCount,
            };
        }
    }

    private double SampleCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return _lastCpu;
        }

        if (_hasPrev)
        {
            var idleDelta = idle - _prevIdle;
            var total = (kernel - _prevKernel) + (user - _prevUser);
            if (total > 0)
            {
                // Kernel time includes idle time.
                _lastCpu = Math.Clamp((total - idleDelta) * 100d / total, 0, 100);
            }
        }

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;
        _hasPrev = true;
        return _lastCpu;
    }

    private (double?, double?, double?) SampleDisk()
    {
        if (_diskUnavailable)
        {
            return (null, null, null);
        }

        try
        {
            _disk ??= new DiskCounters();
            var idle = _disk.IdleTime.NextValue();
            var read = _disk.ReadBytes.NextValue();
            var write = _disk.WriteBytes.NextValue();
            if (!_disk.Primed)
            {
                _disk.Primed = true;
                return (null, null, null);
            }
            return (Math.Clamp(100d - idle, 0, 100), read, write);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or FormatException)
        {
            _logger.LogWarning(ex, "Disk performance counters are unavailable; disk activity will not be reported");
            _diskUnavailable = true;
            _disk?.Dispose();
            _disk = null;
            return (null, null, null);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disk?.Dispose();
            _disk = null;
        }
    }

    private sealed class DiskCounters : IDisposable
    {
        public PerformanceCounter IdleTime { get; } = new("PhysicalDisk", "% Idle Time", "_Total", readOnly: true);
        public PerformanceCounter ReadBytes { get; } = new("PhysicalDisk", "Disk Read Bytes/sec", "_Total", readOnly: true);
        public PerformanceCounter WriteBytes { get; } = new("PhysicalDisk", "Disk Write Bytes/sec", "_Total", readOnly: true);
        public bool Primed { get; set; }

        public void Dispose()
        {
            IdleTime.Dispose();
            ReadBytes.Dispose();
            WriteBytes.Dispose();
        }
    }
}
