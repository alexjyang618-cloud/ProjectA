using Cue.App.Input;
using Cue.Core.Sight;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// Feeds <see cref="PointerRest"/>: from the timer of <see cref="Voice.Keys"/>, about once a second, and from every read. It has no hook and no timer of
/// its own, and keeps one number for the window, never its title.
/// </summary>
internal static class PointerWatch
{
    private static readonly PointerRest Rest = new();

    public static void See(int x, int y)
    {
        var front = GetForegroundWindow();
        See(x, y, front == 0 || AppWindow.Own(front) ? null : PointerRest.Window(front, Title(front)));
    }

    private static void See(int x, int y, int? window) => Rest.Saw(x, y, Environment.TickCount64, window, Sender.Mine(x, y));

    /// <summary>From inside the key hook, which has to answer at once: two quick questions to Windows, and only for keys that write.</summary>
    public static void Key(uint vk)
    {
        if (PointerRest.Writes(vk) && !AppWindow.Own(GetForegroundWindow())) Rest.Typed(Environment.TickCount64);
    }

    /// <summary>Where the pointer is, when the owner means something with it and it lies over this window and nothing else.</summary>
    public static POINT? On(AppWindow front)
    {
        var (x, y) = Sender.Pointer;
        var window = PointerRest.Window(front.Hwnd, Title(front.Hwnd));
        See(x, y, window);
        if (Sender.Mine(x, y) || !Rest.Means(Environment.TickCount64, window)) return null;
        var at = new POINT { X = x, Y = y };
        // Windows looks through Cue's overlay here when clicks go through it. When they do not, the pointer is on Cue.
        var top = GetAncestor(WindowFromPoint(at), GA_ROOT);
        if (top == 0 || AppWindow.Own(top)) return null;
        return top == front.Hwnd || front.IsDesktop && ClassName(top) is "Progman" or "WorkerW" || front.Popups().Contains(top) ? at : null;
    }
}
