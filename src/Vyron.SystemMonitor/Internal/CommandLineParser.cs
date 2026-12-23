namespace Vyron.SystemMonitor.Internal;

/// <summary>Extracts the executable path from a Windows command line (Run values, service ImagePath, task actions).</summary>
internal static class CommandLineParser
{
    private static readonly string[] Extensions = [".exe", ".com", ".bat", ".cmd", ".scr"];

    public static string? ExtractExecutable(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var expanded = Environment.ExpandEnvironmentVariables(commandLine.Trim());
        if (expanded.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            expanded = expanded[4..];
        }
        if (expanded.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            expanded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), expanded[@"\SystemRoot\".Length..]);
        }
        else if (expanded.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase))
        {
            expanded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), expanded);
        }

        string candidate;
        if (expanded[0] == '"')
        {
            var end = expanded.IndexOf('"', 1);
            candidate = end > 1 ? expanded[1..end] : expanded.Trim('"');
            return Resolve(candidate) ?? candidate;
        }

        // Unquoted paths may contain spaces: grow the candidate token by token until a file exists.
        var tokens = expanded.Split(' ', StringSplitOptions.None);
        for (var i = 1; i <= tokens.Length; i++)
        {
            candidate = string.Join(' ', tokens, 0, i);
            if (Resolve(candidate) is { } resolved)
            {
                return resolved;
            }
            if (Extensions.Any(e => candidate.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return tokens[0];
    }

    private static string? Resolve(string candidate)
    {
        try
        {
            if (candidate.Length == 0 || candidate.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return null;
            }

            if (Path.IsPathRooted(candidate))
            {
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
                foreach (var ext in Extensions)
                {
                    if (File.Exists(candidate + ext))
                    {
                        return Path.GetFullPath(candidate + ext);
                    }
                }
                return null;
            }

            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (var dir in new[] { system32, windows })
            {
                var full = Path.Combine(dir, candidate);
                if (File.Exists(full))
                {
                    return full;
                }
                if (!Path.HasExtension(candidate) && File.Exists(full + ".exe"))
                {
                    return full + ".exe";
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }
}
