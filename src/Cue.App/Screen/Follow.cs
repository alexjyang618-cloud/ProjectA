using Cue.Core;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// Where the control that is shown to the owner is now. One question to its app each time, on a thread that may hang with it; never on the
/// UI thread. A place in a picture, and a target with no element behind it, such as text that was recognised in a picture, goes with its window.
/// </summary>
internal sealed class Follow(Eyes eyes, Mark mark)
{
    /// <summary>A list or a page that is slow for a moment has not lost its control.</summary>
    private const int Patience = 2000;
    /// <summary>To look for it in the whole window costs more than to ask it.</summary>
    private const int Again = 900;

    private readonly nint window = (nint)mark.Seen.Handle;
    private readonly int app = AppWindow.Of((nint)mark.Seen.Handle, wait: false)?.AppPid ?? 0;
    private readonly Box frame = Bounds((nint)mark.Seen.Handle);
    private readonly string title = Title((nint)mark.Seen.Handle);
    private readonly Node? first = mark.Control is { } c ? eyes.NodeOf(mark.Seen, c) : null;
    private Node? node = mark.Control is { } c ? eyes.NodeOf(mark.Seen, c) : null;
    private long answered = Environment.TickCount64, searched;
    private Box? last;

    /// <summary>The part of it that the owner can see, in screen pixels. Null: none.</summary>
    public Box? Look()
    {
        if (window != 0 && (!IsWindow(window) || !IsWindowVisible(window) || IsIconic(window)) || Away()) return last = null;
        return last = first is null ? Place() : Control();
    }

    private Box? Place()
    {
        var now = Bounds(window);
        // Another size, or another title: another document, or another zoom. Whatever was there has moved to where nobody knows.
        if (Title(window) != title || Math.Abs(now.W - frame.W) > 1 || Math.Abs(now.H - frame.H) > 1) return null;
        return Seen(mark.Place with { X = mark.Place.X + now.X - frame.X, Y = mark.Place.Y + now.Y - frame.Y }, false);
    }

    private Box? Control()
    {
        var now = Environment.TickCount64;
        var gone = true;
        var live = node is null ? null : eyes.Uia.Again(node, out gone);
        // A list that scrolls reuses its rows, and a page that is drawn anew makes new ones.
        if (live is not null && live.Type is Kind.ListItem or Kind.DataItem or Kind.TreeItem && !Choose.Names(first!.Name, live.Name)) (live, gone) = (null, true);
        if (live is null && !gone) return now - answered < Patience ? last : null;
        if (live is null && now - searched > Again)
        {
            searched = now;
            live = eyes.Uia.Find(window, first!);
        }
        node = live ?? (gone ? null : node);
        if (live is null) return null;
        answered = now;
        // A program that hides a control still answers for it, with the place where it was. Its window says that it cannot be seen.
        if (Uia.Window(live) is not 0 and var own && !IsWindowVisible(own)) return null;
        return Uia.Hidden(live) ? null : Seen(live.Box, live.Popup);
    }

    /// <summary>What of it lies in its window and on a monitor, and is not under another window.</summary>
    private Box? Seen(Box box, bool popup)
    {
        box = Choose.Meet(box, VirtualDesktop);
        if (!popup && window != 0) box = Choose.Meet(box, Bounds(window));
        if (box.W < 3 || box.H < 3) return null;
        var pid = Pid(window);
        for (var i = 0; i < 9; i++)
        {
            var at = new POINT { X = (int)(box.X + box.W * (i % 3 + 0.5) / 3), Y = (int)(box.Y + box.H * (i / 3 + 0.5) / 3) };
            // Windows looks through the ring and the overlay here, as it does for the owner's click. The settings of Cue are in the way like any window.
            var top = GetAncestor(WindowFromPoint(at), GA_ROOT);
            // The menu of a Store app belongs to the app, and its window to the frame around it.
            if (top == window || top != 0 && Pid(top) is var its && (its == pid || its == app)) return box;
        }
        return null;
    }
}
