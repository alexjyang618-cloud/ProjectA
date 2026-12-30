using System.Runtime.InteropServices;
using Cue.Core;

namespace Cue.App.Start;

/// <summary>Whether the screen of this Windows user is locked, or another user has it. It only asks Windows, and changes nothing.</summary>
internal static class LockWatch
{
    private const int InfoEx = 25, Active = 0;
    /// <summary>WTSINFOEXW: the level, then of the first level the session, its state and its flags.</summary>
    private const int StateAt = 12, FlagsAt = 16, Enough = 20;

    /// <summary>What Windows said last when the session was locked or unlocked, for when it does not answer.</summary>
    public static volatile bool Told;

    public static bool Locked()
    {
        if (!WTSQuerySessionInformationW(0, -1, InfoEx, out var at, out var size)) { Log.Info("lock", $"Windows does not say ({Marshal.GetLastWin32Error()})"); return Told; }
        try
        {
            if (size < Enough) return Told;
            // 0: locked, 1: not. Anything else is "not known".
            return Marshal.ReadInt32(at, StateAt) != Active || Marshal.ReadInt32(at, FlagsAt) switch { 0 => true, 1 => false, _ => Told };
        }
        finally { WTSFreeMemory(at); }
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool WTSQuerySessionInformationW(nint server, int session, int what, out nint data, out int size);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint data);
}
