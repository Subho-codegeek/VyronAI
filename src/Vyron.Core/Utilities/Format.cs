using System.Globalization;

namespace Vyron.Core.Utilities;

public static class Format
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(long bytes) => Bytes((double)bytes);

    public static string Bytes(double bytes)
    {
        var negative = bytes < 0;
        var value = Math.Abs(bytes);
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var text = unit == 0
            ? value.ToString("0", CultureInfo.CurrentCulture)
            : value.ToString(value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00", CultureInfo.CurrentCulture);
        return (negative ? "-" : string.Empty) + text + " " + Units[unit];
    }

    public static string SignedBytes(long bytes) => (bytes > 0 ? "+" : string.Empty) + Bytes(bytes);

    public static string Rate(double bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    public static string Percent(double value) => value.ToString(value >= 10 ? "0" : "0.0", CultureInfo.CurrentCulture) + "%";

    public static string Megabytes(double bytes) => (bytes / 1024d / 1024d).ToString("N0", CultureInfo.CurrentCulture) + " MB";

    public static string Duration(TimeSpan span)
    {
        if (span.TotalSeconds < 1)
        {
            return "<1s";
        }
        if (span.TotalMinutes < 1)
        {
            return $"{(int)span.TotalSeconds}s";
        }
        if (span.TotalHours < 1)
        {
            return $"{(int)span.TotalMinutes}m {span.Seconds}s";
        }
        if (span.TotalDays < 1)
        {
            return $"{(int)span.TotalHours}h {span.Minutes}m";
        }
        return $"{(int)span.TotalDays}d {span.Hours}h";
    }

    /// <summary>Replaces the user profile prefix so paths shared with the local model carry less personal data.</summary>
    public static string? AnonymizePath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile) && path.StartsWith(profile, StringComparison.OrdinalIgnoreCase))
        {
            return "%USERPROFILE%" + path[profile.Length..];
        }

        return path;
    }

    public static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }
        return value.Length <= maxLength ? value : value[..Math.Max(0, maxLength - 1)] + "…";
    }
}
