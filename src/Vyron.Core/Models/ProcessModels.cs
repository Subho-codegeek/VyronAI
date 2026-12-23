namespace Vyron.Core.Models;

/// <summary>
/// Stable identity of a process instance. PIDs are reused by Windows, so a PID alone is never
/// sufficient to target a process; the kernel creation time and image path must also match.
/// </summary>
public readonly record struct ProcessIdentity(int ProcessId, long CreateTimeFileTime, string? ExecutablePath)
{
    public bool Matches(ProcessIdentity other) =>
        ProcessId == other.ProcessId
        && CreateTimeFileTime == other.CreateTimeFileTime
        && string.Equals(ExecutablePath ?? string.Empty, other.ExecutablePath ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"PID {ProcessId} @ {CreateTimeFileTime}";
}

public enum SignatureState
{
    NotChecked,
    Valid,
    NotSigned,
    Invalid,
    Unavailable,
}

public sealed record SignatureInfo(SignatureState State, string? SignerName, bool IsCatalogSigned)
{
    public static SignatureInfo NotChecked { get; } = new(SignatureState.NotChecked, null, false);
    public static SignatureInfo Unavailable { get; } = new(SignatureState.Unavailable, null, false);

    public bool IsValid => State == SignatureState.Valid;

    public bool IsMicrosoft =>
        IsValid && SignerName is not null && SignerName.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase);

    public bool IsMicrosoftWindows =>
        IsValid && SignerName is not null
        && (SignerName.Equals("Microsoft Windows", StringComparison.OrdinalIgnoreCase)
            || SignerName.Equals("Microsoft Windows Publisher", StringComparison.OrdinalIgnoreCase)
            || SignerName.Equals("Microsoft Windows Production PCA 2011", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Immutable snapshot of a single process at a point in time.</summary>
public sealed class ProcessInfo
{
    public required int ProcessId { get; init; }
    public int ParentProcessId { get; init; }
    /// <summary>Name of the parent process when the parent is still running (PID reuse checked).</summary>
    public string? ParentProcessName { get; init; }
    public required string Name { get; init; }
    public string? ExecutablePath { get; init; }
    public string? Description { get; init; }
    public string? ProductName { get; init; }
    public string? CompanyName { get; init; }
    public string? FileVersion { get; init; }
    public SignatureInfo Signature { get; init; } = SignatureInfo.NotChecked;

    public long CreateTimeFileTime { get; init; }
    public DateTimeOffset? StartTime { get; init; }
    public int BasePriority { get; init; }
    public int SessionId { get; init; }
    public int ThreadCount { get; init; }
    public int HandleCount { get; init; }

    public long WorkingSetBytes { get; init; }
    public long PrivateBytes { get; init; }
    public long TotalCpuTime100ns { get; init; }

    /// <summary>CPU usage over the last sampling interval, as a percentage of total system capacity.</summary>
    public double CpuPercent { get; init; }
    /// <summary>All I/O (file, device and network) read rate. Windows does not expose disk-only per-process counters cheaply.</summary>
    public double IoReadBytesPerSec { get; init; }
    public double IoWriteBytesPerSec { get; init; }
    public bool HasCpuSample { get; init; }

    public bool HasVisibleWindow { get; init; }
    public bool IsForeground { get; init; }
    public bool IsResponding { get; init; } = true;
    public bool IsChildOfActiveApplication { get; init; }
    public bool SupportsActiveApplication { get; init; }
    /// <summary>Name of the windowed application this process belongs to or supports, if any.</summary>
    public string? ActiveApplicationName { get; init; }
    public bool HasActiveAudio { get; init; }

    public IReadOnlyList<string> ServiceNames { get; init; } = [];
    public bool HostsServices => ServiceNames.Count > 0;

    public bool IsInCurrentSession { get; init; }
    public bool IsAccessRestricted { get; init; }
    public bool IsWindowsComponent { get; init; }
    public bool IsCurrentProcess { get; init; }

    public bool IsBackground => !HasVisibleWindow;
    public double WorkingSetMb => WorkingSetBytes / 1024d / 1024d;
    public double PrivateMb => PrivateBytes / 1024d / 1024d;
    public double IoTotalBytesPerSec => IoReadBytesPerSec + IoWriteBytesPerSec;

    public TimeSpan? Uptime(DateTimeOffset now) => StartTime is { } s ? now - s : null;

    public ProcessIdentity Identity => new(ProcessId, CreateTimeFileTime, ExecutablePath);

    /// <summary>Publisher as best known: verified signer first, then the version resource company name.</summary>
    public string? Publisher => Signature.IsValid && !string.IsNullOrWhiteSpace(Signature.SignerName)
        ? Signature.SignerName
        : CompanyName;
}

public sealed class ProcessScanResult
{
    public required DateTimeOffset Timestamp { get; init; }
    public required IReadOnlyList<ProcessInfo> Processes { get; init; }
    public required SystemMetricsSample Metrics { get; init; }
    public TimeSpan Duration { get; init; }
    public int AccessRestrictedCount { get; init; }
    public bool IsElevated { get; init; }
    public bool IncludesSignatures { get; init; }
}
