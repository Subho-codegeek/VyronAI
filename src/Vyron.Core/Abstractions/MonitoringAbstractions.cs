using Vyron.Core.Models;

namespace Vyron.Core.Abstractions;

public sealed record ScanOptions
{
    public bool IncludeSignatures { get; init; } = true;
    public bool IncludeFileMetadata { get; init; } = true;
    public bool IncludeAudioSessions { get; init; } = true;
    public bool IncludeServices { get; init; } = true;
    /// <summary>Interval between the two samples used to compute per-process CPU and I/O rates.</summary>
    public TimeSpan SampleWindow { get; init; } = TimeSpan.FromMilliseconds(1500);

    public static ScanOptions Quick { get; } = new()
    {
        IncludeSignatures = false,
        IncludeAudioSessions = false,
        IncludeServices = false,
        SampleWindow = TimeSpan.Zero,
    };

    public static ScanOptions Full { get; } = new();
}

/// <summary>Enumerates processes. Implementations must tolerate access-denied and vanished processes.</summary>
public interface IProcessScanner
{
    Task<ProcessScanResult> ScanAsync(ScanOptions options, CancellationToken cancellationToken);
}

/// <summary>Stateful system-wide sampler. Rates are computed from the delta to the previous call.</summary>
public interface ISystemMetricsProvider
{
    SystemMetricsSample Sample();
    MemoryAvailability GetMemory();
}

public interface ISystemInfoProvider
{
    bool IsElevated { get; }
    int CurrentSessionId { get; }
    Task<SystemInfo> GetSystemInfoAsync(CancellationToken cancellationToken);
}

public interface IStartupScanner
{
    Task<IReadOnlyList<StartupEntry>> ScanAsync(CancellationToken cancellationToken);
}

public interface IServiceScanner
{
    Task<IReadOnlyList<ServiceInfo>> ScanAsync(CancellationToken cancellationToken);
    /// <summary>Fast PID to service-name map for running services.</summary>
    IReadOnlyDictionary<int, IReadOnlyList<string>> GetRunningServiceProcessMap();
}

public interface ISignatureVerifier
{
    /// <summary>Verifies Authenticode (embedded or catalog) signature offline. Never throws.</summary>
    SignatureInfo Verify(string filePath);
}

/// <summary>Live monitoring loop that only runs while there is at least one subscriber.</summary>
public interface IMonitoringService
{
    event EventHandler<SystemMetricsSample>? SampleCollected;
    IReadOnlyList<SystemMetricsSample> History { get; }
    SystemMetricsSample? Latest { get; }
    IDisposable Subscribe(string reason);
}
