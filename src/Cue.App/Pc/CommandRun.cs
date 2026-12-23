using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>Runs one PowerShell command without a window and gives back what it wrote. The caller has decided that it may run.</summary>
internal static class CommandRun
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private const int MaxText = 6000, MaxErrors = 1500;

    public static async Task<StepResult> DoAsync(string command, CancellationToken ct, TimeSpan? limit = null)
    {
        if (string.IsNullOrWhiteSpace(command)) return StepResult.Miss("there was no command to run");
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false), WorkingDirectory = Folders.Home,
        };
        // The policy only matters for modules written as scripts, which many built-in commands are.
        foreach (var a in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-OutputFormat", "Text", "-Command", CommandText.Wrap(command) }) info.ArgumentList.Add(a);

        using var job = new Job();
        Process process;
        try { process = Process.Start(info) ?? throw new Win32Exception(); }
        catch (Win32Exception e)
        {
            Log.Error("run", e);
            return StepResult.Miss(e.NativeErrorCode == 206 ? "the command is too long to run" : "Windows could not start PowerShell");
        }
        using (process)
        {
            job.Add(process);
            // Whatever asks for input gets an end at once instead of waiting for keys that never come.
            try { process.StandardInput.Close(); } catch (IOException) { }
            OutputCap output = new(MaxText), errors = new(MaxErrors);
            var reading = Task.WhenAll(ReadAsync(process.StandardOutput, output), ReadAsync(process.StandardError, errors));

            var most = limit ?? Limit;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(most);
            var late = false;
            try
            {
                await process.WaitForExitAsync(stop.Token);
                // Something the command left running can hold the pipe open; what it wrote so far is enough.
                await Task.WhenAny(reading, Task.Delay(700, stop.Token));
            }
            catch (OperationCanceledException)
            {
                job.Kill();
                try { process.Kill(true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException) { }
                ct.ThrowIfCancellationRequested();
                late = true;
                await Task.WhenAny(reading, Task.Delay(300, CancellationToken.None));
            }

            int? exit = late ? null : process.ExitCode;
            var wrong = errors.Text();
            var text = CommandText.Report(output.Text(MaxText - (wrong.Length > 0 ? wrong.Length + 40 : 20)), wrong, exit);
            if (late) return new(false, $"stopped the command after {most.TotalSeconds:0} seconds because it did not finish", text);
            return exit == 0 ? StepResult.Did("ran the command", text) : new(false, "ran the command, and it reported an error", text);
        }
    }

    private static async Task ReadAsync(StreamReader from, OutputCap to)
    {
        var buffer = new char[4096];
        try { while (await from.ReadAsync(buffer) is > 0 and var n) to.Add(buffer.AsSpan(0, n)); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    /// <summary>
    /// Holds the command and everything it starts, so all of it can be stopped at once, also what has lost its parent. Closing it
    /// stops nothing: an app that the command opened on purpose stays.
    /// </summary>
    private sealed class Job : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern nint CreateJobObjectW(nint security, string? name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(nint job, nint process);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateJobObject(nint job, uint exit);
        private readonly nint handle = CreateJobObjectW(0, null);
        public void Add(Process p) { try { if (handle != 0) AssignProcessToJobObject(handle, p.Handle); } catch (InvalidOperationException) { } }
        public void Kill() { if (handle != 0) TerminateJobObject(handle, 1); }
        public void Dispose() { if (handle != 0) PcNative.CloseHandle(handle); }
    }
}
