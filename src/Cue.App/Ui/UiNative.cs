// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Runtime.InteropServices;
using System.Text;

namespace Cue.App.Ui;

/// <summary>The Win32 calls the windows of Cue need. Coordinates are physical pixels.</summary>
internal static class UiNative
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }
    // The union in INPUT is as large as MOUSEINPUT, its biggest member: 32 bytes on 64-bit Windows.
    [StructLayout(LayoutKind.Explicit, Size = 32)] public struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public int type; public InputUnion u; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEXW
    {
        public int cbSize; public uint style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public nint hIconSm;
    }

    public const int GWL_EXSTYLE = -20;
    public const long WS_POPUP = 0x80000000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOREDRAW = 0x8, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200, SWP_NOSENDCHANGING = 0x400;
    public static readonly nint HWND_TOPMOST = -1;
    public const int SW_HIDE = 0, SW_SHOWNA = 8, SW_RESTORE = 9;
    public const int WM_MOUSEACTIVATE = 0x21, WM_DPICHANGED = 0x2E0, WM_DISPLAYCHANGE = 0x7E, WM_NCHITTEST = 0x84, WM_SETTINGCHANGE = 0x1A, WM_POWERBROADCAST = 0x218;
    public const int MA_NOACTIVATE = 3;
    public const uint MONITOR_DEFAULTTONEAREST = 2, MONITOR_DEFAULTTOPRIMARY = 1;
    public const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
    public const uint LWA_ALPHA = 2;
    public const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    public const uint LLKHF_INJECTED = 0x10, LLKHF_EXTENDED = 0x1;
    public const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(nint hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassExW(ref WNDCLASSEXW c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern nint DefWindowProcW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("gdi32.dll")] public static extern nint CreateSolidBrush(uint colorBgr);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(nint o);
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    public const uint SRCCOPY = 0x00CC0020, ULW_ALPHA = 2;
    [DllImport("user32.dll")] public static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] public static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] public static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)] public static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] public static extern bool GdiFlush();
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UpdateLayeredWindow(nint hwnd, nint screen, ref POINT at, ref SIZE size, nint source, ref POINT from, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll", SetLastError = true, EntryPoint = "UpdateLayeredWindow")]
    public static extern bool FadeLayeredWindow(nint hwnd, nint screen, nint at, nint size, nint source, nint from, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    [DllImport("user32.dll")] public static extern int FillRect(nint dc, ref RECT r, nint brush);
    [DllImport("user32.dll")] public static extern bool GetClientRect(nint hwnd, out RECT r);
    [DllImport("user32.dll")] public static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);

    [DllImport("user32.dll")] public static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] public static extern nint MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    public delegate nint HookProc(int code, nint w, nint l);
    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);

    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref MARGINS margins);
    [StructLayout(LayoutKind.Sequential)] public struct POWER { public byte Line, Battery, Percent, Saver; public uint Left, Full; }
    [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out POWER status);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] public static extern bool PlaySoundW(nint data, nint module, uint flags);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool DestroyIcon(nint icon);

    /// <summary>Leaves a window of Cue's out of screenshots and recordings, or not. True when Windows really leaves it out.</summary>
    public static bool Hide(nint hwnd, bool hide) =>
        SetWindowDisplayAffinity(hwnd, hide ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE) && hide && GetWindowDisplayAffinity(hwnd, out var now) && now == WDA_EXCLUDEFROMCAPTURE;

    public static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    /// <summary>Whether a key is down, and whether it went down since the last time somebody asked: it may be up again by now.</summary>
    public static (bool Down, bool Since) Tapped(int vk)
    {
        var state = GetAsyncKeyState(vk);
        return ((state & 0x8000) != 0, (state & 1) != 0);
    }

    public static string ClassName(nint hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassNameW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>A window for the log: its program and its kind, never its title.</summary>
    public static string Who(nint hwnd)
    {
        if (hwnd == 0) return "no window";
        GetWindowThreadProcessId(hwnd, out var pid);
        var program = "a program that is gone";
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); program = p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return $"{program} ({ClassName(hwnd)})";
    }

    /// <summary>
    /// Brings one of Cue's own windows to the front, or gives the front back to another app. Windows allows that only to the
    /// app that had the last input. Tries a plain call, then joins the front thread's input for a moment (never a hung one),
    /// then taps Alt, which unlocks the foreground; the blank key keeps Alt from opening a menu.
    /// </summary>
    public static bool Raise(nint hwnd) => Raise(hwnd, out _);

    /// <param name="how">For the log: which of the ways it took.</param>
    public static bool Raise(nint hwnd, out string how)
    {
        how = "no window";
        if (hwnd == 0 || !IsWindow(hwnd)) return false;
        how = "it was in front";
        if (GetForegroundWindow() == hwnd) return true;
        how = "asked";
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return true;
        var front = GetForegroundWindow();
        if (front != 0 && !IsHungAppWindow(front) && !IsHungAppWindow(hwnd))
        {
            how = "joined the app in front";
            var theirs = GetWindowThreadProcessId(front, out _);
            var me = GetCurrentThreadId();
            var joined = theirs != 0 && theirs != me && AttachThreadInput(me, theirs, true);
            try { BringWindowToTop(hwnd); SetForegroundWindow(hwnd); }
            finally { if (joined) AttachThreadInput(me, theirs, false); }
            if (GetForegroundWindow() == hwnd) return true;
        }
        how = "tapped Alt";
        const ushort alt = 0x12, blank = 0xE8;
        const uint up = 2;
        Tap([(alt, 0), (blank, 0), (blank, up)]);
        try { SetForegroundWindow(hwnd); }
        finally { Tap([(alt, up)]); }
        if (GetForegroundWindow() == hwnd) return true;
        how = "refused";
        return false;
    }

    private static void Tap((ushort Key, uint Flags)[] keys) =>
        SendInput((uint)keys.Length, [.. keys.Select(k => new INPUT { type = 1, u = new() { ki = new() { wVk = k.Key, dwFlags = k.Flags, dwExtraInfo = Input.Hands.Tag } } })], Marshal.SizeOf<INPUT>());
}

/// <summary>One monitor in physical pixels: the whole of it, the part without the taskbar, and its scale.</summary>
internal readonly record struct Area(UiNative.RECT Whole, UiNative.RECT Work, double Scale)
{
    /// <summary>The monitor with the front window; with none (or only the desktop), the one with the pointer.</summary>
    public static Area OfFront()
    {
        var front = UiNative.GetForegroundWindow();
        if (front != 0 && !UiNative.IsIconic(front) && UiNative.ClassName(front) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))
            return Of(UiNative.MonitorFromWindow(front, UiNative.MONITOR_DEFAULTTONEAREST));
        UiNative.GetCursorPos(out var p);
        return Of(UiNative.MonitorFromPoint(p, UiNative.MONITOR_DEFAULTTONEAREST));
    }

    /// <summary>The monitor that has most of this, or is nearest.</summary>
    public static Area Around(Cue.Core.Box place) => Of(UiNative.MonitorFromPoint(new UiNative.POINT { X = (int)place.MidX, Y = (int)place.MidY }, UiNative.MONITOR_DEFAULTTONEAREST));

    private static Area Of(nint monitor)
    {
        var info = new UiNative.MONITORINFO { cbSize = Marshal.SizeOf<UiNative.MONITORINFO>() };
        if (!UiNative.GetMonitorInfoW(monitor, ref info) || info.rcWork.Width <= 0)
        {
            var guess = new UiNative.RECT { Right = 1280, Bottom = 720 };
            return new(guess, guess, 1);
        }
        double scale = 1;
        try { if (UiNative.GetDpiForMonitor(monitor, 0, out var x, out _) == 0 && x > 0) scale = x / 96.0; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return new(info.rcMonitor, info.rcWork, scale);
    }
}
