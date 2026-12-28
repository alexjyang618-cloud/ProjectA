// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Runtime.InteropServices;
using System.Text;
using Cue.Core;

namespace Cue.App.Screen;

/// <summary>The Win32 calls that reading the screen needs. Coordinates are physical pixels.</summary>
internal static class ScreenNative
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    // ---- windows ---------------------------------------------------------------------------------------------------

    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out RECT rect);
    /// <summary>For another app's window Windows answers from its own copy of the title, so a hung app cannot block this.</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern nint WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern nint GetAncestor(nint hwnd, uint flags);
    /// <summary>With flags 0: null for a place that is on no monitor.</summary>
    [DllImport("user32.dll")] public static extern nint MonitorFromPoint(POINT p, uint flags);
    public const uint GA_ROOT = 2;
    [DllImport("user32.dll")] public static extern nint GetWindow(nint hwnd, uint cmd);
    public const uint GW_OWNER = 4;
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")] public static extern nint GetLastActivePopup(nint hwnd);
    [DllImport("user32.dll")] public static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(nint hwnd, int cmd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    private const int GWL_EXSTYLE = -20, GWL_STYLE = -16;
    public const long WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000;
    public const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;

    public delegate bool EnumProc(nint hwnd, nint lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, nint lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(nint parent, EnumProc proc, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMinPosition, ptMaxPosition; public RECT rcNormalPosition; }
    [DllImport("user32.dll")] public static extern bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeoutMs, out nint result);
    public const uint WM_NULL = 0, WM_GETOBJECT = 0x3D, SMTO_ABORTIFHUNG = 0x2;

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();

    // ---- things Windows puts in the way ----------------------------------------------------------------------------

    [DllImport("user32.dll", SetLastError = true)] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);

    /// <summary>
    /// The lock screen or the question whether a program may change this device is up. Both have a desktop of their own that no
    /// program can read or click, while the windows of the normal one look as if nothing had happened.
    /// </summary>
    public static bool Away()
    {
        const uint read = 0x1;
        var desktop = OpenInputDesktop(0, false, read);
        if (desktop == 0) return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED;
        CloseDesktop(desktop);
        return false;
    }

    [DllImport("user32.dll", EntryPoint = "HungWindowFromGhostWindow")] private static extern nint HungWindowFromGhostWindow(nint ghost);

    /// <summary>Over a window that stopped answering Windows lays a pale copy ("Not Responding") that belongs to no app. This gives the window under it.</summary>
    public static nint Behind(nint hwnd)
    {
        if (ClassName(hwnd) != "Ghost") return hwnd;
        try { return HungWindowFromGhostWindow(hwnd) is not 0 and var real ? real : hwnd; }
        catch (EntryPointNotFoundException) { return hwnd; }
    }

    // ---- monitors --------------------------------------------------------------------------------------------------

    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern nint MonitorFromWindow(nint hwnd, uint flags);
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] public static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);

    /// <summary>
    /// Every number here is a physical pixel only while the calling thread is per-monitor aware. Cue's manifest says so
    /// for the whole process; the check runner has no manifest, so each worker thread says it for itself.
    /// </summary>
    public static void UsePhysicalPixels() { try { SetThreadDpiAwarenessContext(-4); } catch (EntryPointNotFoundException) { } }

    // ---- the foreground event --------------------------------------------------------------------------------------

    public delegate void WinEventProc(nint hook, uint ev, nint hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] public static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(nint hook);
    public const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public POINT pt; }
    [DllImport("user32.dll")] public static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] public static extern bool PostThreadMessageW(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    public const uint WM_QUIT = 0x12;

    // ---- processes -------------------------------------------------------------------------------------------------

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_QUERY = 0x8;
    private const int TokenIntegrityLevel = 25, ERROR_ACCESS_DENIED = 5;
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageNameW(nint process, int flags, StringBuilder path, ref int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int cls, nint info, int length, out int returned);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthority(nint sid, uint index);

    // ---- the picture -----------------------------------------------------------------------------------------------

    [DllImport("user32.dll")] public static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] public static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", SetLastError = true)] public static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint rop);
    [DllImport("gdi32.dll")] public static extern bool StretchBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, int fw, int fh, uint rop);
    [DllImport("gdi32.dll")] public static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] public static extern bool SetBrushOrgEx(nint dc, int x, int y, nint old);
    [DllImport("gdi32.dll")] public static extern bool GdiFlush();
    public const uint SRCCOPY = 0x00CC0020;
    public const int HALFTONE = 4;
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }
    [DllImport("gdi32.dll", SetLastError = true)] public static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("user32.dll")] public static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    public const uint PW_RENDERFULLCONTENT = 2;
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    /// <summary>Windows 10 2004 and later: the window is left out of pictures of the screen.</summary>
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    // ---- the screen reader flag ------------------------------------------------------------------------------------

    public const uint SPI_GETSCREENREADER = 0x46, SPI_SETSCREENREADER = 0x47, SPIF_SENDCHANGE = 2;
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] public static extern bool SystemParametersInfoGet(uint action, uint param, out int value, uint winIni);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] public static extern bool SystemParametersInfoSet(uint action, uint param, nint value, uint winIni);

    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(nint hwnd, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? found);
    public const uint OBJID_CLIENT = 0xFFFFFFFC;

    // ---- helpers ---------------------------------------------------------------------------------------------------

    public static int Pid(nint hwnd) { GetWindowThreadProcessId(hwnd, out var pid); return pid; }

    public static string Title(nint hwnd)
    {
        var sb = new StringBuilder(512);
        _ = GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string ClassName(nint hwnd)
    {
        var sb = new StringBuilder(256);
        _ = GetClassNameW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static long Style(nint hwnd) => GetWindowLongPtr(hwnd, GWL_STYLE) & 0xFFFFFFFF;
    public static long ExStyle(nint hwnd) => GetWindowLongPtr(hwnd, GWL_EXSTYLE) & 0xFFFFFFFF;

    /// <summary>True when Windows hides the window: a suspended Store app, or a window on another virtual desktop.</summary>
    public static bool Cloaked(nint hwnd) => DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0;

    public static Box ToBox(RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    /// <summary>What the owner sees of the window. GetWindowRect would add the invisible resize border of 7 to 11 pixels.</summary>
    public static Box Bounds(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT seen, Marshal.SizeOf<RECT>()) == 0 && seen.Right > seen.Left) return ToBox(seen);
        return GetWindowRect(hwnd, out var r) ? ToBox(r) : default;
    }

    public static Box VirtualDesktop => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));

    private delegate bool MonitorProc(nint monitor, nint dc, ref RECT place, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint lParam);

    /// <summary>The places of all monitors. Between them there may be places that none shows.</summary>
    public static List<Box> Monitors()
    {
        var all = new List<Box>();
        EnumDisplayMonitors(0, 0, (nint _, nint _, ref RECT r, nint _) => { all.Add(ToBox(r)); return true; }, 0);
        return all;
    }

    public static Box MonitorOf(nint hwnd)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info) ? ToBox(info.rcMonitor) : new Box(0, 0, GetSystemMetrics(0), GetSystemMetrics(1));
    }

    /// <summary>1 at 100 percent, 1.5 at 150 percent.</summary>
    public static double ScaleOf(nint hwnd)
    {
        try { return GetDpiForMonitor(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), 0, out var x, out _) == 0 && x > 0 ? x / 96.0 : 1; }
        catch (DllNotFoundException) { return 1; }
    }

    /// <summary>The app answers messages now. A window that does not is busy or hung, and UI Automation would only wait for it.</summary>
    public static bool Answers(nint hwnd, uint ms) =>
        !IsHungAppWindow(hwnd) && SendMessageTimeoutW(hwnd, WM_NULL, 0, 0, SMTO_ABORTIFHUNG, ms, out _) != 0;

    /// <summary>The full path of a process's program, or null when Windows will not say.</summary>
    public static string? ExePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    private static readonly Lazy<int> SelfLevel = new(() => Level(Environment.ProcessId) ?? 0x2000);

    /// <summary>The integrity level: 0x2000 for a normal app, 0x3000 for one that runs as administrator. Null when Windows will not tell.</summary>
    private static int? Level(int pid)
    {
        const int refused = 0x3000;
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? refused : null;
        var buffer = Marshal.AllocHGlobal(256);
        try
        {
            if (!OpenProcessToken(h, TOKEN_QUERY, out var token)) return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? refused : null;
            try
            {
                if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, 256, out _)) return null;
                var sid = Marshal.ReadIntPtr(buffer);
                var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                return count == 0 ? null : Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)count - 1));
            }
            finally { CloseHandle(token); }
        }
        finally { Marshal.FreeHGlobal(buffer); CloseHandle(h); }
    }

    /// <summary>
    /// Windows drops input from a normal app to one that runs as administrator, and says nothing. So Cue asks first. A
    /// process that refuses even to be asked counts as blocked.
    /// </summary>
    public static bool Blocked(int pid) => pid != 0 && pid != Environment.ProcessId && Level(pid) is { } level && level > Math.Max(SelfLevel.Value, 0x2FFF);
}
