using System.IO;
using System.Runtime.InteropServices;
using Cue.Core;
using static Cue.App.Staging.StagingNative;

namespace Cue.App.Staging;

/// <summary>A real app window. Exe is the lower-case file name of its program.</summary>
internal sealed record Win(nint Handle, int Pid, string Exe, string Path, string Class, string Title, bool Minimized, bool Maximized)
{
    /// <summary>Store apps draw into a window that belongs to Windows itself.</summary>
    public bool Framed => Class == "ApplicationFrameWindow";
}

/// <summary>What is on the desktop: windows in front-to-back order and monitors. Every call here is quick and none waits for an app.</summary>
internal static class Desk
{
    private static readonly HashSet<string> Shell = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow", "ForegroundStaging", "MultitaskingViewFrame", "TaskListThumbnailWnd", "Windows.Internal.Shell.TabProxyWindow", "EdgeUiInputTopWndClass",
        "DummyDWMListenerWindow", "Shell_Flyout", "Shell_InputSwitchTopLevelWindow", "SysShadow", "tooltips_class32", "#32768", "#32771",
    };

    /// <param name="untitled">Also windows without a title yet, while waiting for one to open.</param>
    public static List<Win> Windows(bool untitled = false)
    {
        var found = new List<Win>();
        EnumWindows((h, _) =>
        {
            try { if (Read(h, untitled) is { } w) found.Add(w); }
            catch (Exception e) { Log.Error("scenes window", e); }
            return found.Count < 200;
        }, 0);
        return found;
    }

    private static Win? Read(nint h, bool untitled)
    {
        if (!IsWindowVisible(h) || Cloaked(h)) return null;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE);
        var app = (ex & WS_EX_APPWINDOW) != 0;
        if (!app && ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 || GetWindow(h, GW_OWNER) != 0)) return null;
        // Always on top is an overlay, a picture-in-picture video or something the owner pinned there on purpose.
        if ((ex & WS_EX_TOPMOST) != 0) return null;
        var cls = ClassName(h);
        if (Shell.Contains(cls)) return null;
        var title = Title(h);
        if (title.Length == 0 && !untitled) return null;
        var iconic = IsIconic(h);
        if (!iconic && (!GetWindowRect(h, out var r) || r.Width < 80 || r.Height < 60)) return null;
        var path = ExePath(pid) ?? "";
        return new Win(h, pid, System.IO.Path.GetFileName(path).ToLowerInvariant(), path, cls, title, iconic, IsZoomed(h));
    }

    public static bool Alive(nint hwnd, int pid) { if (!IsWindow(hwnd)) return false; GetWindowThreadProcessId(hwnd, out var now); return now == pid; }

    public static Box ToBox(RECT r) => new(r.Left, r.Top, r.Width, r.Height);

    /// <summary>A monitor: its handle, the whole of it, and the part without the taskbar.</summary>
    public sealed record Screen(nint Handle, Box Bounds, Box Work);

    /// <summary>The main monitor first, then the others from left to right, so a number in a scene keeps its meaning.</summary>
    public static List<Screen> Screens()
    {
        var found = new List<(bool Primary, Screen Screen)>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(m, ref info)) found.Add(((info.dwFlags & 1) != 0, new Screen(m, ToBox(info.rcMonitor), ToBox(info.rcWork))));
            return true;
        }, 0);
        // With the lid closed and no monitor there is none for a moment.
        return found.Count == 0 ? [new Screen(0, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040))]
            : [.. found.OrderByDescending(f => f.Primary).ThenBy(f => f.Screen.Bounds.X).ThenBy(f => f.Screen.Bounds.Y).Select(f => f.Screen)];
    }

    public static int ScreenOf(nint hwnd, IReadOnlyList<Screen> screens)
    {
        var m = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        for (int i = 0; i < screens.Count; i++) if (screens[i].Handle == m) return i;
        return 0;
    }

    /// <summary>The visible frame a window has, or will have again when it is restored; null means it fills the screen.</summary>
    public static Box? FrameOf(Win w, Screen screen)
    {
        if (w.Maximized) return null;
        if (!w.Minimized) return ToBox(Frame(w.Handle));
        var p = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(w.Handle, ref p) || (p.flags & WPF_RESTORETOMAXIMIZED) != 0) return null;
        // These numbers do not count a taskbar at the top or left, and they include the invisible border.
        var n = ToBox(p.rcNormalPosition);
        var b = HiddenBorder(w.Handle);
        return new Box(n.X + screen.Work.X - screen.Bounds.X + b, n.Y + screen.Work.Y - screen.Bounds.Y, n.W - 2 * b, n.H - b);
    }

    private static int HiddenBorder(nint hwnd)
    {
        if ((GetWindowLongPtr(hwnd, GWL_STYLE) & WS_THICKFRAME) == 0) return 0;
        var dpi = GetDpiForWindow(hwnd) is var d and > 0 ? d : 96;
        return Math.Max(0, GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi) - 1);
    }

    /// <summary>
    /// Brings a window to the front to type in. Windows allows that only in some moments, so there are three ways; none
    /// sends a key, because a key could be taken for the owner's. A hung app is left alone.
    /// </summary>
    public static bool Raise(nint hwnd)
    {
        if (GetForegroundWindow() == hwnd) return true;
        if (IsHungAppWindow(hwnd)) return false;
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return true;
        var front = GetForegroundWindow();
        if (front != 0 && !IsHungAppWindow(front))
        {
            MakeQueue();
            var thread = GetWindowThreadProcessId(front, out _);
            var me = GetCurrentThreadId();
            var joined = thread != 0 && thread != me && AttachThreadInput(me, thread, true);
            try { BringWindowToTop(hwnd); SetForegroundWindow(hwnd); }
            finally { if (joined) AttachThreadInput(me, thread, false); }
            if (GetForegroundWindow() == hwnd) return true;
        }
        SwitchToThisWindow(hwnd, true);
        return GetForegroundWindow() == hwnd;
    }
}
