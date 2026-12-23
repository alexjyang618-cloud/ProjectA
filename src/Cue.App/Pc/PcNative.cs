// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Runtime.InteropServices;
using System.Text;

namespace Cue.App.Pc;

/// <summary>The Win32 calls this folder needs. Coordinates are physical pixels, because the app is PerMonitorV2.</summary>
internal static class PcNative
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    // ---- windows ----

    public delegate bool EnumProc(nint hwnd, nint lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, nint lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(nint parent, EnumProc proc, nint lParam);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")] public static extern void SwitchToThisWindow(nint hwnd, bool altTab);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(nint hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(nint hwnd, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern nint GetLastActivePopup(nint hwnd);
    [DllImport("user32.dll")] public static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32.dll")] public static extern nint GetShellWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public POINT pt; }
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG msg, nint hwnd, uint first, uint last, uint remove);
    /// <summary>A thread without a message queue cannot join another one's input. Asking for a message makes one.</summary>
    public static void MakeQueue() => PeekMessageW(out _, 0, 0, 0, 0);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, string? lParam, uint flags, uint ms, out nint result);
    [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT { public uint length, flags, showCmd; public POINT min, max; public RECT normal; }
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] public static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);

    public const uint GA_ROOTOWNER = 3, GW_OWNER = 4, ASFW_ANY = 0xFFFFFFFF;
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const long WS_THICKFRAME = 0x40000, WS_MAXIMIZEBOX = 0x10000, WS_MINIMIZEBOX = 0x20000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;
    public const int SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_RESTORE = 9;
    public const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200, SWP_ASYNCWINDOWPOS = 0x4000;
    public const uint WM_CLOSE = 0x10, WM_SYSCOMMAND = 0x112, WM_SETTINGCHANGE = 0x1A, SMTO_ABORTIFHUNG = 0x2;
    public const nint SC_MONITORPOWER = 0xF170, HWND_BROADCAST = 0xFFFF;
    public const int ERROR_ACCESS_DENIED = 5, ERROR_CANCELLED = 1223, ERROR_NO_ASSOCIATION = 1155;

    public static string Title(nint hwnd) { var sb = new StringBuilder(512); _ = GetWindowTextW(hwnd, sb, sb.Capacity); return sb.ToString(); }
    public static string ClassName(nint hwnd) { var sb = new StringBuilder(256); _ = GetClassNameW(hwnd, sb, sb.Capacity); return sb.ToString(); }
    public static int Pid(nint hwnd) { _ = GetWindowThreadProcessId(hwnd, out var pid); return pid; }
    public static long Style(nint hwnd) => GetWindowLongPtr(hwnd, GWL_STYLE);
    public static long ExStyle(nint hwnd) => GetWindowLongPtr(hwnd, GWL_EXSTYLE);

    /// <summary>True when DWM hides the window: a suspended Store app, or a window on another virtual desktop.</summary>
    public static bool Cloaked(nint hwnd) => DwmGetWindowAttribute(hwnd, 14, out int c, sizeof(int)) == 0 && c != 0;

    /// <summary>The window as people see it, without the invisible resize border and shadow. Null when DWM will not say.</summary>
    public static RECT? Frame(nint hwnd) => DwmGetWindowAttribute(hwnd, 9, out RECT r, Marshal.SizeOf<RECT>()) == 0 && r.Width > 0 && r.Height > 0 ? r : null;

    /// <summary>
    /// Turns a minimized or maximized window into a normal one at this place, in one go: without the stop at its old place, and also
    /// when it was maximized before it was minimized. Does not wait for the app.
    /// </summary>
    public static void MakeNormal(nint hwnd, RECT place)
    {
        var p = new WINDOWPLACEMENT { length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>(), flags = 4, showCmd = 1, min = new() { X = -1, Y = -1 }, max = new() { X = -1, Y = -1 }, normal = place };
        SetWindowPlacement(hwnd, ref p);
    }

    /// <summary>The screen without the taskbar, of the monitor this window is on (or was on, when it is minimized).</summary>
    public static RECT WorkArea(nint hwnd)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(MonitorFromWindow(hwnd, 2), ref info) ? info.rcWork : new RECT { Right = GetSystemMetrics(0), Bottom = GetSystemMetrics(1) };
    }

    // ---- input ----

    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public int type; public INPUTUNION u; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    /// <summary>A mouse event that moves nothing. It makes this the app with the last input, which may then choose the front window.</summary>
    public static void Nudge() => _ = SendInput(1, [new INPUT { type = 0, u = new() { mi = new() { dwExtraInfo = Own } } }], Marshal.SizeOf<INPUT>());

    /// <summary>On every event Cue sends. Without it the keyboard hook takes the key for the owner's, who stops Cue by typing.</summary>
    private const nint Own = Input.Hands.Tag;

    /// <summary>Presses and lets go of keys, in order down and in reverse order up.</summary>
    public static void Tap(params ushort[] keys)
    {
        INPUT Key(ushort vk, uint flags) => new() { type = 1, u = new() { ki = new() { wVk = vk, dwFlags = flags | (vk is >= 0xA6 and <= 0xB7 ? 1u : 0u), dwExtraInfo = Own } } };
        var all = keys.Select(k => Key(k, 0)).Concat(keys.Reverse().Select(k => Key(k, 2))).ToArray();
        _ = SendInput((uint)all.Length, all, Marshal.SizeOf<INPUT>());
    }

    // ---- processes ----

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageNameW(nint process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(nint process, ref int length, StringBuilder? id);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int kind, out int info, int length, out int returned);
    private const uint QueryLimited = 0x1000;

    /// <summary>The program's full path, or "" when Windows will not say.</summary>
    public static string ExePath(int pid)
    {
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == 0) return "";
        try { var sb = new StringBuilder(1024); var size = sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : ""; }
        finally { CloseHandle(h); }
    }

    /// <summary>The app id of a packaged app's process, or "".</summary>
    public static string PackageId(int pid)
    {
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == 0) return "";
        try { var sb = new StringBuilder(256); var size = sb.Capacity; return GetApplicationUserModelId(h, ref size, sb) == 0 ? sb.ToString() : ""; }
        catch (EntryPointNotFoundException) { return ""; }
        finally { CloseHandle(h); }
    }

    private static bool? Elevated(int pid)
    {
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == 0) return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? true : null;
        try
        {
            if (!OpenProcessToken(h, 0x8, out var token)) return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? true : null;
            try { return GetTokenInformation(token, 20, out var e, sizeof(int), out _) ? e != 0 : null; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(h); }
    }

    private static readonly Lazy<bool> Self = new(() => Elevated(Environment.ProcessId) == true);
    public static bool SelfElevated => Self.Value;

    /// <summary>Windows ignores what a normal app sends to one that runs as administrator, and says nothing. So Cue looks first.</summary>
    public static bool Blocked(nint hwnd) => !SelfElevated && Pid(hwnd) is var pid && pid != 0 && pid != Environment.ProcessId && Elevated(pid) == true;

    // ---- the id a window carries for the taskbar ----

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] private struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public nint p; public nint p2; }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);

    /// <summary>The AUMID a window sets for itself ("Chrome", "Chrome._crx_abc" for an installed web app), or "".</summary>
    public static string WindowAppId(nint hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store is null) return "";
        try
        {
            var key = new PROPERTYKEY { fmtid = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
            if (store.GetValue(ref key, out var v) != 0) return "";
            try { return v.vt == 31 && v.p != 0 ? Marshal.PtrToStringUni(v.p) ?? "" : ""; }
            finally { _ = PropVariantClear(ref v); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    // ---- shell ----

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int AssocQueryStringW(uint flags, uint what, string assoc, string? extra, StringBuilder? output, ref uint size);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)] private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, nint token, out nint path);

    /// <summary>The program that opens addresses of this scheme, such as "msedge.exe" for https, or "".</summary>
    public static string HandlerOf(string scheme) => System.IO.Path.GetFileName(HandlerPath(scheme)).ToLowerInvariant();

    /// <summary>The same program with its whole path.</summary>
    public static string HandlerPath(string scheme)
    {
        uint size = 1024;
        var sb = new StringBuilder((int)size);
        var program = AssocQueryStringW(0x1000, 2, scheme, null, sb, ref size) == 0 ? sb.ToString() : "";
        return PackagedAlias.HandlerOf(scheme, program) ?? program;
    }

    public static string? KnownFolder(string id)
    {
        var guid = new Guid(id);
        if (SHGetKnownFolderPath(ref guid, 0, 0, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }
}
