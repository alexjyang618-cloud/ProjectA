using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Voice;

/// <summary>
/// Gives the threads of the recogniser, and no others of Cue, the fast cores and a little priority. They only run while there is
/// something to decode, so this costs nothing while Cue waits. Does nothing where Windows has no such calls, and none of it can fail a decode.
/// </summary>
internal static class FastCores
{
    /// <summary>The logical processors for a recogniser with this many threads; empty for all of them.</summary>
    public static uint[] For(int threads)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10)) return [];
        Win.GetSystemCpuSetInformation(null, 0, out var need, 0, 0);
        var info = new byte[need];
        if (need == 0 || !Win.GetSystemCpuSetInformation(info, need, out need, 0, 0)) return [];
        var sets = new List<CpuSet>();
        // SYSTEM_CPU_SET_INFORMATION: size at 0, id at 8, efficiency class at 18.
        for (var at = 0; at + 19 <= need && BitConverter.ToInt32(info, at) is > 0 and var size; at += size)
            sets.Add(new(BitConverter.ToUInt32(info, at + 8), info[at + 18]));
        return FastSets.For(sets, threads);
    }

    /// <summary>The thread that calls: these processors, or all of them again when empty.</summary>
    public static void Here(uint[] sets)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10)) Win.SetThreadSelectedCpuSets(Win.GetCurrentThread(), sets, sets.Length);
    }

    /// <summary>The threads that ONNX Runtime has made in this process. It gives them names such as "session-1-intra-op-0" when they first run.</summary>
    public static HashSet<int> Threads()
    {
        var found = new HashSet<int>();
        Each((id, _) => found.Add(id));
        return found;
    }

    /// <summary>All of those but the ones that were there before: these processors, and before the work of other programs. How many there were.</summary>
    public static int Lift(HashSet<int> before, uint[] sets)
    {
        var count = 0;
        Each((id, thread) =>
        {
            if (before.Contains(id)) return;
            Win.SetThreadSelectedCpuSets(thread, sets, sets.Length);
            Win.SetThreadPriority(thread, Win.AboveNormal);
            count++;
        });
        return count;
    }

    private static void Each(Action<int, nint> what)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393)) return;     // names of threads are as old as that
        try
        {
            using var me = Process.GetCurrentProcess();
            foreach (ProcessThread t in me.Threads)
                using (t)
                {
                    var thread = Win.OpenThread(Win.SetInformation | Win.SetLimitedInformation | Win.QueryLimitedInformation, false, t.Id);
                    if (thread == 0) continue;      // it has just ended
                    try
                    {
                        if (Win.GetThreadDescription(thread, out var text) < 0) continue;
                        var name = Marshal.PtrToStringUni(text);
                        Win.LocalFree(text);
                        if (name?.Contains("-intra-op-") == true) what(t.Id, thread);
                    }
                    finally { Win.CloseHandle(thread); }
                }
        }
        // Without it a decode is only slower.
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { Log.Error("ears", e); }
    }

    private static class Win
    {
        public const uint SetInformation = 0x20, SetLimitedInformation = 0x400, QueryLimitedInformation = 0x800;
        public const int AboveNormal = 1;
        [DllImport("kernel32.dll")] public static extern nint GetCurrentThread();
        [DllImport("kernel32.dll")] public static extern nint OpenThread(uint access, bool inherit, int id);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
        [DllImport("kernel32.dll")] public static extern nint LocalFree(nint memory);
        [DllImport("kernel32.dll")] public static extern int GetThreadDescription(nint thread, out nint text);
        [DllImport("kernel32.dll")] public static extern bool SetThreadPriority(nint thread, int priority);
        [DllImport("kernel32.dll")] public static extern bool SetThreadSelectedCpuSets(nint thread, uint[] sets, int count);
        [DllImport("kernel32.dll")] public static extern bool GetSystemCpuSetInformation(byte[]? info, int length, out int need, nint process, uint flags);
    }
}
