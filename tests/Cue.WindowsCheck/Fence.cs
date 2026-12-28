using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.App.Input;
using Cue.App.Screen;

namespace Cue.WindowsCheck;

/// <summary>A press, a turn of the wheel or a key would have reached a window that the check has not opened. Nothing was sent.</summary>
internal sealed class FenceException(string why) : Exception(why);

/// <summary>
/// The checks may run on the PC of somebody who has windows open. A check once closed a program of the owner's with a click at a place that nobody had
/// looked at. So right before every press, every turn of the wheel and every key, whether it plays the owner's hand or is Cue's own, the window that
/// would get it is asked for. It has to be one of this process, of a process this one has started, or one that a check says it has opened. At the first
/// that is not, nothing is sent any more, by anybody, and the run ends. On a server of GitHub there is nobody, and the fence is down.
/// </summary>
internal static class Fence
{
    private static readonly HashSet<nint> Windows = [];
    private static readonly ConcurrentDictionary<int, bool> Known = new();
    private static volatile string? broken;

    public static bool On { get; } = Environment.GetEnvironmentVariable("CI") != "true";
    /// <summary>Why the run has to end, or null.</summary>
    public static string? Broken => broken;

    /// <summary>Cue's own hands ask as well, for as long as this process lives.</summary>
    public static void Raise() { if (On) Sender.Guard = hwnd => Ask(hwnd, "Cue"); }

    /// <summary>A check has opened this window through a program that was not running before.</summary>
    public static void Opened(nint hwnd) { lock (Windows) Windows.Add(hwnd); Known[ScreenNative.Pid(hwnd)] = true; }

    /// <summary>This process or one that it has started, directly or not.</summary>
    public static bool Started(int pid)
    {
        if (pid <= 4) return false;
        if (pid == Environment.ProcessId || Known.TryGetValue(pid, out var yes) && yes) return true;
        var parents = Parents();
        var at = pid;
        for (var n = 0; n < 12 && parents.TryGetValue(at, out var up) && up > 4; n++, at = up)
            if (up == Environment.ProcessId && Younger(pid)) return Known[pid] = true;
        return false;
    }

    /// <summary>Numbers of processes are used again, so a parent of that number may be another one by now.</summary>
    private static bool Younger(int pid)
    {
        try { using var p = Process.GetProcessById(pid); using var me = Process.GetCurrentProcess(); return p.StartTime >= me.StartTime; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    public static bool Mine(nint hwnd)
    {
        if (!On) return true;
        var root = ScreenNative.GetAncestor(hwnd, ScreenNative.GA_ROOT) is not 0 and var top ? top : hwnd;
        if (root == 0) return false;
        lock (Windows) if (Windows.Contains(root)) return true;
        return Started(ScreenNative.Pid(root));
    }

    public static void Ask(nint hwnd, string whose)
    {
        if (!On) return;
        if (broken is { } why) throw new FenceException(why);
        if (Mine(hwnd)) return;
        // Of a window that is not ours only what kind it is, never its title.
        var program = "nothing";
        try { if (ScreenNative.Pid(hwnd) is not 0 and var pid) { using var p = Process.GetProcessById(pid); program = p.ProcessName; } } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        broken = $"STOPPED: an input of {whose} would have gone to {program} ({ScreenNative.ClassName(hwnd)}), which no check has opened. Nothing was sent, and nothing will be";
        throw new FenceException(broken);
    }

    public static void Keys(string whose = "the pretended owner") { if (On) Ask(ScreenNative.GetForegroundWindow(), whose); }
    public static void At(int x, int y, string whose = "the pretended owner") { if (On) Ask(ScreenNative.WindowFromPoint(new() { X = x, Y = y }), whose); }
    public static void Pointer(string whose = "the pretended owner") { var (x, y) = Sender.Pointer; At(x, y, whose); }

    private static Dictionary<int, int> Parents()
    {
        var all = new Dictionary<int, int>();
        var snap = CreateToolhelp32Snapshot(2, 0);
        if (snap is 0 or -1) return all;
        try
        {
            var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            for (var ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e)) all[(int)e.th32ProcessID] = (int)e.th32ParentProcessID;
        }
        finally { CloseHandle(snap); }
        return all;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID; public nuint th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(nint snap, ref PROCESSENTRY32W e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(nint snap, ref PROCESSENTRY32W e);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
}
