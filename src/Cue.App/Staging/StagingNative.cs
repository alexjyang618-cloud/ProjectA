// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Cue.App.Staging;

/// <summary>The Windows calls that scenes need. All coordinates are physical pixels, because Cue is per-monitor DPI aware.</summary>
internal static class StagingNative
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMinPosition, ptMaxPosition; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] public struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    // ---- windows ---------------------------------------------------------------------------------------------------------

    public delegate bool EnumProc(nint hwnd, nint lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, nint lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(nint parent, EnumProc proc, nint lParam);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(nint hwnd);
    [DllImport("user32.dll")] public static extern void SwitchToThisWindow(nint hwnd, bool altTab);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(uint pid);
    public const uint ASFW_ANY = uint.MaxValue;
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    public const int VK_LBUTTON = 1;
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public POINT pt; }
    /// <summary>A thread can only join another's input once it has a message queue, and asking for a message makes one.</summary>
    public static void MakeQueue() => PeekMessageW(out _, 0, 0, 0, 0);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint attach, uint to, bool on);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint hwnd, uint cmd);
    public const uint GW_OWNER = 4;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint hwnd, int index);
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const long WS_THICKFRAME = 0x40000, WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;

    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);
    public const int WPF_RESTORETOMAXIMIZED = 0x2, WPF_ASYNCWINDOWPLACEMENT = 0x4;
    /// <summary>Asks the window's own thread and returns at once, so a hung app cannot hold Cue up.</summary>
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(nint hwnd, int cmd);
    public const int SW_SHOWMAXIMIZED = 3, SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7, SW_RESTORE = 9;
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    public static readonly nint HWND_TOP = 0, HWND_BOTTOM = 1;
    /// <summary>ASYNC posts the move to the window's thread: a hung or slow app never blocks the others.</summary>
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200, SWP_ASYNC = 0x4000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, string? lParam, uint flags, uint ms, out nint result);
    public const uint WM_CLOSE = 0x10, WM_SETTINGCHANGE = 0x1A, SMTO_ABORTIFHUNG = 0x2;
    public static readonly nint HWND_BROADCAST = 0xFFFF;

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);
    /// <summary>Returns after the next picture went to the display. Fails at once when there is no composition (remote desktop).</summary>
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;

    [DllImport("user32.dll")] public static extern nint MonitorFromWindow(nint hwnd, uint flags);
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public delegate bool MonitorProc(nint monitor, nint hdc, nint rect, nint data);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorProc proc, nint data);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] public static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(nint hwnd);
    public const int SM_CXSIZEFRAME = 32, SM_CXPADDEDBORDER = 92;
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SystemParametersInfoGet(uint action, uint param, out int value, uint winIni);
    public const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    // ---- processes -------------------------------------------------------------------------------------------------------

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_QUERY = 0x8;
    private const int TokenElevation = 20, ERROR_ACCESS_DENIED = 5, ProcessCommandLineInformation = 60;
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageNameW(nint process, int flags, StringBuilder path, ref int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int cls, out int info, int length, out int returned);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int cls, nint info, int length, out int needed);

    // ---- shell and COM ---------------------------------------------------------------------------------------------------

    [DllImport("shell32.dll")] public static extern int SHGetPropertyStoreForWindow(nint hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object store);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int AssocQueryStringW(uint flags, uint str, string assoc, string? extra, StringBuilder? output, ref uint size);
    public const uint ASSOCSTR_EXECUTABLE = 2, ASSOCF_IS_PROTOCOL = 0x1000, ASSOCF_VERIFY = 0x40;
    [DllImport("ole32.dll")] public static extern int GetRunningObjectTable(uint reserved, out IRunningObjectTable table);
    [DllImport("ole32.dll")] public static extern int CreateBindCtx(uint reserved, out IBindCtx context);
    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(nint hwnd, uint objectId, ref Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object found);
    public const uint OBJID_NATIVEOM = 0xFFFFFFF0;
    public static readonly Guid IDispatchId = new("00020400-0000-0000-C000-000000000046");
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);

    [StructLayout(LayoutKind.Sequential)] public struct PROPVARIANT { public ushort vt; private readonly ushort r1, r2, r3; public nint p; private readonly nint p2; }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------------

    /// <summary>For another process's window this reads a copy Windows keeps, so it never waits for the app.</summary>
    public static string Title(nint hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string ClassName(nint hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassNameW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Hidden by Windows although "visible": a suspended Store app, or a window on another virtual desktop.</summary>
    public static bool Cloaked(nint hwnd) => DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0;

    /// <summary>What the eye sees of a window, without the invisible border around it that is only for the mouse.</summary>
    public static RECT Frame(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) == 0 && r.Width > 0 ? r : GetWindowRect(hwnd, out r) ? r : default;

    public static T? WithProcess<T>(int pid, Func<nint, T?> read) where T : class
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return null;
        try { return read(h); }
        finally { CloseHandle(h); }
    }

    public static string? ExePath(int pid) => WithProcess(pid, h =>
    {
        var sb = new StringBuilder(1024);
        var size = sb.Capacity;
        return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
    });

    /// <summary>How the process was started. Works without WMI, which takes half a second.</summary>
    public static string? CommandLine(int pid) => WithProcess(pid, h =>
    {
        NtQueryInformationProcess(h, ProcessCommandLineInformation, 0, 0, out var needed);
        if (needed is <= 0 or > 200_000) return null;
        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (NtQueryInformationProcess(h, ProcessCommandLineInformation, buffer, needed, out _) != 0) return null;
            // UNICODE_STRING: a length in bytes, a capacity, then a pointer to the text behind it in the same buffer.
            var text = Marshal.ReadIntPtr(buffer, nint.Size);
            var bytes = (ushort)Marshal.ReadInt16(buffer);
            return text == 0 ? null : Marshal.PtrToStringUni(text, bytes / 2);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    });

    /// <summary>True when Windows will not let Cue move this app's windows, because it runs as administrator and Cue does not.</summary>
    public static bool OutOfReach(int pid) => !SelfElevated.Value && pid != Environment.ProcessId && Elevated(pid);

    private static readonly Lazy<bool> SelfElevated = new(() => Elevated(Environment.ProcessId));

    private static bool Elevated(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED;
        try
        {
            if (!OpenProcessToken(h, TOKEN_QUERY, out var token)) return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED;
            try { return GetTokenInformation(token, TokenElevation, out var e, sizeof(int), out _) && e != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(h); }
    }

    private static readonly Guid AppModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    /// <summary>The app id a window is grouped by on the taskbar: "Chrome._crx_abc", "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App". Empty when it has none.</summary>
    public static string Aumid(nint hwnd)
    {
        object? o = null;
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out o) != 0 || o is not IPropertyStore store) return "";
            var key = new PROPERTYKEY { fmtid = AppModel, pid = 5 };
            if (store.GetValue(ref key, out var v) != 0) return "";
            // 31 is VT_LPWSTR.
            try { return v.vt == 31 ? Marshal.PtrToStringUni(v.p) ?? "" : ""; }
            finally { PropVariantClear(ref v); }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return ""; }
        finally { if (o is not null) Marshal.ReleaseComObject(o); }
    }
}
