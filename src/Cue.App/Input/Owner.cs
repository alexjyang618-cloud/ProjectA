using System.Runtime.InteropServices;
using Cue.App.Screen;
using Cue.Core.Session;
using static Cue.App.Input.InputNative;

namespace Cue.App.Input;

/// <summary>
/// What the owner's own hands do, as far as Cue has to know it to stay out of their way: when they last pressed something, and whether that may
/// have led to another window. Never which key or where. <see cref="Voice.Keys"/> tells it; without that (the checks) nobody seems to be there.
/// </summary>
internal static class Owner
{
    private static long inputAt = long.MinValue / 2, switchedAt = long.MinValue / 2, clickedAt = long.MinValue / 2;

    /// <summary>The last click in another window than Cue's, or key that may lead to one.</summary>
    public static long SwitchedAt => Volatile.Read(ref switchedAt);

    /// <summary>The last click of theirs, wherever it was, or Alt+Tab and the like: whatever is in front after that is what they wanted.</summary>
    public static long ChoseAt => Volatile.Read(ref clickedAt);

    /// <param name="switches">It may bring another window to the front.</param>
    public static void Pressed(bool switches, bool chooses = false)
    {
        var now = Environment.TickCount64;
        Volatile.Write(ref inputAt, now);
        if (chooses) Volatile.Write(ref clickedAt, now);
        if (switches) Volatile.Write(ref switchedAt, now);
    }

    /// <summary>The front can change for a moment without getting between their hands and their work.</summary>
    public static bool Rests()
    {
        var held = new[] { 0x01, 0x02, 0x04, 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);
        const int moving = 0x2, menu = 0x4, systemMenu = 0x8, popup = 0x10;
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        var busy = GetGUIThreadInfo(ScreenNative.GetWindowThreadProcessId(ScreenNative.GetForegroundWindow(), out _), ref info) && (info.flags & (moving | menu | systemMenu | popup)) != 0;
        return SideBySide.MayBorrow(Environment.TickCount64 - Volatile.Read(ref inputAt), held, busy);
    }

    // ---- while Cue has something of theirs ----

    /// <summary>Keeps back what they type for this window, and sends it on when that window is in front again; into any other one nothing goes. Set by <see cref="Voice.Keys"/>.</summary>
    public static Action<nint>? HoldKeys { get; set; }
    public static Action? PassKeys { get; set; }

    /// <summary>Their pointer, while Cue has it for a drag or to rest it somewhere.</summary>
    public static readonly LentPointer Pointer = new();
}
