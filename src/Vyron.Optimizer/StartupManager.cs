using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.Optimizer;

/// <summary>
/// Enables or disables startup entries using the same StartupApproved mechanism as Windows Settings and
/// Task Manager. Entries are never deleted; the previous value is recorded so every change can be restored.
/// </summary>
public sealed class StartupManager : IStartupManager
{
    private readonly IHistoryRepository _history;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<StartupManager> _logger;

    public StartupManager(IHistoryRepository history, ISystemInfoProvider systemInfo, ILogger<StartupManager> logger)
    {
        _history = history;
        _systemInfo = systemInfo;
        _logger = logger;
    }

    public async Task<StartupChangeResult> SetEnabledAsync(StartupEntry entry, bool enabled, CancellationToken cancellationToken)
    {
        if (!entry.CanModify || entry.ApprovedSubKey is null)
        {
            return new StartupChangeResult(false, entry.CannotModifyReason ?? "This startup entry cannot be changed by Vyron.", null);
        }
        if (entry.Kind is not (StartupLocationKind.RegistryRun or StartupLocationKind.StartupFolder))
        {
            return new StartupChangeResult(false, "Only Run-key and Startup-folder entries can be changed.", null);
        }
        if (entry.Scope == StartupScope.AllUsers && !_systemInfo.IsElevated)
        {
            return new StartupChangeResult(false, "Administrator rights are required to change startup entries for all users. Restart Vyron as administrator to do this.", null);
        }
        if (entry.ApprovedSubKey is not (StartupApprovedValue.RunSubKey or StartupApprovedValue.Run32SubKey or StartupApprovedValue.StartupFolderSubKey))
        {
            return new StartupChangeResult(false, "Unsupported startup location.", null);
        }

        var valueName = entry.Kind == StartupLocationKind.StartupFolder ? Path.GetFileName(entry.SourcePath ?? string.Empty) : entry.Name;
        if (string.IsNullOrEmpty(valueName) || valueName.Contains('\\'))
        {
            return new StartupChangeResult(false, "The startup entry name is invalid.", null);
        }

        try
        {
            var hive = entry.Scope == StartupScope.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey($@"{StartupApprovedValue.ApprovedKeyPath}\{entry.ApprovedSubKey}", writable: true);
            var previous = key.GetValue(valueName) as byte[];
            if (StartupApprovedValue.IsDisabled(previous) == !enabled)
            {
                return new StartupChangeResult(true, enabled ? "Already enabled." : "Already disabled.", null);
            }

            var newValue = enabled ? StartupApprovedValue.CreateEnabled() : StartupApprovedValue.CreateDisabled(DateTimeOffset.Now);
            key.SetValue(valueName, newValue, RegistryValueKind.Binary);

            var change = new StartupChange
            {
                EntryId = entry.Id,
                EntryName = entry.Name,
                LocationDisplay = entry.LocationDisplay,
                Scope = entry.Scope,
                ApprovedSubKey = entry.ApprovedSubKey,
                ValueName = valueName,
                Disabled = !enabled,
                PreviousValue = previous,
                NewValue = newValue,
            };
            await _history.SaveStartupChangeAsync(change, cancellationToken).ConfigureAwait(false);
            await SaveActionAsync(entry.Name, entry.ExecutablePath,
                enabled ? OptimizationActionType.EnableStartupEntry : OptimizationActionType.DisableStartupEntry,
                enabled ? "Startup entry enabled." : "Startup entry disabled. It can be restored from Optimization History or Startup Apps.",
                cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Startup entry {Name} {State}", entry.Name, enabled ? "enabled" : "disabled");
            return new StartupChangeResult(true, enabled ? "Enabled. It will start at the next sign-in." : "Disabled. It will not start at the next sign-in.", change);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new StartupChangeResult(false, "Windows denied permission to change this startup entry.", null);
        }
        catch (IOException ex)
        {
            return new StartupChangeResult(false, "The startup setting could not be saved: " + ex.Message, null);
        }
    }

    public async Task<StartupChangeResult> RestoreAsync(Guid changeId, CancellationToken cancellationToken)
    {
        var change = await _history.GetStartupChangeAsync(changeId, cancellationToken).ConfigureAwait(false);
        if (change is null)
        {
            return new StartupChangeResult(false, "The change record was not found.", null);
        }
        if (change.Restored)
        {
            return new StartupChangeResult(false, "This change has already been restored.", change);
        }
        if (change.Scope == StartupScope.AllUsers && !_systemInfo.IsElevated)
        {
            return new StartupChangeResult(false, "Administrator rights are required to restore this all-users startup entry.", change);
        }
        if (change.ApprovedSubKey is not (StartupApprovedValue.RunSubKey or StartupApprovedValue.Run32SubKey or StartupApprovedValue.StartupFolderSubKey)
            || string.IsNullOrEmpty(change.ValueName) || change.ValueName.Contains('\\'))
        {
            return new StartupChangeResult(false, "The change record is invalid and cannot be restored.", change);
        }

        try
        {
            var hive = change.Scope == StartupScope.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey($@"{StartupApprovedValue.ApprovedKeyPath}\{change.ApprovedSubKey}", writable: true);
            if (change.PreviousValue is null)
            {
                key.DeleteValue(change.ValueName, throwOnMissingValue: false);
            }
            else
            {
                key.SetValue(change.ValueName, change.PreviousValue, RegistryValueKind.Binary);
            }

            await _history.MarkStartupChangeRestoredAsync(change.Id, cancellationToken).ConfigureAwait(false);
            await SaveActionAsync(change.EntryName, null, OptimizationActionType.RestoreStartupEntry, "Startup entry restored to its previous state.", cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Startup entry {Name} restored", change.EntryName);
            return new StartupChangeResult(true, "Restored to its previous state.", change with { Restored = true, RestoredAt = DateTimeOffset.Now });
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return new StartupChangeResult(false, "The startup entry could not be restored: " + ex.Message, change);
        }
    }

    private async Task SaveActionAsync(string name, string? path, OptimizationActionType type, string message, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.Now;
        var report = new OptimizationReport
        {
            StartedAt = now,
            CompletedAt = now,
            Origin = ActionOrigin.User,
            Actions =
            [
                new ActionRecord
                {
                    Type = type,
                    TargetName = name,
                    TargetPath = path,
                    Origin = ActionOrigin.User,
                    Outcome = ActionOutcome.Succeeded,
                    Message = message,
                    IsReversible = type != OptimizationActionType.RestoreStartupEntry,
                    ReversalNote = type == OptimizationActionType.RestoreStartupEntry ? null : "Reversible from Startup Apps or Optimization History.",
                },
            ],
        };
        try
        {
            await _history.SaveReportAsync(report, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record startup change in history");
        }
    }
}
