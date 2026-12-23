using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;
using Vyron.SystemMonitor.Internal;
using Vyron.SystemMonitor.Native;

namespace Vyron.SystemMonitor;

/// <summary>
/// Discovers startup entries from Run/RunOnce registry keys, the Startup folders and scheduled tasks
/// with logon or boot triggers. Read-only; changes are made by the optimizer's StartupManager.
/// </summary>
public sealed class StartupScanner : IStartupScanner
{
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private static readonly string[] StartupFileExtensions = [".lnk", ".exe", ".bat", ".cmd", ".url", ".vbs", ".ps1"];

    private readonly ISignatureVerifier _signatures;
    private readonly IProcessScanner _processes;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<StartupScanner> _logger;

    public StartupScanner(ISignatureVerifier signatures, IProcessScanner processes, ISystemInfoProvider systemInfo, ILogger<StartupScanner> logger)
    {
        _signatures = signatures;
        _processes = processes;
        _systemInfo = systemInfo;
        _logger = logger;
    }

    public async Task<IReadOnlyList<StartupEntry>> ScanAsync(CancellationToken cancellationToken)
    {
        var running = await GetRunningExecutablesAsync(cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => Scan(running, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    private async Task<Dictionary<string, long>> GetRunningExecutablesAsync(CancellationToken cancellationToken)
    {
        var running = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var scan = await _processes.ScanAsync(ScanOptions.Quick with { IncludeFileMetadata = false }, cancellationToken).ConfigureAwait(false);
            foreach (var p in scan.Processes)
            {
                if (p.ExecutablePath is { } path)
                {
                    running[path] = running.GetValueOrDefault(path) + p.WorkingSetBytes;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not determine running processes for startup impact");
        }
        return running;
    }

    private List<StartupEntry> Scan(Dictionary<string, long> running, CancellationToken cancellationToken)
    {
        var elevated = _systemInfo.IsElevated;
        var entries = new List<StartupEntry>();

        AddRegistryEntries(entries, RegistryHive.CurrentUser, RegistryView.Registry64, RunKey, StartupScope.CurrentUser, StartupApprovedValue.RunSubKey, false, canModify: true, running);
        AddRegistryEntries(entries, RegistryHive.LocalMachine, RegistryView.Registry64, RunKey, StartupScope.AllUsers, StartupApprovedValue.RunSubKey, false, canModify: elevated, running);
        AddRegistryEntries(entries, RegistryHive.LocalMachine, RegistryView.Registry32, RunKey, StartupScope.AllUsers, StartupApprovedValue.Run32SubKey, true, canModify: elevated, running);
        AddRegistryEntries(entries, RegistryHive.CurrentUser, RegistryView.Registry64, RunOnceKey, StartupScope.CurrentUser, null, false, canModify: false, running);
        AddRegistryEntries(entries, RegistryHive.LocalMachine, RegistryView.Registry64, RunOnceKey, StartupScope.AllUsers, null, false, canModify: false, running);
        cancellationToken.ThrowIfCancellationRequested();

        AddStartupFolder(entries, Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupScope.CurrentUser, canModify: true, running);
        AddStartupFolder(entries, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), StartupScope.AllUsers, canModify: elevated, running);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            AddScheduledTasks(entries, running, cancellationToken);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            _logger.LogWarning(ex, "Scheduled task enumeration unavailable");
        }

        return entries;
    }

    private void AddRegistryEntries(
        List<StartupEntry> entries, RegistryHive hive, RegistryView view, string keyPath, StartupScope scope,
        string? approvedSubKey, bool wow64, bool canModify, Dictionary<string, long> running)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(keyPath, writable: false);
            if (key is null)
            {
                return;
            }

            using var approvedBase = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var approved = approvedSubKey is null ? null : approvedBase.OpenSubKey($@"{StartupApprovedValue.ApprovedKeyPath}\{approvedSubKey}", writable: false);
            var hiveName = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
            var location = $@"{hiveName}\{(wow64 ? keyPath.Replace(@"Software\", @"Software\WOW6432Node\", StringComparison.Ordinal) : keyPath)}";
            var isRunOnce = keyPath == RunOnceKey;

            foreach (var name in key.GetValueNames())
            {
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }
                var command = key.GetValue(name, null, RegistryValueOptions.None)?.ToString() ?? string.Empty;
                var approvedValue = approved?.GetValue(name) as byte[];
                var exe = CommandLineParser.ExtractExecutable(command);

                entries.Add(Build(
                    id: $"reg|{hiveName}|{(wow64 ? "32" : "64")}|{keyPath}|{name}",
                    name: name,
                    kind: isRunOnce ? StartupLocationKind.RegistryRunOnce : StartupLocationKind.RegistryRun,
                    scope: scope,
                    location: location,
                    command: command,
                    exe: exe,
                    sourcePath: keyPath,
                    wow64: wow64,
                    approvedSubKey: approvedSubKey,
                    enabled: !StartupApprovedValue.IsDisabled(approvedValue),
                    disabledAt: StartupApprovedValue.GetDisabledAt(approvedValue),
                    canModify: canModify,
                    cannotModifyReason: isRunOnce
                        ? "RunOnce entries run a single time at the next sign-in and are not managed."
                        : canModify ? null : "Administrator rights are required to change machine-wide startup entries.",
                    running: running,
                    trigger: null));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger.LogWarning(ex, "Cannot read startup registry key {Hive}\\{Key}", hive, keyPath);
        }
    }

    private void AddStartupFolder(List<StartupEntry> entries, string folder, StartupScope scope, bool canModify, Dictionary<string, long> running)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            var hive = scope == StartupScope.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
            using var approvedBase = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var approved = approvedBase.OpenSubKey($@"{StartupApprovedValue.ApprovedKeyPath}\{StartupApprovedValue.StartupFolderSubKey}", writable: false);

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var fileName = Path.GetFileName(file);
                if (!StartupFileExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? exe;
                string command;
                if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    var (target, args) = ShellLinkResolver.Resolve(file);
                    exe = target;
                    command = target is null ? file : $"\"{target}\"{(string.IsNullOrEmpty(args) ? string.Empty : " " + args)}";
                }
                else
                {
                    exe = file;
                    command = file;
                }

                var approvedValue = approved?.GetValue(fileName) as byte[];
                entries.Add(Build(
                    id: $"folder|{scope}|{fileName}",
                    name: Path.GetFileNameWithoutExtension(fileName),
                    kind: StartupLocationKind.StartupFolder,
                    scope: scope,
                    location: folder,
                    command: command,
                    exe: exe,
                    sourcePath: folder,
                    wow64: false,
                    approvedSubKey: StartupApprovedValue.StartupFolderSubKey,
                    enabled: !StartupApprovedValue.IsDisabled(approvedValue),
                    disabledAt: StartupApprovedValue.GetDisabledAt(approvedValue),
                    canModify: canModify,
                    cannotModifyReason: canModify ? null : "Administrator rights are required to change entries in the all-users Startup folder.",
                    running: running,
                    trigger: null,
                    valueName: fileName));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            _logger.LogWarning(ex, "Cannot read startup folder {Folder}", folder);
        }
    }

    private void AddScheduledTasks(List<StartupEntry> entries, Dictionary<string, long> running, CancellationToken cancellationToken)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null)
        {
            return;
        }

        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            var folders = new Stack<dynamic>();
            folders.Push(service.GetFolder("\\"));
            var visited = 0;

            while (folders.Count > 0 && visited < 2000)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var folder = folders.Pop();
                visited++;
                try
                {
                    var tasks = folder.GetTasks(1); // TASK_ENUM_HIDDEN
                    int count = tasks.Count;
                    for (var i = 1; i <= count; i++)
                    {
                        try
                        {
                            var task = tasks[i];
                            string path = task.Path;
                            string name = task.Name;
                            bool enabled = task.Enabled;
                            string xml = task.Xml;
                            if (ParseTaskXml(xml) is { } parsed)
                            {
                                var exe = CommandLineParser.ExtractExecutable(parsed.Command);
                                var isWindowsTask = path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);
                                entries.Add(Build(
                                    id: $"task|{path}",
                                    name: name,
                                    kind: StartupLocationKind.ScheduledTask,
                                    scope: StartupScope.AllUsers,
                                    location: "Task Scheduler" + path,
                                    command: string.IsNullOrEmpty(parsed.Arguments) ? parsed.Command : $"{parsed.Command} {parsed.Arguments}",
                                    exe: exe,
                                    sourcePath: path,
                                    wow64: false,
                                    approvedSubKey: null,
                                    enabled: enabled,
                                    disabledAt: null,
                                    canModify: false,
                                    cannotModifyReason: "Scheduled tasks are shown for review only. Manage them in Task Scheduler.",
                                    running: running,
                                    trigger: parsed.Trigger,
                                    windowsTask: isWindowsTask));
                            }
                        }
                        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or System.Xml.XmlException)
                        {
                            // Individual tasks may be unreadable for the current user.
                        }
                    }
                }
                catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
                {
                }

                try
                {
                    var subFolders = folder.GetFolders(0);
                    int subCount = subFolders.Count;
                    for (var i = 1; i <= subCount; i++)
                    {
                        folders.Push(subFolders[i]);
                    }
                }
                catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
                {
                }
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(service);
        }
    }

    internal sealed record ParsedTask(string Command, string? Arguments, string Trigger);

    internal static ParsedTask? ParseTaskXml(string xml)
    {
        var doc = XDocument.Parse(xml);
        var ns = doc.Root?.Name.Namespace ?? XNamespace.None;
        var triggers = doc.Root?.Element(ns + "Triggers");
        if (triggers is null)
        {
            return null;
        }

        var triggerTypes = new List<string>();
        if (triggers.Elements(ns + "LogonTrigger").Any(t => !IsDisabledTrigger(t, ns)))
        {
            triggerTypes.Add("At sign-in");
        }
        if (triggers.Elements(ns + "BootTrigger").Any(t => !IsDisabledTrigger(t, ns)))
        {
            triggerTypes.Add("At startup");
        }
        if (triggerTypes.Count == 0)
        {
            return null;
        }

        var exec = doc.Root?.Element(ns + "Actions")?.Element(ns + "Exec");
        var command = exec?.Element(ns + "Command")?.Value?.Trim();
        if (string.IsNullOrEmpty(command))
        {
            return null;
        }

        return new ParsedTask(command, exec?.Element(ns + "Arguments")?.Value?.Trim(), string.Join(", ", triggerTypes));
    }

    private static bool IsDisabledTrigger(XElement trigger, XNamespace ns) =>
        string.Equals(trigger.Element(ns + "Enabled")?.Value, "false", StringComparison.OrdinalIgnoreCase);

    private StartupEntry Build(
        string id, string name, StartupLocationKind kind, StartupScope scope, string location, string command, string? exe,
        string? sourcePath, bool wow64, string? approvedSubKey, bool enabled, DateTimeOffset? disabledAt, bool canModify,
        string? cannotModifyReason, Dictionary<string, long> running, string? trigger, bool windowsTask = false, string? valueName = null)
    {
        var exists = exe is not null && SafeExists(exe);
        FileMetadata? meta = null;
        var signature = SignatureInfo.Unavailable;
        if (exists)
        {
            signature = _signatures.SafeVerify(exe);
            try
            {
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe!);
                meta = new FileMetadata(NullIfEmpty(info.FileDescription), NullIfEmpty(info.ProductName), NullIfEmpty(info.CompanyName), NullIfEmpty(info.FileVersion));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        var isWindows = windowsTask || (exe is not null && exe.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase) && signature.IsMicrosoft);
        var runningBytes = exe is not null && running.TryGetValue(exe, out var ws) ? ws : 0;

        return new StartupEntry
        {
            Id = id,
            Name = name,
            Kind = kind,
            Scope = scope,
            LocationDisplay = location,
            Command = command,
            ExecutablePath = exe,
            ExecutableExists = exists,
            Description = meta?.Description,
            CompanyName = meta?.CompanyName,
            Signature = signature,
            SourcePath = valueName is null ? sourcePath : Path.Combine(sourcePath ?? string.Empty, valueName),
            IsWow64 = wow64,
            ApprovedSubKey = approvedSubKey,
            IsEnabled = enabled,
            DisabledAt = disabledAt,
            CanModify = canModify && approvedSubKey is not null,
            CannotModifyReason = cannotModifyReason,
            IsRunning = runningBytes > 0,
            RunningWorkingSetBytes = runningBytes,
            IsWindowsComponent = isWindows,
            TaskTriggerDescription = trigger,
        };
    }

    private static bool SafeExists(string? path)
    {
        try
        {
            return path is not null && File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
