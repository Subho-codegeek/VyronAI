using System.Collections.Concurrent;
using System.Diagnostics;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.SystemMonitor.Native;
using static Vyron.SystemMonitor.Native.NativeMethods;

namespace Vyron.SystemMonitor;

internal sealed record FileMetadata(string? Description, string? ProductName, string? CompanyName, string? FileVersion);

internal sealed record ProcessPathInfo(string? Path, bool AccessRestricted);

/// <summary>
/// Caches per-process image paths (keyed by PID + creation time, immune to PID reuse) and per-file metadata.
/// Signature results are cached by the signature verifier itself.
/// </summary>
internal sealed unsafe class ProcessMetadataCache
{
    private readonly ConcurrentDictionary<(int Pid, long CreateTime), ProcessPathInfo> _paths = new();
    private readonly ConcurrentDictionary<string, FileMetadata> _files = new(StringComparer.OrdinalIgnoreCase);

    public ProcessPathInfo GetPath(int pid, long createTime)
    {
        if (pid is 0 or 4)
        {
            return new ProcessPathInfo(null, false);
        }
        return _paths.GetOrAdd((pid, createTime), static key => QueryPath(key.Pid));
    }

    public FileMetadata GetFileMetadata(string path) => _files.GetOrAdd(path, static p =>
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(p);
            return new FileMetadata(
                Clean(info.FileDescription),
                Clean(info.ProductName),
                Clean(info.CompanyName),
                Clean(info.FileVersion));
        }
        catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return new FileMetadata(null, null, null, null);
        }
    });

    /// <summary>Drops entries for processes that no longer exist.</summary>
    public void Prune(IEnumerable<(int Pid, long CreateTime)> alive)
    {
        var aliveSet = alive.ToHashSet();
        foreach (var key in _paths.Keys)
        {
            if (!aliveSet.Contains(key))
            {
                _paths.TryRemove(key, out _);
            }
        }
        if (_files.Count > 2000)
        {
            _files.Clear();
        }
    }

    private static ProcessPathInfo QueryPath(int pid)
    {
        using (var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid))
        {
            if (!handle.IsInvalid)
            {
                var path = QueryImagePath(handle);
                if (path is not null)
                {
                    return new ProcessPathInfo(path, false);
                }
            }
        }

        // Fall back to the handle-less query so protected/elevated processes can still be identified.
        var ntPath = SystemProcessReader.QueryImagePathWithoutHandle(pid);
        return new ProcessPathInfo(DevicePathConverter.ToDosPath(ntPath), true);
    }

    internal static string? QueryImagePath(Microsoft.Win32.SafeHandles.SafeProcessHandle handle)
    {
        const int capacity = 1024;
        var buffer = stackalloc char[capacity];
        uint size = capacity;
        return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim().Replace('\0', ' ');
        return trimmed.Length > 200 ? trimmed[..200] : trimmed;
    }
}

internal static class SignatureCacheExtensions
{
    public static SignatureInfo SafeVerify(this ISignatureVerifier verifier, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return SignatureInfo.Unavailable;
        }
        try
        {
            return verifier.Verify(path);
        }
        catch
        {
            return SignatureInfo.Unavailable;
        }
    }
}
