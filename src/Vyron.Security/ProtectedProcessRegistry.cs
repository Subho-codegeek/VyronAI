namespace Vyron.Security;

/// <summary>
/// Built-in registry of Windows processes that must never be terminated. Matching uses the image name
/// together with the image location; a protected name running outside the Windows folder is reported
/// as suspicious rather than trusted.
/// </summary>
public static class ProtectedProcessRegistry
{
    /// <summary>Kernel and memory-manager pseudo processes (no user-mode image).</summary>
    public static readonly IReadOnlySet<string> KernelProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "System", "System Idle Process", "Registry", "Memory Compression", "Secure System", "vmmem", "vmmemWSL", "vmmemCmZygote",
    };

    /// <summary>Windows processes whose termination can crash the session, break sign-in, security, updates or networking.</summary>
    public static readonly IReadOnlySet<string> CriticalWindowsProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Session, kernel interface and authentication
        "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "lsaiso.exe", "LsaIso.exe",
        "LogonUI.exe", "userinit.exe", "consent.exe", "fontdrvhost.exe", "dwm.exe", "sihost.exe", "svchost.exe",
        "dllhost.exe", "conhost.exe", "taskhostw.exe", "RuntimeBroker.exe", "WmiPrvSE.exe", "unsecapp.exe",
        "wudfhost.exe", "dasHost.exe", "spoolsv.exe", "audiodg.exe", "ctfmon.exe", "SgrmBroker.exe", "wlanext.exe",
        "CompPkgSrv.exe", "backgroundTaskHost.exe", "smartscreen.exe", "SecurityHealthService.exe", "SecurityHealthSystray.exe",
        // Shell and input
        "explorer.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe", "TextInputHost.exe",
        "ApplicationFrameHost.exe", "LockApp.exe", "ShellHost.exe", "SystemSettingsBroker.exe",
        // Search indexing and Windows Update / servicing
        "SearchIndexer.exe", "SearchProtocolHost.exe", "SearchFilterHost.exe", "wuauclt.exe", "MoUsoCoreWorker.exe",
        "usocoreworker.exe", "UsoClient.exe", "WaaSMedicAgent.exe", "TiWorker.exe", "TrustedInstaller.exe", "msiexec.exe",
        "SIHClient.exe", "MusNotification.exe", "MusNotifyIcon.exe",
    };

    /// <summary>
    /// Microsoft Defender installs outside %WINDIR% (Platform updates live under ProgramData), so it is
    /// recognised by its install directories instead of the Windows-folder rule.
    /// </summary>
    public static bool IsDefenderPath(string? path) =>
        path is not null
        && (path.Contains(@"\Microsoft\Windows Defender\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows Defender Advanced Threat Protection\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Microsoft Defender\", StringComparison.OrdinalIgnoreCase));

    public static bool IsKernelProcess(string name, int processId, string? path) =>
        processId is 0 or 4 || (path is null && KernelProcesses.Contains(name)) || name.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Authenticode signers of endpoint-security, VPN/zero-trust and IT-management agents. Software
    /// signed by these publishers is protected: closing it can weaken security or violate IT policy.
    /// </summary>
    public static readonly IReadOnlyList<string> SecurityVendorSigners =
    [
        "CrowdStrike", "SentinelOne", "Sentinel Labs", "Sophos", "McAfee", "Trellix", "Symantec", "Kaspersky", "ESET",
        "Bitdefender", "Malwarebytes", "Trend Micro", "Carbon Black", "Cylance", "Webroot", "F-Secure", "WithSecure",
        "Avast", "AVG Technologies", "Gen Digital", "NortonLifeLock", "Zscaler", "netSkope", "Netskope", "Palo Alto Networks",
        "Fortinet", "Check Point", "WatchGuard", "Forcepoint", "Tanium", "Rapid7", "Qualys", "Tenable", "Nexthink",
        "BeyondTrust", "CyberArk", "Ivanti", "Absolute Software", "Proofpoint", "Code42", "Digital Guardian", "Cisco Systems",
        "Cloudflare", "Elastic", "Huntress", "Arctic Wolf", "Deep Instinct", "Cybereason", "Blackpoint", "ThreatLocker",
    ];

    public static bool IsSecurityVendor(string? signer) =>
        !string.IsNullOrWhiteSpace(signer)
        && SecurityVendorSigners.Any(v => signer.Contains(v, StringComparison.OrdinalIgnoreCase));

    public static bool IsCriticalName(string name) => CriticalWindowsProcesses.Contains(name);

    public static bool IsUnderWindowsDirectory(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        return path.StartsWith(windows, StringComparison.OrdinalIgnoreCase);
    }
}
