using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using static Vyron.SystemMonitor.Native.CoreAudio;

namespace Vyron.SystemMonitor.Native;

/// <summary>Detects processes that currently have an active (playing) audio session on any output device.</summary>
internal sealed class AudioSessionInspector(ILogger logger)
{
    public HashSet<int> GetActiveAudioProcessIds()
    {
        var result = new HashSet<int>();
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out var devices) != 0 || devices is null)
            {
                return result;
            }

            try
            {
                devices.GetCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    if (devices.Item(i, out var device) != 0 || device is null)
                    {
                        continue;
                    }
                    try
                    {
                        CollectFromDevice(device, result);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(devices);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Audio session inspection unavailable");
        }
        finally
        {
            if (enumerator is not null)
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }
        return result;
    }

    private static void CollectFromDevice(IMMDevice device, HashSet<int> result)
    {
        var iid = IID_IAudioSessionManager2;
        if (device.Activate(ref iid, CLSCTX_ALL, 0, out var managerObject) != 0 || managerObject is not IAudioSessionManager2 manager)
        {
            return;
        }

        try
        {
            if (manager.GetSessionEnumerator(out var sessions) != 0 || sessions is null)
            {
                return;
            }
            try
            {
                sessions.GetCount(out var count);
                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var session) != 0 || session is null)
                    {
                        continue;
                    }
                    try
                    {
                        if (session.GetState(out var state) == 0 && state == AudioSessionStateActive
                            && session.IsSystemSoundsSession() != 0
                            && session.GetProcessId(out var pid) == 0 && pid != 0)
                        {
                            result.Add((int)pid);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(session);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(sessions);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(manager);
        }
    }
}
