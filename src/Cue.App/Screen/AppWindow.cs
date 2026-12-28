// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using Cue.Core;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// A top-level window and the program it belongs to. Store apps run inside ApplicationFrameHost.exe, so AppPid and Exe
/// name the real app inside. Only Win32 calls that a hung app cannot block.
/// </summary>
internal sealed record AppWindow(nint Hwnd, int Pid, int AppPid, string Exe, string App, string Title, bool IsDesktop)
{
    private const string FrameHost = "applicationframehost.exe";
    public bool Framed { get; private init; }

    /// <summary>Stands for whatever Windows shows on a desktop of its own, see <see cref="Away"/>.</summary>
    public static readonly AppWindow Shield = new(0, 0, 0, "consent.exe", "The Windows permission question", "", false);

    // ---- what counts as a real window ------------------------------------------------------------------------------

    /// <summary>The taskbar, the tray and task view. They get the front for a moment on the way to something else.</summary>
    private static readonly HashSet<string> Passing = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "TaskListThumbnailWnd", "TaskListOverlayWnd",
        "MSTaskSwWClass", "Windows.UI.Input.InputSite.WindowClass", "TaskSwitcherWnd",
    };

    private static bool Desktop(string cls) => cls is "Progman" or "WorkerW";

    public static bool Own(nint hwnd) => ScreenNative.Pid(hwnd) == Environment.ProcessId;

    /// <summary>Something the owner works in: an app window, an open Start menu or search box, or the desktop itself.</summary>
    public static bool Real(nint hwnd)
    {
        if (hwnd == 0 || !IsWindow(hwnd) || Own(hwnd) || Passing.Contains(ClassName(hwnd))) return false;
        return IsWindowVisible(hwnd) && !Cloaked(hwnd);
    }

    /// <summary>
    /// The window the owner is working in. Cue's own windows and the taskbar never count: then it is the last real one
    /// (<paramref name="last"/>), else the topmost app window, else the desktop.
    /// </summary>
    public static AppWindow? Front(nint last)
    {
        var now = GetForegroundWindow();
        // Between two windows Windows reports none for a few milliseconds.
        for (int n = 0; now == 0 && n < 4; n++) { Thread.Sleep(10); now = GetForegroundWindow(); }
        // The window under the pale copy may count as hidden, and is still what the owner looks at.
        if (Behind(now) is var hung && hung != now && Of(hung) is { } stuck) return stuck;
        // After "minimize all" the keyboard can stay with a window that nobody sees.
        if (Real(now) && !IsIconic(now)) return Of(Home(now));
        if (Real(last) && !IsIconic(last)) return Of(last);
        nint top = 0, desk = 0;
        EnumWindows((h, _) =>
        {
            if (Listed(h) && !IsIconic(h)) { top = h; return false; }
            if (desk == 0 && ClassName(h) == "Progman") desk = h;
            return true;
        }, 0);
        return top != 0 ? Of(top) : desk != 0 ? Of(desk) : null;
    }

    /// <summary>A menu or drop-down that took the keyboard belongs to the window that opened it. A dialog has a title bar and stands for itself.</summary>
    internal static nint Home(nint hwnd)
    {
        for (int n = 0; n < 6; n++)
        {
            var owner = GetWindow(hwnd, GW_OWNER);
            if (owner == 0 || !IsWindowVisible(owner) || Own(owner)) return hwnd;
            var style = Style(hwnd);
            if (!MenuClasses.Contains(ClassName(hwnd)) && ((style & WS_CAPTION) == WS_CAPTION || (style & WS_POPUP) == 0 || ScreenNative.Title(hwnd).Length > 0)) return hwnd;
            hwnd = owner;
        }
        return hwnd;
    }

    public static AppWindow? Of(nint hwnd, bool wait = true)
    {
        if (hwnd == 0) return null;
        var pid = ScreenNative.Pid(hwnd);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        var path = ExePath(pid);
        var app = pid;
        var framed = string.Equals(Path.GetFileName(path ?? ""), FrameHost, StringComparison.OrdinalIgnoreCase);
        var title = ScreenNative.Title(hwnd);
        if (framed)
        {
            // The real Store app is a child window of another process. A minimized one has none; its title is its name.
            var inner = 0;
            EnumChildWindows(hwnd, (child, _) => { var p = ScreenNative.Pid(child); if (p == pid || p == 0) return true; inner = p; return false; }, 0);
            if (inner != 0) { app = inner; path = ExePath(inner) ?? path; }
        }
        var exe = Path.GetFileName(path ?? "").ToLowerInvariant();
        var desktop = Desktop(ClassName(hwnd));
        var name = desktop ? "Desktop" : framed && !AppNames.IsKnown(exe) && title.Length is > 0 and <= 40 ? title : AppNames.Of(path, wait);
        return new AppWindow(hwnd, pid, app, exe, name, desktop ? "" : title, desktop) { Framed = framed };
    }

    // ---- the list of open windows ----------------------------------------------------------------------------------

    /// <summary>What Alt+Tab would show.</summary>
    internal static bool Listed(nint h)
    {
        if (!IsWindowVisible(h) || Own(h)) return false;
        var ex = ExStyle(h);
        var asked = (ex & WS_EX_APPWINDOW) != 0;
        if (!asked && ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 || GetWindow(h, GW_OWNER) != 0)) return false;
        if (Cloaked(h)) return false;
        var cls = ClassName(h);
        if (Passing.Contains(cls) || Desktop(cls) || cls == "Windows.UI.Core.CoreWindow") return false;
        return ScreenNative.Title(h).Length > 0;
    }

    /// <summary>A site installed as an app has a window of the browser's program, and is not the browser.</summary>
    private static bool IsWebApp(nint h)
    {
        try { return Pc.Desk.AppIdOf(h).Contains("_crx_", StringComparison.Ordinal); }
        // The list of windows matters more than this.
        catch (Exception e) { Log.Error("webapp", e); return false; }
    }

    public static IReadOnlyList<OpenWindow> List(AppWindow? front, int most = 24)
    {
        var handles = new List<nint>();
        if (front is { IsDesktop: false }) handles.Add(front.Hwnd);
        EnumWindows((h, _) => { if (Listed(h) && Behind(h) is var real && !handles.Contains(real)) handles.Add(real); return handles.Count < most; }, 0);
        var list = new List<OpenWindow>();
        foreach (var h in handles)
        {
            var w = front is not null && h == front.Hwnd ? front : Of(h, wait: false);
            if (w is null) continue;
            var small = IsIconic(h);
            var box = Bounds(h);
            if (small)
            {
                // A minimized window sits far off screen; the place it returns to says more.
                var p = new WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
                if (GetWindowPlacement(h, ref p)) box = ToBox(p.rcNormalPosition);
            }
            list.Add(new OpenWindow(list.Count + 1, h, w.App, Choose.Clean(w.Title, 100), box, small, front is not null && h == front.Hwnd, w.Exe, AppNames.IsBrowser(w.Exe) && IsWebApp(h)));
        }
        return list;
    }

    // ---- menus and drop-downs --------------------------------------------------------------------------------------

    private static readonly HashSet<string> NeverPopup = new(StringComparer.Ordinal) { "SysShadow", "IME", "MSCTFIME UI", "Default IME", "GDI+ Window" };
    private static readonly HashSet<string> MenuClasses = new(StringComparer.Ordinal)
    {
        "#32768", "ComboLBox", "Xaml_WindowedPopupClass", "Microsoft.UI.Content.PopupWindowSiteBridge", "Net UI Tool Window", "MsoCommandBarPopup",
    };

    /// <summary>
    /// Open menus, drop-downs and pop-ups of this app that lie above its window: a known menu class, or a pop-up window
    /// that the front window (or its process) owns. Tooltips never count.
    /// </summary>
    public List<nint> Popups(int most = 5)
    {
        var found = new List<nint>();
        var bounds = Bounds(Hwnd);
        EnumWindows((h, _) =>
        {
            // From the top of the pile down: everything before this window is above it.
            if (h == Hwnd) return false;
            if (!IsWindowVisible(h) || Own(h)) return true;
            var pid = ScreenNative.Pid(h);
            if (pid != Pid && pid != AppPid) return true;
            var cls = ClassName(h);
            if (Passing.Contains(cls) || Desktop(cls) || NeverPopup.Contains(cls) || cls.StartsWith("tooltips_class", StringComparison.Ordinal)) return true;
            var box = Bounds(h);
            if (box.W < 20 || box.H < 14 || Cloaked(h)) return true;
            var popup = (Style(h) & WS_POPUP) != 0;
            var menu = MenuClasses.Contains(cls);
            // Every window lies above the desktop, and folder windows belong to the same program. Only a menu can be its own.
            if (IsDesktop && !menu) return true;
            // A second normal window of the same app is not a popup, even when it lies on top.
            if (menu ? !Framed || OwnedBy(h) : popup && (OwnedBy(h) || !Framed && ScreenNative.Title(h).Length == 0 && box.Hits(bounds))) found.Add(h);
            return found.Count < most;
        }, 0);
        return found;
    }

    /// <summary>An open menu or drop-down.</summary>
    public static bool IsMenu(nint h) => MenuClasses.Contains(ClassName(h));

    private bool OwnedBy(nint h)
    {
        var owner = GetWindow(h, GW_OWNER);
        for (int n = 0; n < 8 && owner != 0; n++)
        {
            if (owner == Hwnd) return true;
            owner = GetWindow(owner, GW_OWNER);
        }
        return false;
    }

    // ---- what lies on top ------------------------------------------------------------------------------------------

    /// <summary>
    /// Another window lies over a part of this one, so a copy of the screen would show that one too, also when it is a second window of the same
    /// program. Its own menus and dialogs do not count, nor do Cue's windows, which are left out of copies, nor those that let clicks through and lie
    /// over everything, such as the overlay of a graphics card.
    /// </summary>
    public static bool Overlaid(nint hwnd, Box part) => Over(hwnd, part, 1).Count > 0;

    /// <summary>The parts that such windows cover.</summary>
    public static List<Box> Over(nint hwnd, Box part, int most = 12)
    {
        var pid = ScreenNative.Pid(hwnd);
        var over = new List<Box>();
        EnumWindows((h, _) =>
        {
            // From the top of the pile down: everything before this window is above it.
            if (h == hwnd) return false;
            if (!IsWindowVisible(h) || IsIconic(h) || Own(h) || ScreenNative.Pid(h) == pid && !Listed(h) || (ExStyle(h) & WS_EX_TRANSPARENT) != 0 || Cloaked(h)) return true;
            if (Choose.Meet(Bounds(h), part) is { W: > 1, H: > 1 } covered) over.Add(covered);
            return over.Count < most;
        }, 0);
        return over;
    }

    /// <summary>In this part of the screen the window can be seen: Windows finds it at one of 25 places. It looks through see-through windows there, as it does for a click.</summary>
    public static bool Shows(nint hwnd, Box part)
    {
        for (int i = 0; i < 25; i++)
        {
            var p = new POINT { X = (int)(part.X + part.W * (i % 5 + 0.5) / 5), Y = (int)(part.Y + part.H * (i / 5 + 0.5) / 5) };
            if (GetAncestor(WindowFromPoint(p), GA_ROOT) == hwnd) return true;
        }
        return false;
    }

    /// <summary>Cue's own visible windows, such as the overlay.</summary>
    public static List<(nint Hwnd, Box Box)> Ours()
    {
        var found = new List<(nint, Box)>();
        EnumWindows((h, _) =>
        {
            if (Own(h) && IsWindowVisible(h) && !Cloaked(h) && Bounds(h) is { Empty: false } box) found.Add((h, box));
            return found.Count < 20;
        }, 0);
        return found;
    }

    /// <summary>Windows that show web content: Chrome, Edge and every app built on them.</summary>
    public List<nint> WebViews()
    {
        var found = new List<nint>();
        EnumChildWindows(Hwnd, (h, _) => { if (IsWindowVisible(h) && ClassName(h) == "Chrome_RenderWidgetHostHWND") found.Add(h); return found.Count < 6; }, 0);
        return found;
    }
}
