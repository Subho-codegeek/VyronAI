using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.SystemMonitor.Internal;
using static Vyron.SystemMonitor.Native.ScmNative;

namespace Vyron.SystemMonitor;

/// <summary>
/// Read-only service discovery through the Service Control Manager. Vyron never starts, stops or
/// reconfigures services; the scanner requests only enumerate and query-config rights.
/// </summary>
public sealed unsafe class ServiceScanner : IServiceScanner
{
    // Services whose interruption can make Windows unstable, insecure or unable to sign in / connect.
    internal static readonly HashSet<string> CriticalServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "Winmgmt", "EventLog", "PlugPlay", "Power",
        "ProfSvc", "Schedule", "Dhcp", "Dnscache", "nsi", "BFE", "mpssvc", "CryptSvc", "gpsvc", "AudioSrv",
        "AudioEndpointBuilder", "UserManager", "CoreMessagingRegistrar", "BrokerInfrastructure",
        "SystemEventsBroker", "TimeBrokerSvc", "StateRepository", "wuauserv", "UsoSvc", "WaaSMedicSvc",
        "TrustedInstaller", "BITS", "LanmanWorkstation", "NlaSvc", "netprofm", "WlanSvc", "Wcmsvc", "KeyIso",
        "VaultSvc", "Netlogon", "W32Time", "iphlpsvc", "Appinfo", "AppXSvc", "ClipSVC", "camsvc", "DeviceAssociationService",
        "DispBrokerDesktopSvc", "EventSystem", "FontCache", "SENS", "ShellHWDetection", "Themes", "TokenBroker",
        "WinHttpAutoProxySvc", "WpnService", "msiserver", "seclogon", "SgrmBroker", "Wecsvc", "DPS", "WdiServiceHost",
        "LanmanServer", "Netman", "NcbService", "Winlogon", "RmSvc", "TabletInputService", "TextInputManagementService",
        "CDPSvc", "InstallService", "StorSvc", "VSS", "swprv", "SysMain", "lmhosts", "mpssvc", "DusmSvc",
    };

    internal static readonly HashSet<string> SecurityServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "WdNisSvc", "Sense", "SecurityHealthService", "wscsvc", "mpssvc", "BFE", "WdBoot", "WdFilter",
        "MDCoreSvc", "webthreatdefsvc", "webthreatdefusersvc",
    };

    private readonly ILogger<ServiceScanner> _logger;
    private readonly Lock _mapLock = new();
    private IReadOnlyDictionary<int, IReadOnlyList<string>>? _map;
    private long _mapTimestamp;

    public ServiceScanner(ILogger<ServiceScanner> logger) => _logger = logger;

    public IReadOnlyDictionary<int, IReadOnlyList<string>> GetRunningServiceProcessMap()
    {
        lock (_mapLock)
        {
            if (_map is not null && Stopwatch.GetElapsedTime(_mapTimestamp) < TimeSpan.FromSeconds(5))
            {
                return _map;
            }
        }

        var map = new Dictionary<int, List<string>>();
        var scm = OpenSCManager(null, null, SC_MANAGER_CONNECT | SC_MANAGER_ENUMERATE_SERVICE);
        if (scm == 0)
        {
            _logger.LogWarning("OpenSCManager failed with error {Error}", Marshal.GetLastPInvokeError());
            return new Dictionary<int, IReadOnlyList<string>>();
        }

        try
        {
            foreach (var (name, _, status) in Enumerate(scm, SERVICE_ACTIVE))
            {
                if (status.dwProcessId == 0)
                {
                    continue;
                }
                var pid = (int)status.dwProcessId;
                if (!map.TryGetValue(pid, out var list))
                {
                    map[pid] = list = [];
                }
                list.Add(name);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }

        var result = map.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value);
        lock (_mapLock)
        {
            _map = result;
            _mapTimestamp = Stopwatch.GetTimestamp();
        }
        return result;
    }

    public Task<IReadOnlyList<ServiceInfo>> ScanAsync(CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<ServiceInfo>>(() => Scan(cancellationToken), cancellationToken);

    private List<ServiceInfo> Scan(CancellationToken cancellationToken)
    {
        var results = new List<ServiceInfo>();
        var scm = OpenSCManager(null, null, SC_MANAGER_CONNECT | SC_MANAGER_ENUMERATE_SERVICE);
        if (scm == 0)
        {
            throw new UnauthorizedAccessException($"Unable to connect to the Service Control Manager (error {Marshal.GetLastPInvokeError()}).");
        }

        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        var companyCache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var (name, displayName, status) in Enumerate(scm, SERVICE_STATE_ALL))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var config = QueryConfig(scm, name);
                var exe = CommandLineParser.ExtractExecutable(config.BinaryPath);
                string? company = null;
                if (exe is not null && !companyCache.TryGetValue(exe, out company))
                {
                    company = TryGetCompany(exe);
                    companyCache[exe] = company;
                }

                var isWindowsBinary = exe is not null && exe.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase);
                var category = Categorize(name, isWindowsBinary, company, config.Accessible);
                var state = MapState(status.dwCurrentState);
                var startMode = config.StartMode;

                results.Add(new ServiceInfo
                {
                    Name = name,
                    DisplayName = string.IsNullOrWhiteSpace(displayName) ? name : displayName,
                    Description = config.Description,
                    State = state,
                    StartMode = startMode,
                    ProcessId = (int)status.dwProcessId,
                    BinaryPath = config.BinaryPath,
                    ExecutablePath = exe,
                    Account = config.Account,
                    IsSharedProcess = (status.dwServiceType & SERVICE_WIN32_SHARE_PROCESS) != 0,
                    CompanyName = company,
                    Category = category,
                    Advice = BuildAdvice(category, state, startMode, company),
                    ConfigurationAccessible = config.Accessible,
                });
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }

        return results.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static ServiceCategory Categorize(string name, bool isWindowsBinary, string? company, bool accessible)
    {
        if (SecurityServices.Contains(name))
        {
            return ServiceCategory.Security;
        }
        if (CriticalServices.Contains(name))
        {
            return ServiceCategory.Critical;
        }
        if (isWindowsBinary || (company?.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return ServiceCategory.WindowsComponent;
        }
        if (!accessible && company is null)
        {
            return ServiceCategory.Unknown;
        }
        return ServiceCategory.ThirdParty;
    }

    internal static string BuildAdvice(ServiceCategory category, ServiceRunState state, ServiceStartMode startMode, string? company) => category switch
    {
        ServiceCategory.Critical => "Essential Windows service. Do not stop or disable it.",
        ServiceCategory.Security => "Security service. It must keep running to protect this device.",
        ServiceCategory.WindowsComponent => "Windows service. Vyron does not modify services; change it only if you understand the impact.",
        ServiceCategory.Unknown => "Configuration could not be read with current permissions. Review it in the Services console.",
        _ when state == ServiceRunState.Running && startMode is ServiceStartMode.Automatic or ServiceStartMode.AutomaticDelayed =>
            $"Third-party service{(company is null ? string.Empty : $" from {company}")} that starts automatically. If you no longer use this software, consider uninstalling it, or set the service to Manual in the Services console.",
        _ when state == ServiceRunState.Running =>
            $"Third-party service{(company is null ? string.Empty : $" from {company}")} that is currently running on demand. Review it if you do not recognize it.",
        _ => "Third-party service that is not currently running.",
    };

    private static ServiceRunState MapState(uint state) => state switch
    {
        1 => ServiceRunState.Stopped,
        2 => ServiceRunState.StartPending,
        3 => ServiceRunState.StopPending,
        4 => ServiceRunState.Running,
        5 => ServiceRunState.ContinuePending,
        6 => ServiceRunState.PausePending,
        7 => ServiceRunState.Paused,
        _ => ServiceRunState.Unknown,
    };

    private static string? TryGetCompany(string exe)
    {
        try
        {
            return File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).CompanyName?.Trim() is { Length: > 0 } c ? c : null : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static List<(string Name, string DisplayName, SERVICE_STATUS_PROCESS Status)> Enumerate(nint scm, uint state)
    {
        var results = new List<(string, string, SERVICE_STATUS_PROCESS)>();
        uint resume = 0;
        uint size = 64 * 1024;
        while (true)
        {
            var buffer = (byte*)NativeMemory.Alloc(size);
            try
            {
                var ok = EnumServicesStatusEx(scm, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, state, buffer, size, out var needed, out var returned, ref resume, null);
                var error = ok ? 0 : Marshal.GetLastPInvokeError();
                if (!ok && error != ERROR_MORE_DATA)
                {
                    break;
                }

                var entries = (ENUM_SERVICE_STATUS_PROCESSW*)buffer;
                for (var i = 0; i < returned; i++)
                {
                    var name = Marshal.PtrToStringUni(entries[i].lpServiceName) ?? string.Empty;
                    var display = Marshal.PtrToStringUni(entries[i].lpDisplayName) ?? name;
                    results.Add((name, display, entries[i].ServiceStatusProcess));
                }

                if (ok)
                {
                    break;
                }
                size = Math.Max(size, needed + 4096);
            }
            finally
            {
                NativeMemory.Free(buffer);
            }
        }
        return results;
    }

    private readonly record struct ServiceConfig(
        bool Accessible, string? BinaryPath, string? Account, ServiceStartMode StartMode, string? Description);

    private static ServiceConfig QueryConfig(nint scm, string name)
    {
        var service = OpenService(scm, name, SERVICE_QUERY_CONFIG);
        if (service == 0)
        {
            return new ServiceConfig(false, null, null, ServiceStartMode.Unknown, null);
        }

        try
        {
            string? binary = null, account = null, description = null;
            var startMode = ServiceStartMode.Unknown;

            QueryServiceConfig(service, null, 0, out var needed);
            if (needed > 0)
            {
                var buffer = (byte*)NativeMemory.Alloc(needed);
                try
                {
                    if (QueryServiceConfig(service, buffer, needed, out _))
                    {
                        var config = (QUERY_SERVICE_CONFIGW*)buffer;
                        binary = Marshal.PtrToStringUni(config->lpBinaryPathName);
                        account = Marshal.PtrToStringUni(config->lpServiceStartName);
                        startMode = config->dwStartType switch
                        {
                            0 => ServiceStartMode.Boot,
                            1 => ServiceStartMode.System,
                            2 => ServiceStartMode.Automatic,
                            3 => ServiceStartMode.Manual,
                            4 => ServiceStartMode.Disabled,
                            _ => ServiceStartMode.Unknown,
                        };
                    }
                }
                finally
                {
                    NativeMemory.Free(buffer);
                }
            }

            if (startMode == ServiceStartMode.Automatic && QueryDelayed(service))
            {
                startMode = ServiceStartMode.AutomaticDelayed;
            }

            QueryServiceConfig2(service, SERVICE_CONFIG_DESCRIPTION, null, 0, out needed);
            if (needed > 0)
            {
                var buffer = (byte*)NativeMemory.Alloc(needed);
                try
                {
                    if (QueryServiceConfig2(service, SERVICE_CONFIG_DESCRIPTION, buffer, needed, out _))
                    {
                        description = ResolveIndirect(Marshal.PtrToStringUni(((SERVICE_DESCRIPTIONW*)buffer)->lpDescription));
                    }
                }
                finally
                {
                    NativeMemory.Free(buffer);
                }
            }

            return new ServiceConfig(true, binary, account, startMode, description);
        }
        finally
        {
            CloseServiceHandle(service);
        }
    }

    private static bool QueryDelayed(nint service)
    {
        SERVICE_DELAYED_AUTO_START_INFO info;
        return QueryServiceConfig2(service, SERVICE_CONFIG_DELAYED_AUTO_START_INFO, (byte*)&info, (uint)sizeof(SERVICE_DELAYED_AUTO_START_INFO), out _)
            && info.fDelayedAutostart != 0;
    }

    private static string? ResolveIndirect(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (!value.StartsWith('@'))
        {
            return value.Trim();
        }

        var buffer = stackalloc char[1024];
        return Native.NativeMethods.SHLoadIndirectString(value, buffer, 1024, 0) == 0 ? new string(buffer) : null;
    }
}
