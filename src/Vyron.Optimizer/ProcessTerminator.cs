using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using static Vyron.Optimizer.Native.TerminationNative;

namespace Vyron.Optimizer;

/// <summary>
/// Closes a process the way "taskkill" does: first asks its windows to close, then (if permitted)
/// terminates it. The handle used to verify identity is the same handle used to terminate, so a PID
/// that is recycled between validation and execution can never redirect the action.
/// </summary>
public sealed class ProcessTerminator : IProcessTerminator
{
    private static readonly TimeSpan GracefulTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ForceTimeout = TimeSpan.FromSeconds(5);
    private readonly ILogger<ProcessTerminator> _logger;

    public ProcessTerminator(ILogger<ProcessTerminator> logger) => _logger = logger;

    public async Task<TerminationResult> TerminateAsync(TerminationRequest request, ProcessInfo current, CancellationToken cancellationToken)
    {
        var identity = request.Target.Identity;
        using var handle = OpenProcess(TerminationAccess, false, identity.ProcessId);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            return Result(request, current, error == ERROR_INVALID_PARAMETER ? ActionOutcome.Skipped : ActionOutcome.Failed,
                error switch
                {
                    ERROR_ACCESS_DENIED => "Windows denied permission to close this process. It may be running with administrator rights.",
                    ERROR_INVALID_PARAMETER => "The process had already exited.",
                    _ => $"The process could not be opened (error {error}).",
                });
        }

        var identityProblem = VerifyIdentity(handle, identity);
        if (identityProblem is not null)
        {
            _logger.LogWarning("Termination of PID {Pid} rejected: {Problem}", identity.ProcessId, identityProblem);
            return Result(request, current, ActionOutcome.Rejected, identityProblem);
        }

        if (GetExitCodeProcess(handle, out var code) && code != STILL_ACTIVE)
        {
            return Result(request, current, ActionOutcome.Skipped, "The process had already exited.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var windows = GetTopLevelWindows(identity.ProcessId);
        if (windows.Count > 0)
        {
            foreach (var hwnd in windows)
            {
                PostMessage(hwnd, WM_CLOSE, 0, 0);
            }
            if (await WaitForExitAsync(handle, GracefulTimeout).ConfigureAwait(false))
            {
                _logger.LogInformation("Closed {Name} (PID {Pid}) gracefully", request.Target.ProcessName, identity.ProcessId);
                return Result(request, current, ActionOutcome.Succeeded, "Closed gracefully.", graceful: true);
            }
        }

        if (!request.AllowForce)
        {
            return Result(request, current, ActionOutcome.Failed, "The process did not close when asked, and forced termination was not permitted.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!TerminateProcess(handle, 1))
        {
            var error = Marshal.GetLastPInvokeError();
            return Result(request, current, ActionOutcome.Failed, error == ERROR_ACCESS_DENIED
                ? "Windows denied permission to end this process."
                : $"Windows could not end the process (error {error}).");
        }

        if (!await WaitForExitAsync(handle, ForceTimeout).ConfigureAwait(false))
        {
            return Result(request, current, ActionOutcome.Failed, "Termination was requested, but the process is still running.");
        }

        _logger.LogInformation("Ended {Name} (PID {Pid})", request.Target.ProcessName, identity.ProcessId);
        return Result(request, current, ActionOutcome.Succeeded, windows.Count > 0 ? "Ended after it did not respond to a close request." : "Ended.");
    }

    internal static string? VerifyIdentity(SafeProcessHandle handle, ProcessIdentity identity)
    {
        if (!GetProcessTimes(handle, out var creation, out _, out _, out _))
        {
            return "The process start time could not be verified.";
        }
        if (creation != identity.CreateTimeFileTime)
        {
            return "The process ID now belongs to a different process (PID reuse). No action was taken.";
        }
        var path = QueryImagePath(handle);
        if (path is null || identity.ExecutablePath is null
            || !string.Equals(path, identity.ExecutablePath, StringComparison.OrdinalIgnoreCase))
        {
            return "The executable no longer matches the analyzed process. No action was taken.";
        }
        return null;
    }

    private static Task<bool> WaitForExitAsync(SafeProcessHandle handle, TimeSpan timeout) =>
        Task.Run(() => WaitForSingleObject(handle, (uint)timeout.TotalMilliseconds) == WAIT_OBJECT_0);

    private static TerminationResult Result(TerminationRequest request, ProcessInfo current, ActionOutcome outcome, string message, bool graceful = false) => new()
    {
        Identity = request.Target.Identity,
        ProcessName = request.Target.ProcessName,
        Outcome = outcome,
        Message = message,
        WorkingSetAtTerminationBytes = current.WorkingSetBytes,
        PrivateBytesAtTerminationBytes = current.PrivateBytes,
        ClosedGracefully = graceful,
    };
}
