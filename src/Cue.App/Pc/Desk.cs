// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;
using static Cue.App.Pc.PcNative;

namespace Cue.App.Pc;

/// <summary>The windows on the desktop: finding, raising, closing and placing them.</summary>
internal static class Desk
{
    // ---- finding ----

    /// <summary>The desktop, the taskbar, Start, search and other surfaces that are not an app's window.</summary>
    private static readonly HashSet<string> ShellClasses =
    [
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow", "tooltips_class32", "SysShadow",
    ];

    public static bool IsShell(nint w) => w == 0 || w == GetShellWindow() || ShellClasses.Contains(ClassName(w));

    /// <summary>A window the owner would find with Alt+Tab on this desktop. Cue's own never count.</summary>
    public static bool IsApp(nint w)
    {
        if (!IsWindowVisible(w) || Pid(w) == Environment.ProcessId) return false;
        var ex = ExStyle(w);
        if ((ex & WS_EX_APPWINDOW) == 0 && ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 || GetWindow(w, GW_OWNER) != 0)) return false;
        return Title(w).Length > 0 && !IsShell(w) && !Cloaked(w);
    }

    /// <summary>App windows, the front one first.</summary>
    public static List<nint> All()
    {
        var list = new List<nint>();
        EnumWindows((w, _) => { if (IsApp(w)) list.Add(w); return true; }, 0);
        return list;
    }

    /// <summary>The process that a window belongs to. A Store app's window belongs to a frame host; the app itself is a child window.</summary>
    public static int AppPid(nint w)
    {
        var pid = Pid(w);
        if (ClassName(w) != "ApplicationFrameWindow") return pid;
        var inner = 0;
        EnumChildWindows(w, (child, _) => { var p = Pid(child); if (p == pid || p == 0) return true; inner = p; return false; }, 0);
        return inner != 0 ? inner : pid;
    }

    /// <summary>The program's file name in lower case, or "".</summary>
    public static string ExeOf(nint w) => AppCatalog.FileName(ExePath(AppPid(w))).ToLowerInvariant();

    /// <summary>The app id, from the window itself or from its package.</summary>
    public static string AppIdOf(nint w)
    {
        try { return WindowAppId(w) is { Length: > 0 } id ? id : PackageId(AppPid(w)); }
        catch (COMException) { return ""; }
    }

    public static bool InFront(nint w)
    {
        var front = GetForegroundWindow();
        return front != 0 && (front == w || GetAncestor(front, GA_ROOTOWNER) == w);
    }

    // ---- raising ----

    /// <summary>
    /// Brings a window to the front. Windows lets only the app with the last input do that, so this tries several ways, the
    /// quietest first. False when Windows kept refusing or the app hangs.
    /// </summary>
    public static async Task<bool> RaiseAsync(nint w, CancellationToken ct)
    {
        if (InFront(w) && !IsIconic(w)) { Screen.Workplace.Came(w, ours: true); return true; }
        // On a worker: another app's window can hold up the caller for as long as that app hangs.
        var work = Task.Run(() => Raise(w), CancellationToken.None);
        // A job that runs goes on in this window.
        Screen.Workplace.Came(w, ours: true);
        try { return await work.WaitAsync(TimeSpan.FromSeconds(3), ct); }
        catch (TimeoutException) { return InFront(w); }
    }

    private static (nint Window, long At) opened;

    /// <summary>Cue has just opened this window. Until it is done loading it may come to the front once more by itself.</summary>
    public static void JustOpened(nint w) => opened = (w, Environment.TickCount64);

    private static bool Raise(nint w)
    {
        if (!IsWindow(w) || IsHungAppWindow(w)) return false;
        if (IsIconic(w)) { ShowWindowAsync(w, SW_RESTORE); Until(() => !IsIconic(w), 500); }
        var clock = Stopwatch.StartNew();
        for (int way = 1, lost = 0; way <= 5; way++)
        {
            if (!Bring(w, way)) continue;
            if (Stays(w))
            {
                if (way > 1 || lost > 0) Log.Info("desk", $"raised in way {way}, lost the front {lost} times, {clock.ElapsedMilliseconds} ms");
                return true;
            }
            // Another window took the front back: once more from the start.
            if (++lost > 3 || clock.ElapsedMilliseconds > 1500) break;
            way = 0;
        }
        Log.Info("desk", $"not raised in {clock.ElapsedMilliseconds} ms, front is {(IsShell(GetForegroundWindow()) ? "Windows" : "another app")}");
        return InFront(w);
    }

    /// <summary>One way to the front, the quietest first. True when the window is there.</summary>
    private static bool Bring(nint w, int way)
    {
        // A window behind its own dialog cannot take input; the dialog is what the owner needs.
        nint goal = IsWindowEnabled(w) || GetLastActivePopup(w) is not (not 0 and var popup) || !IsWindowVisible(popup) ? w : popup;
        // Windows says at once when it refuses, so only a yes is waited for.
        bool Took(bool agreed, int ms) => agreed ? Until(() => InFront(w), ms) : InFront(w);
        switch (way)
        {
            case 1: return Took(SetForegroundWindow(goal), 40);
            case 2: Nudge(); return Took(SetForegroundWindow(goal), 80);
            case 3:
                // Joining the front window's thread shares its right to choose. Never with a hung one: that would hang this thread too.
                var front = GetForegroundWindow();
                if (front == 0 || !Responds(front, 200)) return InFront(w);
                MakeQueue();
                uint theirs = GetWindowThreadProcessId(front, out _), mine = GetCurrentThreadId();
                var joined = theirs != 0 && theirs != mine && AttachThreadInput(mine, theirs, true);
                bool yes;
                try { BringWindowToTop(goal); yes = SetForegroundWindow(goal); }
                finally { if (joined) AttachThreadInput(mine, theirs, false); }
                return Took(yes, 60);
            // Alt unlocks the foreground as well. The key after it is one that no keyboard has, so Alt alone opens no menu.
            case 4: Tap(0x12, 0xE8); return Took(SetForegroundWindow(goal), 80);
            default: SwitchToThisWindow(goal, true); return Took(true, 150);
        }
    }

    /// <summary>
    /// The window is still in front a moment later. One that Cue opened a second ago, Explorer above all, takes the front again
    /// when it has loaded (seen on Windows Server 2025), so next to such a window this looks longer.
    /// </summary>
    private static bool Stays(nint w)
    {
        var (other, at) = opened;
        var fresh = other != 0 && other != w && Environment.TickCount64 - at < 2500 && IsWindow(other);
        return !Until(() => !InFront(w), fresh ? 300 : 20);
    }

    /// <summary>The window's thread takes messages. Asking hung apps this way costs at most the given time.</summary>
    private static bool Responds(nint w, uint ms) => SendMessageTimeoutW(w, 0, 0, null, SMTO_ABORTIFHUNG, ms, out _) != 0;

    internal static bool Until(Func<bool> done, int ms)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.ElapsedMilliseconds >= ms) return false;
            Thread.Sleep(8);
        }
        return true;
    }

    internal static async Task<bool> UntilAsync(Func<bool> done, int ms, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.ElapsedMilliseconds >= ms) return false;
            await Task.Delay(15, ct);
        }
        return true;
    }

    // ---- what the steps do ----

    /// <summary>A window by its number in the list Claude saw, or the reason why it cannot be used.</summary>
    private static (OpenWindow? Window, StepResult? Miss) Pick(int number, ScreenState seen)
    {
        var w = seen.Windows.FirstOrDefault(o => o.N == number);
        if (w is null) return (null, StepResult.Miss($"there is no window {number} in the list"));
        // A window that is closing stays valid for a moment after it has gone from the screen.
        if (!IsWindow((nint)w.Handle) || !IsWindowVisible((nint)w.Handle)) return (null, StepResult.Miss($"window {number} ({Name(w)}) is no longer open"));
        return (w, null);
    }

    private static string Name(OpenWindow w) => Words.Short(w.App.Length > 0 ? w.App : "the window", 40);
    private static StepResult Admin(OpenWindow w, string what) => StepResult.Miss($"{Name(w)} runs as administrator, so Windows does not let Cue {what} it");
    private static StepResult Hung(OpenWindow w) => StepResult.Miss($"{Name(w)} is not responding");

    public static async Task<StepResult> FocusAsync(int number, ScreenState seen, CancellationToken ct)
    {
        var (w, miss) = Pick(number, seen);
        if (w is null) return miss!;
        if (IsHungAppWindow((nint)w.Handle)) return Hung(w);
        return await RaiseAsync((nint)w.Handle, ct) ? StepResult.Did($"brought {Name(w)} to the front") : StepResult.Miss($"Windows did not let Cue bring {Name(w)} to the front");
    }

    public static async Task<StepResult> CloseAsync(int number, ScreenState seen, CancellationToken ct)
    {
        var (w, miss) = Pick(number, seen);
        if (w is null) return miss!;
        var h = (nint)w.Handle;
        // WM_CLOSE to the desktop or the taskbar opens the shut-down dialog.
        if (IsShell(h)) return StepResult.Miss("that is part of Windows, not an app window");
        if (!PostMessageW(h, WM_CLOSE, 0, 0))
            return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? Admin(w, "close") : StepResult.Miss($"{Name(w)} could not be asked to close");
        bool Gone() => !IsWindow(h) || !IsWindowVisible(h);
        // A window that takes no more input has a question of its own open.
        await UntilAsync(() => Gone() || !IsWindowEnabled(h), 1500, ct);
        if (Gone()) return StepResult.Did($"closed {Name(w)}");
        if (IsWindowEnabled(h) && !await Task.Run(() => Responds(h, 250), ct)) return Hung(w);
        // Never force it: what holds it open is most likely a question about unsaved work, so the owner gets to see that.
        await RaiseAsync(h, ct);
        return StepResult.Did(IsWindowEnabled(h) ? $"asked {Name(w)} to close; it is still open and may be asking whether to save" : $"asked {Name(w)} to close; it is asking a question first, probably whether to save");
    }

    public static async Task<StepResult> MinimizeAsync(int number, ScreenState seen, CancellationToken ct)
    {
        var (w, miss) = Pick(number, seen);
        if (w is null) return miss!;
        var h = (nint)w.Handle;
        ShowWindowAsync(h, SW_MINIMIZE);
        if (await UntilAsync(() => IsIconic(h) || !IsWindowVisible(h), 1000, ct)) return StepResult.Did($"minimized {Name(w)}");
        return Blocked(h) ? Admin(w, "minimize") : IsHungAppWindow(h) ? Hung(w) : StepResult.Miss($"{Name(w)} cannot be minimized");
    }

    public static async Task<StepResult> SnapAsync(int number, Slot slot, ScreenState seen, CancellationToken ct)
    {
        var (w, miss) = Pick(number, seen);
        if (w is null) return miss!;
        var h = (nint)w.Handle;
        if (Blocked(h)) return Admin(w, "move");
        // An app that is still loading answers late; one that has not answered by now would not move either.
        if (!await Task.Run(() => Responds(h, 1500), ct)) return Hung(w);

        if (slot == Slot.Full && (Style(h) & WS_MAXIMIZEBOX) != 0)
        {
            ShowWindowAsync(h, SW_MAXIMIZE);
            var full = await UntilAsync(() => IsZoomed(h), 1000, ct);
            await RaiseAsync(h, ct);
            return full ? StepResult.Did($"maximized {Name(w)}") : StepResult.Miss($"{Name(w)} did not let itself be maximized");
        }
        var area = WorkArea(h);
        var goal = SlotMap.Place(slot, new Box(area.Left, area.Top, area.Width, area.Height));
        if (IsIconic(h) || IsZoomed(h))
        {
            MakeNormal(h, new RECT { Left = (int)goal.X, Top = (int)goal.Y, Right = (int)goal.Right, Bottom = (int)goal.Bottom });
            if (!await UntilAsync(() => !IsIconic(h) && !IsZoomed(h), 350, ct)) { ShowWindowAsync(h, SW_RESTORE); await UntilAsync(() => !IsIconic(h), 500, ct); }
        }
        await RaiseAsync(h, ct);
        var got = await FitAsync(h, goal, area, ct);
        if (got is not { } frame) return Blocked(h) ? Admin(w, "move") : StepResult.Miss($"{Name(w)} did not let itself be moved");
        var small = frame.W > goal.W + 4 || frame.H > goal.H + 4;
        return StepResult.Did($"moved {Name(w)} to {Where(slot)}" + (small ? ", though it does not get that small" : ""));
    }

    private static string Where(Slot slot) => slot switch
    {
        Slot.Full => "the whole screen", Slot.Left => "the left half", Slot.Right => "the right half", Slot.Top => "the top half", Slot.Bottom => "the bottom half",
        Slot.TopLeft => "the top left", Slot.TopRight => "the top right", Slot.BottomLeft => "the bottom left", Slot.BottomRight => "the bottom right",
        Slot.LeftThird => "the left third", Slot.MiddleThird => "the middle third", Slot.RightThird => "the right third", Slot.LeftWide => "the left two thirds", Slot.RightWide => "the right two thirds",
        _ => "the center",
    };

    /// <summary>
    /// Puts the visible frame of a window on 'goal' and measures the outcome. The invisible border differs per window and per
    /// monitor scaling, so this sets, looks and corrects, instead of trusting one calculation. Null when the window did not move.
    /// </summary>
    internal static async Task<Box?> FitAsync(nint h, Box goal, RECT area, CancellationToken ct)
    {
        var fixedSize = (Style(h) & WS_THICKFRAME) == 0;
        // Asynchronous, so a window that stops answering in the middle cannot hold this thread.
        const uint flags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS;
        Box? before = null;
        for (int i = 0; i < 4; i++)
        {
            // Some apps maximize themselves again when they come back.
            if (IsZoomed(h)) { ShowWindowAsync(h, SW_RESTORE); await UntilAsync(() => !IsZoomed(h), 500, ct); }
            if (Look() is not { } at) return null;
            // A window without a resize border keeps its size and sits in the middle of the slot.
            var want = fixedSize ? new Box(Math.Round(goal.MidX - at.Frame.W / 2), Math.Round(goal.MidY - at.Frame.H / 2), at.Frame.W, at.Frame.H) : goal;
            if (Near(at.Frame, want)) return at.Frame;
            // Asked twice with the same outcome: this is as close as the app goes.
            if (i > 1 && at.Frame == before) break;
            before = at.Frame;
            int l = Border(at.Frame.X - at.Outer.X), t = Border(at.Frame.Y - at.Outer.Y), r = Border(at.Outer.Right - at.Frame.Right), b = Border(at.Outer.Bottom - at.Frame.Bottom);
            if (!SetWindowPos(h, 0, (int)want.X - l, (int)want.Y - t, (int)want.W + l + r, (int)want.H + t + b, flags | (fixedSize ? SWP_NOSIZE : 0))) return null;
            if (await UntilAsync(() => Look() is { } now && Near(now.Frame, want), 150, ct)) return Look()?.Frame;
        }
        // It has a smallest size over the slot's. Keep all of it on the screen, against the slot's side. Some windows take
        // their size a moment later than their place, so this looks again too.
        for (int i = 0; i < 4; i++)
        {
            if (Look() is not { } at) return null;
            var x = goal.Right >= area.Right - 1 && goal.X > area.Left + 1 ? area.Right - at.Frame.W : Math.Min(goal.X, area.Right - at.Frame.W);
            var y = goal.Bottom >= area.Bottom - 1 && goal.Y > area.Top + 1 ? area.Bottom - at.Frame.H : Math.Min(goal.Y, area.Bottom - at.Frame.H);
            x = Math.Max(x, area.Left); y = Math.Max(y, area.Top);
            if (i > 0 && Math.Abs(at.Frame.X - x) <= 2 && Math.Abs(at.Frame.Y - y) <= 2) return at.Frame;
            SetWindowPos(h, 0, (int)x - Border(at.Frame.X - at.Outer.X), (int)y - Border(at.Frame.Y - at.Outer.Y), 0, 0, flags | SWP_NOSIZE);
            await Task.Delay(60, ct);
        }
        return Look()?.Frame;

        (Box Frame, Box Outer)? Look()
        {
            if (!GetWindowRect(h, out var o)) return null;
            var f = Frame(h) ?? o;
            return (new(f.Left, f.Top, f.Width, f.Height), new(o.Left, o.Top, o.Width, o.Height));
        }
        // While a window is still changing, the two rectangles can disagree by a lot; no real border is that wide.
        static int Border(double px) => px is >= 0 and <= 40 ? (int)px : 0;
        static bool Near(Box a, Box b) => Math.Abs(a.X - b.X) <= 2 && Math.Abs(a.Y - b.Y) <= 2 && Math.Abs(a.Right - b.Right) <= 2 && Math.Abs(a.Bottom - b.Bottom) <= 2;
    }

    // ---- all of them ----

    /// <summary>Minimizes everything, or shows the desktop as Win+D does.</summary>
    public static async Task<StepResult> ClearAsync(bool showDesktop, CancellationToken ct)
    {
        // Showing the desktop twice would bring everything back. A dialog that cannot be minimized does not count.
        var all = All();
        if (all.All(w => IsIconic(w) || (Style(w) & WS_MINIMIZEBOX) == 0)) return StepResult.Did(showDesktop ? "the desktop was already showing" : all.Count == 0 ? "no window was open" : "all windows were minimized already");
        var ok = false;
        try
        {
            ok = await Sta.Run("show desktop", () =>
            {
                var shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
                try { shell.GetType().InvokeMember(showDesktop ? "ToggleDesktop" : "MinimizeAll", System.Reflection.BindingFlags.InvokeMethod, null, shell, null); return true; }
                finally { Marshal.FinalReleaseComObject(shell); }
            }).WaitAsync(TimeSpan.FromSeconds(1.5), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("desk.clear", e); }
        // Explorer hangs or is not there: do it window by window.
        if (!ok) foreach (var w in All()) ShowWindowAsync(w, SW_MINIMIZE);
        return StepResult.Did(showDesktop ? "showed the desktop" : "minimized all windows");
    }
}
