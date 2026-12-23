using System.Text.RegularExpressions;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Security;

public sealed partial class PathValidator : IPathValidator
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeFileNameRegex();

    /// <summary>True for a plain file name without directories, traversal or reserved device names.</summary>
    public bool IsSafeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !SafeFileNameRegex().IsMatch(fileName) || fileName.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }
        var stem = fileName.Split('.')[0];
        return !ReservedNames.Contains(stem);
    }

    public bool IsWithinDirectory(string candidatePath, string directory)
    {
        try
        {
            var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(candidatePath);
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public string? NormalizeExecutablePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        try
        {
            var trimmed = path.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(trimmed) || trimmed.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return null;
            }
            var full = Path.GetFullPath(trimmed);
            return full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

/// <summary>Validates and normalizes user-supplied protected/excluded application rules.</summary>
public static partial class ApplicationRuleValidator
{
    [GeneratedRegex(@"^[^\\/:*?""<>|]{1,128}\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExecutableNameRegex();

    public static bool TryCreate(ApplicationRuleKind kind, string input, IPathValidator paths, out ApplicationRule? rule, out string? error)
    {
        rule = null;
        error = null;
        var value = input?.Trim().Trim('"') ?? string.Empty;

        if (value.Contains('\\') || value.Contains('/'))
        {
            var normalized = paths.NormalizeExecutablePath(value);
            if (normalized is null)
            {
                error = "Enter a full local path to an .exe file (network paths are not supported).";
                return false;
            }
            rule = new ApplicationRule { Kind = kind, Pattern = normalized };
            return true;
        }

        if (!ExecutableNameRegex().IsMatch(value))
        {
            error = "Enter an executable name such as \"app.exe\" or a full path to an .exe file.";
            return false;
        }

        if (kind == ApplicationRuleKind.Excluded && ProtectedProcessRegistry.IsCriticalName(value))
        {
            // Excluding only removes recommendations; harmless, but there is nothing to exclude for protected processes.
            error = $"{value} is already protected by Windows safety rules.";
            return false;
        }

        rule = new ApplicationRule { Kind = kind, Pattern = value };
        return true;
    }
}
