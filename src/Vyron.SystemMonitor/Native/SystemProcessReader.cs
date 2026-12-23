using System.Runtime.InteropServices;
using static Vyron.SystemMonitor.Native.NativeMethods;

namespace Vyron.SystemMonitor.Native;

internal readonly record struct RawProcess(
    int ProcessId,
    int ParentProcessId,
    string Name,
    long CreateTime,
    long CpuTime100ns,
    long WorkingSet,
    long PrivateBytes,
    long ReadTransferBytes,
    long WriteTransferBytes,
    int SessionId,
    int ThreadCount,
    int HandleCount,
    int BasePriority);

/// <summary>
/// Reads all processes in a single NtQuerySystemInformation call. This does not open process handles,
/// so it works for every process regardless of privileges and is far cheaper than per-process queries.
/// </summary>
internal sealed unsafe class SystemProcessReader : IDisposable
{
    private readonly Lock _lock = new();
    private void* _buffer;
    private uint _bufferSize;

    public SystemProcessReader()
    {
        _bufferSize = 512 * 1024;
        _buffer = NativeMemory.Alloc(_bufferSize);
    }

    public List<RawProcess> Read()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_buffer is null, this);
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _bufferSize, out var needed);
                if (status == STATUS_INFO_LENGTH_MISMATCH || status == STATUS_BUFFER_TOO_SMALL)
                {
                    var newSize = Math.Max(needed + 64 * 1024, _bufferSize * 2);
                    NativeMemory.Free(_buffer);
                    _buffer = NativeMemory.Alloc(newSize);
                    _bufferSize = newSize;
                    continue;
                }

                if (status != STATUS_SUCCESS)
                {
                    throw new InvalidOperationException($"NtQuerySystemInformation failed with status 0x{status:X8}.");
                }

                return Parse((byte*)_buffer, _bufferSize);
            }

            throw new InvalidOperationException("Process list changed too quickly to be captured.");
        }
    }

    private static List<RawProcess> Parse(byte* buffer, uint size)
    {
        var list = new List<RawProcess>(400);
        uint offset = 0;
        while (offset + (uint)sizeof(SYSTEM_PROCESS_INFORMATION) <= size)
        {
            var info = (SYSTEM_PROCESS_INFORMATION*)(buffer + offset);
            var pid = (int)info->UniqueProcessId;
            string name;
            if (info->ImageName.Buffer != 0 && info->ImageName.Length > 0)
            {
                name = new string((char*)info->ImageName.Buffer, 0, info->ImageName.Length / 2);
            }
            else
            {
                name = pid == 0 ? "System Idle Process" : "System";
            }

            list.Add(new RawProcess(
                pid,
                (int)info->InheritedFromUniqueProcessId,
                name,
                info->CreateTime,
                info->UserTime + info->KernelTime,
                (long)info->WorkingSetSize,
                (long)info->PagefileUsage,
                info->ReadTransferCount,
                info->WriteTransferCount,
                (int)info->SessionId,
                (int)info->NumberOfThreads,
                (int)info->HandleCount,
                info->BasePriority));

            if (info->NextEntryOffset == 0)
            {
                break;
            }
            offset += info->NextEntryOffset;
        }
        return list;
    }

    /// <summary>Returns the NT image path for any PID without opening a handle (works for protected processes).</summary>
    public static string? QueryImagePathWithoutHandle(int processId)
    {
        const int capacity = 1024;
        var chars = stackalloc char[capacity];
        var info = new SYSTEM_PROCESS_ID_INFORMATION
        {
            ProcessId = processId,
            ImageName = new UNICODE_STRING { Length = 0, MaximumLength = capacity * 2, Buffer = (nint)chars },
        };
        var status = NtQuerySystemInformation(SystemProcessIdInformation, &info, (uint)sizeof(SYSTEM_PROCESS_ID_INFORMATION), out _);
        if (status != STATUS_SUCCESS || info.ImageName.Length == 0)
        {
            return null;
        }
        return new string(chars, 0, info.ImageName.Length / 2);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_buffer is not null)
            {
                NativeMemory.Free(_buffer);
                _buffer = null;
            }
        }
    }
}

/// <summary>Converts NT device paths (\Device\HarddiskVolume3\...) to DOS paths (C:\...).</summary>
internal static unsafe class DevicePathConverter
{
    private static Dictionary<string, string>? _map;
    private static DateTime _mapBuilt;

    public static string? ToDosPath(string? ntPath)
    {
        if (string.IsNullOrEmpty(ntPath))
        {
            return null;
        }
        if (ntPath.Length > 2 && ntPath[1] == ':')
        {
            return ntPath;
        }
        if (ntPath.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), ntPath[@"\SystemRoot\".Length..]);
        }
        if (ntPath.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return ntPath[4..];
        }

        var map = GetMap();
        foreach (var (device, drive) in map)
        {
            if (ntPath.StartsWith(device, StringComparison.OrdinalIgnoreCase)
                && ntPath.Length > device.Length && ntPath[device.Length] == '\\')
            {
                return drive + ntPath[device.Length..];
            }
        }
        return null;
    }

    private static Dictionary<string, string> GetMap()
    {
        var current = _map;
        if (current is not null && DateTime.UtcNow - _mapBuilt < TimeSpan.FromMinutes(5))
        {
            return current;
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var buffer = stackalloc char[1024];
        foreach (var drive in Environment.GetLogicalDrives())
        {
            var letter = drive.TrimEnd('\\');
            var length = NativeMethods.QueryDosDevice(letter, buffer, 1024);
            if (length > 0)
            {
                var target = new string(buffer);
                if (!string.IsNullOrEmpty(target))
                {
                    map[target] = letter;
                }
            }
        }
        _map = map;
        _mapBuilt = DateTime.UtcNow;
        return map;
    }
}
