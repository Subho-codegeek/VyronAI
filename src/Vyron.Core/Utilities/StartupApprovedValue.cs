namespace Vyron.Core.Utilities;

/// <summary>
/// Encodes the StartupApproved registry values used by Windows Settings and Task Manager to enable or
/// disable startup entries without deleting them. Byte 0 odd = disabled; bytes 4-11 = FILETIME of change.
/// </summary>
public static class StartupApprovedValue
{
    public const string RunSubKey = "Run";
    public const string Run32SubKey = "Run32";
    public const string StartupFolderSubKey = "StartupFolder";
    public const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    public static bool IsDisabled(byte[]? value) => value is { Length: >= 1 } && (value[0] & 0x01) == 0x01;

    public static DateTimeOffset? GetDisabledAt(byte[]? value)
    {
        if (!IsDisabled(value) || value!.Length < 12)
        {
            return null;
        }
        var fileTime = BitConverter.ToInt64(value, 4);
        if (fileTime <= 0)
        {
            return null;
        }
        try
        {
            return DateTimeOffset.FromFileTime(fileTime);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public static byte[] CreateDisabled(DateTimeOffset timestamp)
    {
        var value = new byte[12];
        value[0] = 0x03;
        BitConverter.GetBytes(timestamp.ToFileTime()).CopyTo(value, 4);
        return value;
    }

    public static byte[] CreateEnabled() => [0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
}
