using Cue.App.Input;
using Cue.Core;
using Cue.Core.Session;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// The window that a job works in, while the owner may be in another one. Looks, pictures and hands go by it and not by what is in front, so
/// nothing of the owner's other windows gets into a job. It goes along when Cue itself brings up another window (<see cref="SideBySide.Follows"/>
/// says when), and back when that is closed. One job runs at a time. Safe from any thread; only quick questions to Windows.
/// </summary>
internal static class Workplace
{
    private static readonly Lock Gate = new();
    /// <summary>Where the job was before, the newest last: a dialog closes, and it goes on in the window behind it.</summary>
    private static readonly List<nint> Before = [];
    /// <summary>The windows of its program that were there when Cue did something last.</summary>
    private static HashSet<nint> known = [];
    private static nint at, home;
    private static long actedAt = long.MinValue / 2;
    private static bool doing, opens;

    /// <summary>0: no job stays anywhere, and what is in front counts.</summary>
    public static nint At => Volatile.Read(ref at);
    public static bool On => At != 0;

    /// <summary>The window the owner was working in when Cue began to bring up another one. 0: they were not, or it is over.</summary>
    public static nint Home => Volatile.Read(ref home);

    public static void Stay(nint window)
    {
        lock (Gate)
        {
            Before.Clear();
            (known, actedAt, doing, opens) = ([], long.MinValue / 2, false, false);
            given = 0;
            Volatile.Write(ref home, 0);
            Volatile.Write(ref at, window);
        }
    }

    /// <summary>Cue is about to do something: what comes up now is from that.</summary>
    public static void Acts(bool brings)
    {
        var front = GetForegroundWindow();
        lock (Gate)
        {
            if (at == 0) return;
            (doing, opens, actedAt, known) = (true, brings, Environment.TickCount64, Siblings(at));
            // What comes up now is meant to. The owner gets the front back when the step is over, and not in the middle of it.
            if (brings) given = 0;
            Volatile.Write(ref home, brings && AppWindow.Real(front) && !Has(front) ? front : 0);
        }
    }

    public static void Acted() { lock (Gate) { if (doing) actedAt = Environment.TickCount64; doing = false; Volatile.Write(ref home, 0); } }

    private static nint given;
    private static long givenAt;
    /// <summary>A program may bring itself forward once more when it has worked through what Cue did, such as a browser after something was dropped in it.</summary>
    private const int AgainMs = 2000;

    /// <summary>The owner has the front again, in this window. 0: Cue is about to take it.</summary>
    public static void Returned(nint home) { lock (Gate) (given, givenAt, times) = (home, Environment.TickCount64, 0); }
    private static int times;

    /// <summary>
    /// The window of the job is in front although the owner has the front and has chosen nothing else since: it came by itself. Gives the owner's window,
    /// or 0. Asked by the key hook, so it is quick.
    /// </summary>
    public static nint Slipped(nint front)
    {
        var home = Volatile.Read(ref given);
        var since = Volatile.Read(ref givenAt);
        return home != 0 && front != home && Environment.TickCount64 - since <= AgainMs && Owner.ChoseAt < since && Has(front) && IsWindow(home) ? home : 0;
    }

    /// <summary>The window of the job took the front back that Cue had just returned, and the owner has clicked nothing since: they get it once more.</summary>
    private static bool Again(nint window)
    {
        nint home;
        lock (Gate)
        {
            if (Slipped(window) is not (not 0 and var owner)) return false;
            home = owner;
            // Not for ever: two programs may both insist.
            if (++times > 3) { given = 0; Owner.PassKeys?.Invoke(); return false; }
        }
        Owner.HoldKeys?.Invoke(home);
        _ = Worker.Run("Cue front back", () =>
        {
            try { var back = Raise.To(home, CancellationToken.None); if (back) Sender.LastWord(); return back; }
            finally { Owner.PassKeys?.Invoke(); Log.Info("work", "a window came forward by itself, and the owner has the front back"); }
        });
        return true;
    }

    /// <summary>Another window is in front now, or Cue has put this one there itself.</summary>
    public static void Came(nint window, bool ours = false)
    {
        if (!ours && Again(window)) return;
        if (!On || !AppWindow.Real(window)) return;
        window = AppWindow.Home(window);
        lock (Gate)
        {
            if (at == 0 || window == at) return;
            if (ours || Follows(Belongs(window))) Go(window);
        }
    }

    /// <summary>The window to look at and to act in. -1: it is closed, and nothing came up for the job in its place.</summary>
    public static nint Now()
    {
        lock (Gate)
        {
            if (at == 0) return 0;
            if (!There(at))
            {
                if (Before.FindLast(There) is not 0 and var last) { Before.Remove(last); Volatile.Write(ref at, last); }
                // Cue has closed the last one itself, and Windows has put the next one in front.
                else if (AppWindow.Home(GetForegroundWindow()) is var next && AppWindow.Real(next) && Follows(false)) Volatile.Write(ref at, next);
                else return -1;
            }
            // A question of the program that came up while the owner was in another window never gets to the front. The window behind it is dead until it is answered.
            if (!IsWindowEnabled(at) && GetLastActivePopup(at) is not 0 and var asks && asks != at && There(asks)) Go(asks);
            // So does a second window of the same program.
            else if (known.Count > 0 && Follows(false) && Siblings(at).FirstOrDefault(w => !known.Contains(w) && w != at) is not 0 and var fresh) { known.Add(fresh); Go(fresh); }
            return at;
        }
    }

    /// <summary>This window is the one the job works in, or belongs to it: its menus and dialogs, and the window behind its dialog. Asked by the key hook, so it is quick.</summary>
    public static bool Has(nint window) => At is not 0 and var now && window != 0 && (window == now || Belongs(window));

    /// <summary>The owner is in another window than the job.</summary>
    public static bool Elsewhere => On && GetForegroundWindow() is var front && AppWindow.Real(front) && !Has(front);

    private static void Go(nint window)
    {
        Before.Remove(window);
        if (There(at)) Before.Add(at);
        if (Before.Count > 8) Before.RemoveAt(0);
        Volatile.Write(ref at, window);
        Log.Info("work", "the job goes on in another window");
    }

    private static bool Follows(bool belongs)
    {
        var now = Environment.TickCount64;
        return SideBySide.Follows(now, Owner.SwitchedAt, doing ? now : actedAt, opens, belongs);
    }

    private static bool Belongs(nint window)
    {
        var now = at;
        if (now == 0 || Pid(window) != Pid(now)) return false;
        return OwnedBy(window, now) || OwnedBy(now, window) || AppWindow.IsMenu(window);
    }

    private static bool OwnedBy(nint window, nint owner)
    {
        for (var n = 0; n < 8 && (window = GetWindow(window, GW_OWNER)) != 0; n++) if (window == owner) return true;
        return false;
    }

    /// <summary>An open Start menu or search box is hidden when it closes, not gone.</summary>
    private static bool There(nint window) => IsWindow(window) && IsWindowVisible(window) && !(ClassName(window) == "Windows.UI.Core.CoreWindow" && Cloaked(window));

    private static HashSet<nint> Siblings(nint window)
    {
        var pid = Pid(window);
        var all = new HashSet<nint>();
        EnumWindows((h, _) => { if (Pid(h) == pid && AppWindow.Listed(h)) all.Add(h); return all.Count < 60; }, 0);
        return all;
    }
}
