using System.Text.Json.Serialization;

namespace Vyron.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemePreference
{
    System,
    Light,
    Dark,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OptimizationMode
{
    Manual,
    Assisted,
    Automatic,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InferenceDevice
{
    Cpu,
    GpuWhenAvailable,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LogLevelSetting
{
    Debug,
    Information,
    Warning,
    Error,
}

public sealed record AutomationSettings
{
    /// <summary>Automatic optimization must be explicitly enabled by the user.</summary>
    public bool Enabled { get; init; }
    /// <summary>Global emergency switch. When true, no automatic action runs regardless of other settings.</summary>
    public bool EmergencyStop { get; init; }
    public int IntervalMinutes { get; init; } = 30;
    public int MinimumIdleMinutes { get; init; } = 15;
    public int MaxActionsPerRun { get; init; } = 5;
    public bool RequireSignedExecutables { get; init; } = true;
    /// <summary>Known-application categories the user permits for automatic closure.</summary>
    public IReadOnlyList<ApplicationKind> AllowedKinds { get; init; } = [];
    /// <summary>Individual known application ids the user explicitly permits.</summary>
    public IReadOnlyList<string> AllowedApplicationIds { get; init; } = [];
}

public sealed record PrivacySettings
{
    public bool StoreScanHistory { get; init; } = true;
    public bool StorePerformanceSnapshots { get; init; } = true;
    public int HistoryRetentionDays { get; init; } = 30;
}

public sealed record LoggingSettings
{
    public LogLevelSetting MinimumLevel { get; init; } = LogLevelSetting.Information;
    public int RetentionDays { get; init; } = 7;
    public int MaxFileSizeMb { get; init; } = 10;
}

public sealed record AppSettings
{
    public int SchemaVersion { get; init; } = 1;
    public bool OnboardingCompleted { get; init; }
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    public string? ActiveModelId { get; init; }
    public int ModelUnloadTimeoutMinutes { get; init; } = 5;
    public InferenceDevice InferenceDevice { get; init; } = InferenceDevice.Cpu;
    public int GpuLayerCount { get; init; } = 99;
    public int InferenceThreads { get; init; }
    public bool UseAiForAnalysis { get; init; } = true;
    public int AiMaxProcessesPerScan { get; init; } = 12;

    public int LiveMonitoringIntervalSeconds { get; init; } = 2;
    public int PeriodicScanIntervalMinutes { get; init; }

    public OptimizationMode OptimizationMode { get; init; } = OptimizationMode.Manual;
    public AutomationSettings Automation { get; init; } = new();

    public bool LaunchAtSignIn { get; init; }
    public bool StartMinimized { get; init; } = true;
    /// <summary>Closing the window hides Vyron to the notification area so automation keeps running.</summary>
    public bool KeepRunningInTray { get; init; }

    public double HighCpuThresholdPercent { get; init; } = 15;
    public double HighMemoryThresholdMb { get; init; } = 800;

    public PrivacySettings Privacy { get; init; } = new();
    public LoggingSettings Logging { get; init; } = new();

    public AppSettings Normalize() => this with
    {
        ModelUnloadTimeoutMinutes = Math.Clamp(ModelUnloadTimeoutMinutes, 1, 120),
        GpuLayerCount = Math.Clamp(GpuLayerCount, 0, 999),
        InferenceThreads = Math.Clamp(InferenceThreads, 0, Environment.ProcessorCount),
        AiMaxProcessesPerScan = Math.Clamp(AiMaxProcessesPerScan, 1, 40),
        LiveMonitoringIntervalSeconds = Math.Clamp(LiveMonitoringIntervalSeconds, 1, 60),
        PeriodicScanIntervalMinutes = PeriodicScanIntervalMinutes <= 0 ? 0 : Math.Clamp(PeriodicScanIntervalMinutes, 5, 1440),
        HighCpuThresholdPercent = Math.Clamp(HighCpuThresholdPercent, 1, 100),
        HighMemoryThresholdMb = Math.Clamp(HighMemoryThresholdMb, 50, 64 * 1024),
        Automation = Automation with
        {
            IntervalMinutes = Math.Clamp(Automation.IntervalMinutes, 15, 1440),
            MinimumIdleMinutes = Math.Clamp(Automation.MinimumIdleMinutes, 5, 1440),
            MaxActionsPerRun = Math.Clamp(Automation.MaxActionsPerRun, 1, 20),
        },
        Privacy = Privacy with { HistoryRetentionDays = Math.Clamp(Privacy.HistoryRetentionDays, 1, 365) },
        Logging = Logging with
        {
            RetentionDays = Math.Clamp(Logging.RetentionDays, 1, 90),
            MaxFileSizeMb = Math.Clamp(Logging.MaxFileSizeMb, 1, 100),
        },
    };
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApplicationRuleKind
{
    Protected,
    Excluded,
}

public sealed record ApplicationRule
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required ApplicationRuleKind Kind { get; init; }
    /// <summary>Either an executable file name (e.g. "app.exe") or a full executable path.</summary>
    public required string Pattern { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

    public bool IsPathPattern => Pattern.Contains('\\') || Pattern.Contains('/');

    public bool Matches(string processName, string? executablePath)
    {
        if (IsPathPattern)
        {
            // Patterns are normalised to full paths when created (see ApplicationRuleValidator).
            return executablePath is not null
                && string.Equals(Pattern, executablePath, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(Pattern, processName, StringComparison.OrdinalIgnoreCase);
    }
}
