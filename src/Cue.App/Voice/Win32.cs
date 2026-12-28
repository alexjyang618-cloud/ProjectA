using System.Runtime.InteropServices;

namespace Cue.App.Voice;

/// <summary>The Windows calls that keys, microphone and voice need.</summary>
internal static class Win32
{
    /// <summary>Marks input that Cue sends (dwExtraInfo), so it never counts as the owner's.</summary>
    public const nuint OwnInput = 0x43554531;
    /// <summary>Marks keys of the owner that waited for the typing box and are sent on to it, and the sign after the last of them. Still the owner's: only the hook that kept them knows them.</summary>
    public const nuint KeptInput = 0x43554532, KeptEnd = 0x43554533;

    public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    public const int WM_QUIT = 0x12, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_TIMER = 0x113, WM_HOTKEY = 0x312;
    public const int WM_MOUSEMOVE = 0x200, WM_MBUTTONUP = 0x208, WM_XBUTTONUP = 0x20C, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MBUTTONDOWN = 0x207, WM_MOUSEWHEEL = 0x20A, WM_XBUTTONDOWN = 0x20B;
    public const int WM_APP = 0x8000;
    public const uint MOD_NOREPEAT = 0x4000;
    public const uint GA_ROOT = 2, KEYEVENTF_EXTENDEDKEY = 1, KEYEVENTF_KEYUP = 2, LLKHF_EXTENDED = 1;

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public nint Hwnd; public uint Message; public nuint WParam; public nint LParam; public uint Time; public POINT Pt; public uint Private; }
    [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public uint VkCode, ScanCode, Flags, Time; public nuint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT Pt; public uint MouseData, Flags, Time; public nuint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint Size, Time; }

    // INPUT with the union laid out for x64 and ARM64: the mouse part is the largest and sets the size.
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public nuint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int Dx, Dy; public uint MouseData, Flags, Time; public nuint ExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT Mouse; [FieldOffset(0)] public KEYBDINPUT Key; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint Type; public INPUTUNION U; }

    public delegate nint HookProc(int code, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] public static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool PostThreadMessageW(uint thread, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern nuint SetTimer(nint hwnd, nuint id, uint ms, nint proc);
    [DllImport("user32.dll")] public static extern bool KillTimer(nint hwnd, nuint id);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] public static extern nint WindowFromPoint(POINT pt);
    [DllImport("user32.dll")] public static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, [In] INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyW(uint code, uint kind);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] nint[]? layouts);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanExW(char c, nint layout);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);

    [StructLayout(LayoutKind.Sequential)] private struct PowerThrottling { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(nint process, int kind, ref PowerThrottling info, uint size);

    public static uint Pid(nint hwnd) { if (hwnd == 0) return 0; GetWindowThreadProcessId(hwnd, out var pid); return pid; }

    /// <summary>One key down or up. Without the extended flag Windows takes the right Ctrl key for the left one.</summary>
    public static void Key(ushort vk, bool up, nuint tag = OwnInput)
    {
        var extended = vk is 0xA3 or 0xA5 or 0x5B or 0x5C or 0x5D or >= 0x21 and <= 0x28 or 0x2D or 0x2E;
        var key = new KEYBDINPUT { Vk = vk, Scan = (ushort)MapVirtualKeyW(vk, 0), Flags = (up ? KEYEVENTF_KEYUP : 0) | (extended ? 1u : 0), ExtraInfo = tag };
        SendInput(1, [new INPUT { Type = 1, U = new INPUTUNION { Key = key } }], Marshal.SizeOf<INPUT>());
    }

    /// <summary>Key 0xE8 belongs to nobody: pressed between Win down and Win up it keeps Start closed, and between Alt down and up the menu bar.</summary>
    public static void MeaninglessKey()
    {
        INPUT Make(uint flags) => new() { Type = 1, U = new INPUTUNION { Key = new KEYBDINPUT { Vk = 0xE8, Flags = flags, ExtraInfo = OwnInput } } };
        SendInput(2, [Make(0), Make(KEYEVENTF_KEYUP)], Marshal.SizeOf<INPUT>());
    }

    /// <summary>One of the owner's keyboard layouts types characters with AltGr, as most outside the US do.</summary>
    public static bool HasAltGr()
    {
        var layouts = new nint[Math.Max(0, GetKeyboardLayoutList(0, null))];
        GetKeyboardLayoutList(layouts.Length, layouts);
        return layouts.Any(HasAltGr);
    }

    public static bool HasAltGr(nint layout)
    {
        const int ctrlAlt = 6;
        for (var c = '!'; c <= '\u20AC'; c = c == '\u017F' ? '\u20AC' : (char)(c + 1))
            if (VkKeyScanExW(c, layout) is var key && key != -1 && ((key >> 8) & ctrlAlt) == ctrlAlt) return true;
        return false;
    }

    /// <summary>
    /// Windows 11 runs programs without a normal window on its slow, thrifty cores. Recognising speech there would take
    /// three times as long, so Cue asks for full speed. It is idle nearly all the time anyway.
    /// </summary>
    public static void FullSpeed()
    {
        try
        {
            var info = new PowerThrottling { Version = 1, ControlMask = 1 | 4, StateMask = 0 };      // execution speed, timer resolution
            var size = (uint)Marshal.SizeOf<PowerThrottling>();
            if (SetProcessInformation(GetCurrentProcess(), 4, ref info, size)) return;
            info.ControlMask = 1;       // Windows 10 does not know the second one
            SetProcessInformation(GetCurrentProcess(), 4, ref info, size);
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { }
    }
}
