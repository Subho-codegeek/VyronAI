using Vyron.Core.Abstractions;

namespace Vyron.Infrastructure;

/// <summary>
/// Per-user application directories under %LOCALAPPDATA%\Vyron. Kept separate from the install
/// directory so upgrades and reinstalls never touch settings, history or downloaded models.
/// </summary>
public sealed class AppPaths : IAppPaths
{
    public const string DataDirectoryOverrideVariable = "VYRON_DATA_DIR";

    public AppPaths(string? dataDirectory = null, string? applicationDirectory = null)
    {
        var overrideDir = Environment.GetEnvironmentVariable(DataDirectoryOverrideVariable);
        DataDirectory = Path.GetFullPath(dataDirectory
            ?? (string.IsNullOrWhiteSpace(overrideDir) ? null : overrideDir)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vyron"));
        ApplicationDirectory = applicationDirectory ?? AppContext.BaseDirectory;
        ModelsDirectory = Path.Combine(DataDirectory, "models");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        DatabasePath = Path.Combine(DataDirectory, "vyron.db");
        ManifestPath = Path.Combine(ApplicationDirectory, "config", "models.manifest.json");
    }

    public string DataDirectory { get; }
    public string ModelsDirectory { get; }
    public string LogsDirectory { get; }
    public string DatabasePath { get; }
    public string ApplicationDirectory { get; }
    public string ManifestPath { get; }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
