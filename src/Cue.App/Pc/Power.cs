using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>
/// Restart, shut down, sign out and hibernate. Safety has asked before any of this runs. The owner then has ten seconds to change their mind,
/// and nothing is ever forced: an app that asks about unsaved work can hold Windows up.
/// </summary>
internal static class Power
{
    private const int Seconds = 10;
    private static readonly Lock Gate = new();
    private static CancellationTokenSource? pending;

    /// <summary>For the owner, when Windows refuses after the request is long over. From a worker thread.</summary>
    public static Action<string>? Failed { get; set; }

    // Both answer in one byte, as in Machine.
    [DllImport("powrprof.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool disableWakeEvents);
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool GetPwrCapabilities([Out] byte[] capabilities);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool ExitWindowsEx(uint flags, uint reason);

    /// <summary>S4 is known and its file is there: bytes 6 and 8 of SYSTEM_POWER_CAPABILITIES.</summary>
    internal static bool Hibernates() { var c = new byte[256]; return GetPwrCapabilities(c) && c[6] != 0 && c[8] != 0; }

    public static StepResult Begin(SystemKind kind)
    {
        if (kind == SystemKind.Hibernate && !Hibernates()) return StepResult.Miss("hibernating is switched off on this PC. “Put the PC to sleep” works");
        var mine = new CancellationTokenSource();
        lock (Gate) { pending?.Cancel(); pending = mine; }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Seconds), mine.Token);
                // From here on it is Windows' own, and "cancel the shutdown" finds nothing of Cue's.
                lock (Gate) { if (pending != mine) return; pending = null; }
                Log.Info("power", kind.ToString());
                if (!await EndAsync(kind)) Failed?.Invoke("Windows did not do that. The power button in the Start menu can.");
            }
            catch (OperationCanceledException) { Log.Info("power", "called off"); }
            catch (Exception e) { Log.Error("power", e); Failed?.Invoke("Windows did not do that. The power button in the Start menu can."); }
        });
        return StepResult.Did($"{(kind switch { SystemKind.Restart => "the PC restarts", SystemKind.SignOut => "Windows signs you out", SystemKind.Hibernate => "the PC hibernates", _ => "the PC shuts down" })} in {Seconds} seconds. Say stop or press Esc to call it off");
    }

    /// <summary>What Cue counts down for does not happen. Null: it was not counting.</summary>
    public static string? CallOff()
    {
        lock (Gate) { if (pending is null) return null; pending.Cancel(); pending = null; }
        return "Called off. The PC stays as it is.";
    }

    /// <summary>"Cancel the shutdown": Cue's own, or one that Windows or another program has announced.</summary>
    public static async Task<StepResult> CallOffAsync(CancellationToken ct)
    {
        if (CallOff() is { } done) return StepResult.Did(done.TrimEnd('.'));
        return await RunAsync("/a", ct) switch
        {
            0 => StepResult.Did("the shutdown that Windows had announced is called off"),
            // ERROR_NO_SHUTDOWN_IN_PROGRESS
            1116 => StepResult.Did("no shutdown is waiting"),
            5 => StepResult.Miss("Windows does not let Cue call that shutdown off"),
            _ => StepResult.Miss("Windows did not say whether a shutdown is waiting"),
        };
    }

    private static async Task<bool> EndAsync(SystemKind kind)
    {
        switch (kind)
        {
            // Flags 0: sign out, without forcing. Reason: other, planned.
            case SystemKind.SignOut: return ExitWindowsEx(0, 0x80000000);
            case SystemKind.Hibernate: return SetSuspendState(true, false, false);
            // "/t 0" matters: with any other time shutdown.exe closes apps by force, and unsaved work is gone. "/hybrid" is what the Start menu does.
            default: return await RunAsync(kind == SystemKind.Restart ? "/r /t 0" : "/s /hybrid /t 0", CancellationToken.None) == 0;
        }
    }

    /// <summary>The exit code, or -1.</summary>
    private static async Task<int> RunAsync(string arguments, CancellationToken ct)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"), arguments) { CreateNoWindow = true, UseShellExecute = false });
            if (p is null) return -1;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            try { await p.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return -1; }
            return p.ExitCode;
        }
        catch (Win32Exception e) { Log.Error("shutdown", e); return -1; }
    }
}
