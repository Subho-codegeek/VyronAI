using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.SystemMonitor.Native;

namespace Vyron.SystemMonitor;

/// <summary>
/// Collects a full process inventory. One kernel snapshot provides resource counters for every process;
/// paths and file metadata are cached; signature verification is cached by the verifier.
/// </summary>
public sealed class ProcessScanner : IProcessScanner, IDisposable
{
    // Processes that launch unrelated programs; ancestry walks stop here so that everything started
    // from the shell or by a service host is not treated as part of an "active application".
    private static readonly HashSet<string> AncestryBoundaries = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "sihost.exe", "svchost.exe", "services.exe", "wininit.exe", "winlogon.exe",
        "userinit.exe", "smss.exe", "csrss.exe", "System", "RuntimeBroker.exe", "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe", "dllhost.exe", "taskhostw.exe", "taskeng.exe", "ApplicationFrameHost.exe",
    };

    private readonly SystemProcessReader _reader = new();
    private readonly ProcessMetadataCache _metadata = new();
    private readonly ISignatureVerifier _signatures;
    private readonly IServiceScanner _services;
    private readonly ISystemMetricsProvider _metrics;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly AudioSessionInspector _audio;
    private readonly ILogger<ProcessScanner> _logger;
    private readonly Lock _sampleLock = new();
    private Dictionary<(int, long), (long Cpu, long Read, long Write)>? _lastSample;
    private long _lastSampleTimestamp;

    public ProcessScanner(
        ISignatureVerifier signatures,
        IServiceScanner services,
        ISystemMetricsProvider metrics,
        ISystemInfoProvider systemInfo,
        ILogger<ProcessScanner> logger)
    {
        _signatures = signatures;
        _services = services;
        _metrics = metrics;
        _systemInfo = systemInfo;
        _logger = logger;
        _audio = new AudioSessionInspector(logger);
    }

    public Task<ProcessScanResult> ScanAsync(ScanOptions options, CancellationToken cancellationToken) =>
        Task.Run(() => Scan(options, cancellationToken), cancellationToken);

    private ProcessScanResult Scan(ScanOptions options, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        Dictionary<(int, long), (long Cpu, long Read, long Write)>? baseline = null;
        double elapsedSeconds = 0;
        List<RawProcess> current;
        long currentTimestamp;
        SystemMetricsSample metrics;

        if (options.SampleWindow > TimeSpan.Zero)
        {
            _metrics.Sample();
            var start = Stopwatch.GetTimestamp();
            var first = _reader.Read();
            if (cancellationToken.WaitHandle.WaitOne(options.SampleWindow))
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            currentTimestamp = Stopwatch.GetTimestamp();
            current = _reader.Read();
            metrics = _metrics.Sample();
            baseline = ToSampleMap(first);
            elapsedSeconds = Stopwatch.GetElapsedTime(start, currentTimestamp).TotalSeconds;
        }
        else
        {
            currentTimestamp = Stopwatch.GetTimestamp();
            current = _reader.Read();
            metrics = _metrics.Sample();
            lock (_sampleLock)
            {
                if (_lastSample is not null)
                {
                    baseline = _lastSample;
                    elapsedSeconds = Stopwatch.GetElapsedTime(_lastSampleTimestamp, currentTimestamp).TotalSeconds;
                }
            }
        }

        lock (_sampleLock)
        {
            _lastSample = ToSampleMap(current);
            _lastSampleTimestamp = currentTimestamp;
        }

        cancellationToken.ThrowIfCancellationRequested();

        current.RemoveAll(p => p.ProcessId == 0);
        var byPid = new Dictionary<int, RawProcess>(current.Count);
        foreach (var p in current)
        {
            byPid[p.ProcessId] = p;
        }

        var windows = SafeCapture(WindowInspector.Capture, new WindowSnapshot(), "window enumeration");
        var serviceMap = options.IncludeServices
            ? SafeCapture(_services.GetRunningServiceProcessMap, new Dictionary<int, IReadOnlyList<string>>(), "service map")
            : new Dictionary<int, IReadOnlyList<string>>();
        var audio = options.IncludeAudioSessions
            ? SafeCapture(_audio.GetActiveAudioProcessIds, [], "audio sessions")
            : [];

        var (childOfActive, supportsActive) = ComputeAncestry(byPid, windows.VisibleWindowPids);

        var paths = new Dictionary<int, ProcessPathInfo>(current.Count);
        foreach (var p in current)
        {
            paths[p.ProcessId] = _metadata.GetPath(p.ProcessId, p.CreateTime);
        }
        _metadata.Prune(current.Select(p => (p.ProcessId, p.CreateTime)));

        var distinctPaths = paths.Values
            .Select(v => v.Path)
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToList();

        var fileMetadata = new Dictionary<string, FileMetadata>(StringComparer.OrdinalIgnoreCase);
        if (options.IncludeFileMetadata)
        {
            foreach (var path in distinctPaths)
            {
                fileMetadata[path] = _metadata.GetFileMetadata(path);
            }
        }

        var signatures = new System.Collections.Concurrent.ConcurrentDictionary<string, SignatureInfo>(StringComparer.OrdinalIgnoreCase);
        if (options.IncludeSignatures)
        {
            Parallel.ForEach(
                distinctPaths,
                new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) },
                path => signatures[path] = _signatures.SafeVerify(path));
        }

        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        var processorCount = Math.Max(1, Environment.ProcessorCount);
        var currentSession = _systemInfo.CurrentSessionId;
        var ownPid = Environment.ProcessId;
        var restricted = 0;
        var processes = new List<ProcessInfo>(current.Count);

        foreach (var raw in current)
        {
            var pathInfo = paths[raw.ProcessId];
            var path = pathInfo.Path;
            if (pathInfo.AccessRestricted)
            {
                restricted++;
            }

            var meta = path is not null && fileMetadata.TryGetValue(path, out var m) ? m : null;
            var signature = path is not null && signatures.TryGetValue(path, out var s) ? s : SignatureInfo.NotChecked;

            double cpu = 0, ioRead = 0, ioWrite = 0;
            var hasSample = false;
            if (baseline is not null && elapsedSeconds > 0.05 && baseline.TryGetValue((raw.ProcessId, raw.CreateTime), out var prev))
            {
                hasSample = true;
                var cpuDelta = Math.Max(0, raw.CpuTime100ns - prev.Cpu);
                cpu = Math.Clamp(cpuDelta / (elapsedSeconds * 10_000_000d * processorCount) * 100d, 0, 100);
                ioRead = Math.Max(0, raw.ReadTransferBytes - prev.Read) / elapsedSeconds;
                ioWrite = Math.Max(0, raw.WriteTransferBytes - prev.Write) / elapsedSeconds;
            }

            var underWindows = path is not null && path.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase);
            var isWindowsComponent = underWindows && (signature.State == SignatureState.NotChecked || signature.IsMicrosoft);

            childOfActive.TryGetValue(raw.ProcessId, out var activeParentName);
            supportsActive.TryGetValue(raw.ProcessId, out var supportedName);
            var parentName = TryGetValidParent(byPid, raw, out var parentRaw) ? parentRaw.Name : null;

            processes.Add(new ProcessInfo
            {
                ProcessId = raw.ProcessId,
                ParentProcessId = raw.ParentProcessId,
                ParentProcessName = parentName,
                Name = raw.Name,
                ExecutablePath = path,
                Description = meta?.Description,
                ProductName = meta?.ProductName,
                CompanyName = meta?.CompanyName,
                FileVersion = meta?.FileVersion,
                Signature = signature,
                CreateTimeFileTime = raw.CreateTime,
                StartTime = raw.CreateTime > 0 ? DateTimeOffset.FromFileTime(raw.CreateTime) : null,
                BasePriority = raw.BasePriority,
                SessionId = raw.SessionId,
                ThreadCount = raw.ThreadCount,
                HandleCount = raw.HandleCount,
                WorkingSetBytes = raw.WorkingSet,
                PrivateBytes = raw.PrivateBytes,
                TotalCpuTime100ns = raw.CpuTime100ns,
                CpuPercent = cpu,
                IoReadBytesPerSec = ioRead,
                IoWriteBytesPerSec = ioWrite,
                HasCpuSample = hasSample,
                HasVisibleWindow = windows.VisibleWindowPids.Contains(raw.ProcessId),
                IsForeground = windows.ForegroundPid == raw.ProcessId,
                IsResponding = !windows.HungPids.Contains(raw.ProcessId),
                IsChildOfActiveApplication = activeParentName is not null,
                SupportsActiveApplication = supportedName is not null,
                ActiveApplicationName = activeParentName ?? supportedName,
                HasActiveAudio = audio.Contains(raw.ProcessId),
                ServiceNames = serviceMap.TryGetValue(raw.ProcessId, out var svc) ? svc : [],
                IsInCurrentSession = raw.SessionId == currentSession,
                IsAccessRestricted = pathInfo.AccessRestricted,
                IsWindowsComponent = isWindowsComponent,
                IsCurrentProcess = raw.ProcessId == ownPid,
            });
        }

        stopwatch.Stop();
        return new ProcessScanResult
        {
            Timestamp = DateTimeOffset.Now,
            Processes = processes,
            Metrics = metrics with { ProcessCount = processes.Count },
            Duration = stopwatch.Elapsed,
            AccessRestrictedCount = restricted,
            IsElevated = _systemInfo.IsElevated,
            IncludesSignatures = options.IncludeSignatures,
        };
    }

    /// <summary>
    /// Determines, for every process, whether it descends from a windowed application (e.g. browser
    /// renderers) or is an ancestor of one (e.g. a launcher hosting a running game).
    /// </summary>
    internal static (Dictionary<int, string> ChildOfActive, Dictionary<int, string> SupportsActive) ComputeAncestry(
        IReadOnlyDictionary<int, RawProcess> byPid, IReadOnlySet<int> windowedPids)
    {
        var childOfActive = new Dictionary<int, string>();
        var supportsActive = new Dictionary<int, string>();

        foreach (var pid in windowedPids)
        {
            if (!byPid.TryGetValue(pid, out var windowed))
            {
                continue;
            }
            var node = windowed;
            for (var depth = 0; depth < 12; depth++)
            {
                if (!TryGetValidParent(byPid, node, out var parent) || AncestryBoundaries.Contains(parent.Name))
                {
                    break;
                }
                supportsActive.TryAdd(parent.ProcessId, windowed.Name);
                node = parent;
            }
        }

        foreach (var process in byPid.Values)
        {
            if (windowedPids.Contains(process.ProcessId))
            {
                continue;
            }
            var node = process;
            for (var depth = 0; depth < 12; depth++)
            {
                if (!TryGetValidParent(byPid, node, out var parent) || AncestryBoundaries.Contains(parent.Name))
                {
                    break;
                }
                if (windowedPids.Contains(parent.ProcessId))
                {
                    childOfActive[process.ProcessId] = parent.Name;
                    break;
                }
                node = parent;
            }
        }

        return (childOfActive, supportsActive);
    }

    private static bool TryGetValidParent(IReadOnlyDictionary<int, RawProcess> byPid, RawProcess child, out RawProcess parent)
    {
        // A parent created after the child means the parent PID has been reused by an unrelated process.
        if (child.ParentProcessId != child.ProcessId
            && byPid.TryGetValue(child.ParentProcessId, out parent)
            && parent.CreateTime <= child.CreateTime)
        {
            return true;
        }
        parent = default;
        return false;
    }

    private static Dictionary<(int, long), (long Cpu, long Read, long Write)> ToSampleMap(List<RawProcess> processes)
    {
        var map = new Dictionary<(int, long), (long, long, long)>(processes.Count);
        foreach (var p in processes)
        {
            map[(p.ProcessId, p.CreateTime)] = (p.CpuTime100ns, p.ReadTransferBytes, p.WriteTransferBytes);
        }
        return map;
    }

    private T SafeCapture<T>(Func<T> capture, T fallback, string what)
    {
        try
        {
            return capture();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect {What}; continuing without it", what);
            return fallback;
        }
    }

    public void Dispose() => _reader.Dispose();
}
