namespace Vyron.Core.Models;

public enum StartupLocationKind
{
    RegistryRun,
    RegistryRunOnce,
    StartupFolder,
    ScheduledTask,
}

public enum StartupScope
{
    CurrentUser,
    AllUsers,
}

public sealed record StartupEntry
{
    /// <summary>Stable identifier derived from location and name.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required StartupLocationKind Kind { get; init; }
    public required StartupScope Scope { get; init; }
    public required string LocationDisplay { get; init; }
    public string Command { get; init; } = string.Empty;
    public string? ExecutablePath { get; init; }
    public bool ExecutableExists { get; init; }
    public string? Description { get; init; }
    public string? CompanyName { get; init; }
    public SignatureInfo Signature { get; init; } = SignatureInfo.NotChecked;

    /// <summary>Registry key (without hive) holding the Run value, or folder path for startup-folder items.</summary>
    public string? SourcePath { get; init; }
    /// <summary>True when reading the 32-bit registry view (WOW6432Node).</summary>
    public bool IsWow64 { get; init; }
    /// <summary>StartupApproved sub key name used by Windows ("Run", "Run32", "StartupFolder").</summary>
    public string? ApprovedSubKey { get; init; }

    public bool IsEnabled { get; init; } = true;
    public DateTimeOffset? DisabledAt { get; init; }
    public bool CanModify { get; init; }
    public string? CannotModifyReason { get; init; }

    public bool IsRunning { get; init; }
    public long RunningWorkingSetBytes { get; init; }
    public bool IsWindowsComponent { get; init; }
    public string? TaskTriggerDescription { get; init; }

    public string? Publisher => Signature.IsValid && !string.IsNullOrWhiteSpace(Signature.SignerName)
        ? Signature.SignerName
        : CompanyName;
}

public enum ServiceStartMode
{
    Boot,
    System,
    Automatic,
    AutomaticDelayed,
    Manual,
    Disabled,
    Unknown,
}

public enum ServiceRunState
{
    Stopped,
    StartPending,
    StopPending,
    Running,
    ContinuePending,
    PausePending,
    Paused,
    Unknown,
}

public enum ServiceCategory
{
    Critical,
    WindowsComponent,
    Security,
    ThirdParty,
    Unknown,
}

public sealed record ServiceInfo
{
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public string? Description { get; init; }
    public ServiceRunState State { get; init; }
    public ServiceStartMode StartMode { get; init; }
    public int ProcessId { get; init; }
    public string? BinaryPath { get; init; }
    public string? ExecutablePath { get; init; }
    public string? Account { get; init; }
    public bool IsSharedProcess { get; init; }
    public string? CompanyName { get; init; }
    public ServiceCategory Category { get; init; }
    public string Advice { get; init; } = string.Empty;
    public bool ConfigurationAccessible { get; init; } = true;
}
