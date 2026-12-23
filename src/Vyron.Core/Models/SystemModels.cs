namespace Vyron.Core.Models;

public sealed record SystemMetricsSample
{
    public required DateTimeOffset Timestamp { get; init; }
    public double CpuPercent { get; init; }
    public long MemoryTotalBytes { get; init; }
    public long MemoryAvailableBytes { get; init; }
    public long MemoryUsedBytes => MemoryTotalBytes - MemoryAvailableBytes;
    public double MemoryUsedPercent => MemoryTotalBytes == 0 ? 0 : MemoryUsedBytes * 100d / MemoryTotalBytes;
    /// <summary>File cache size reported by Windows. Cached memory is reclaimable and is not "wasted".</summary>
    public long SystemCacheBytes { get; init; }
    public long CommitTotalBytes { get; init; }
    public long CommitLimitBytes { get; init; }
    /// <summary>Physical disk active time (100 - % idle). Null when performance counters are unavailable.</summary>
    public double? DiskActivePercent { get; init; }
    public double? DiskReadBytesPerSec { get; init; }
    public double? DiskWriteBytesPerSec { get; init; }
    public int ProcessCount { get; init; }
    public int ThreadCount { get; init; }
    public int HandleCount { get; init; }
    public TimeSpan Uptime { get; init; }
    public int LogicalProcessorCount { get; init; }
}

public sealed record SystemInfo(
    string OperatingSystem,
    string OsVersion,
    int OsBuild,
    string ProcessorName,
    int LogicalProcessors,
    long TotalMemoryBytes,
    IReadOnlyList<string> GraphicsAdapters,
    bool IsElevated,
    string Architecture);

public sealed record MemoryAvailability(long TotalBytes, long AvailableBytes);
