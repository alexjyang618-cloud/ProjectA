using Cue.App.Screen;
using static Cue.App.Input.InputNative;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// Mouse input as messages to one window. The owner's pointer has no part in it, and neither has the front: a page takes such a click as a real one
/// while the owner types in another window. Only for the kinds of window where that was measured (docs/MEASUREMENTS.md). WPF, WinUI and Store
/// apps ask Windows where the pointer is or whether its button is down, and ignore it.
/// These messages go straight to the window, so no hook sees them and they carry no <see cref="Hands.Tag"/>.
/// </summary>
internal static class Posted
{
    private const uint WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A,
        WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_NCHITTEST = 0x84;
    private const int MK_LBUTTON = 1, MK_RBUTTON = 2, MK_SHIFT = 4, MK_CONTROL = 8, HTCLIENT = 1;

    /// <param name="Hwnd">Who gets the messages.</param>
    /// <param name="Browser">Drawn by the engine of Chrome and Edge. It also believes the message about Ctrl and Shift.</param>
    internal readonly record struct To(nint Hwnd, bool Browser);

    /// <summary>The part of this window that would get a click there and is known to take it as a message. Null: it needs a real one, or something lies over it.</summary>
    public static To? At(int x, int y, AppWindow front)
    {
        if (front.IsDesktop) return null;
        var hit = WindowFromPoint(new ScreenNative.POINT { X = x, Y = y });
        // A window of Cue lies there and lets the click through. The real one does that by itself.
        if (hit == 0 || AppWindow.Own(hit)) return null;
        var top = GetAncestor(hit, GA_ROOT);
        if (!Hands.Its(top, front)) return null;
        hit = Deepest(top, x, y);
        for (var h = hit; h != 0; h = h == top ? 0 : InputNative.GetParent(h))
        {
            if (!ClassName(h).StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) continue;
            // To the whole window and not to the part with the page: that one passes nothing on while the page counts as hidden.
            return Inside(h, x, y) ? new To(h, true) : null;
        }
        return Classic(ClassName(hit)) && Inside(hit, x, y) ? new To(hit, false) : null;
    }

    /// <summary>The controls of Windows itself, and those of Windows Forms.</summary>
    private static bool Classic(string kind) => kind is "Button" or "Edit" or "ListBox" || kind.StartsWith("WindowsForms10.", StringComparison.Ordinal);

    /// <summary>In the window and not on its frame: a press on the X or on a scroll bar of the frame waits for the real button.</summary>
    private static bool Inside(nint hwnd, int x, int y) => SendMessageTimeoutW(hwnd, WM_NCHITTEST, 0, Place(x, y), SMTO_ABORTIFHUNG, 200, out var part) != 0 && part == HTCLIENT;

    /// <summary>The window inside this one at that place, whatever lies over it.</summary>
    private static nint Deepest(nint hwnd, int x, int y)
    {
        const uint hidden = 1, disabled = 2, seeThrough = 4;
        for (var n = 0; n < 16; n++)
        {
            var at = new InputNative.POINT { X = x, Y = y };
            if (!ScreenToClient(hwnd, ref at) || ChildWindowFromPointEx(hwnd, at, hidden | disabled | seeThrough) is not (not 0 and var child) || child == hwnd) break;
            hwnd = child;
        }
        return hwnd;
    }

    private static nint Place(int x, int y) => unchecked((nint)(int)((uint)(ushort)x | (uint)(ushort)y << 16));

    private static nint In(nint hwnd, int x, int y)
    {
        var at = new InputNative.POINT { X = x, Y = y };
        ScreenToClient(hwnd, ref at);
        return Place(at.X, at.Y);
    }

    private static void Send(nint hwnd, uint what, nint how, nint where)
    {
        Sender.Guard?.Invoke(GetAncestor(hwnd, GA_ROOT));
        if (!PostMessageW(hwnd, what, how, where)) throw new InputRefusedException();
    }

    /// <param name="held">Ctrl or Shift, for a browser only.</param>
    public static void Click(To to, int x, int y, int count, bool right, ushort held = 0)
    {
        Sender.Count();
        var at = In(to.Hwnd, x, y);
        var keys = held == KeyCodes.Ctrl ? MK_CONTROL : held == KeyCodes.Shift ? MK_SHIFT : 0;
        var (down, up, button) = right ? (WM_RBUTTONDOWN, WM_RBUTTONUP, MK_RBUTTON) : (WM_LBUTTONDOWN, WM_LBUTTONUP, MK_LBUTTON);
        Send(to.Hwnd, WM_MOUSEMOVE, keys, at);
        for (var n = 0; n < count; n++)
        {
            // Windows says itself which press is the second of two. A browser counts for itself.
            Send(to.Hwnd, n == 1 && !right && !to.Browser ? WM_LBUTTONDBLCLK : down, button | keys, at);
            Send(to.Hwnd, up, keys, at);
        }
    }

    /// <summary>One notch is 120. Positive scrolls down.</summary>
    public static void Wheel(To to, int x, int y, int notches)
    {
        Sender.Count();
        // The one message of the mouse that names a place on the screen and not in the window.
        Send(to.Hwnd, WM_MOUSEWHEEL, unchecked((nint)(int)((uint)(ushort)(short)(-120 * notches) << 16)), Place(x, y));
    }

    /// <summary>A key without any other held. The browser makes the character of it itself: sent as well, Enter would come twice.</summary>
    public static void Key(To to, ushort vk)
    {
        Sender.Count();
        var scan = (nint)MapVirtualKeyW(vk, 0) << 16;
        Send(to.Hwnd, WM_KEYDOWN, vk, scan | 1);
        Send(to.Hwnd, WM_KEYUP, vk, unchecked((nint)(int)0xC0000001) | scan);
    }
}
