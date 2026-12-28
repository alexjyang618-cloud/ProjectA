using System.Runtime.InteropServices;
using Cue.Core;
using static Cue.App.Input.InputNative;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// Keeps the pages of Chrome, Edge and the apps built on them working while another window covers them. A browser that nobody can see stops drawing,
/// and what it tells UI Automation is then old: a box that was ticked reads as empty for good. But it goes on for as long as the taskbar shows its
/// little pictures of windows, and it knows those by the class of their window. So Cue has a window of that class: one clear pixel, far off every
/// screen, there only while a job works in a covered window. Nothing comes forward, nothing moves (measured: awake after 30 ms, asleep again half a
/// second after it goes). Should a browser know it no more one day, what is read there is old, and the hands say that nothing has changed.
/// </summary>
internal static class Awake
{
    private const string Kind = "TaskListThumbnailWnd";
    private const uint WM_WANTED = 0x8001;
    private static readonly WndProc Procedure = DefWindowProcW;
    private static readonly Lazy<nint> Window = new(Make, LazyThreadSafetyMode.ExecutionAndPublication);
    private static long until;

    /// <summary>From now on, and for so long. Said again it is so long from then.</summary>
    /// <returns>True when it was not there before, so that pages need a moment now.</returns>
    public static bool Keep(int ms)
    {
        if (Window.Value is not (not 0 and var window)) return false;
        Volatile.Write(ref until, Environment.TickCount64 + ms);
        if (IsWindowVisible(window)) return false;
        PostMessageW(window, WM_WANTED, 0, 0);
        return true;
    }

    private static nint Make()
    {
        var made = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                var cls = new WNDCLASSEXW { cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Procedure), hInstance = GetModuleHandleW(null), lpszClassName = Kind };
                const uint popup = 0x80000000, clear = (uint)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) | (uint)(ScreenNative.WS_EX_TRANSPARENT | WS_EX_LAYERED);
                var window = RegisterClassExW(ref cls) == 0 ? 0 : CreateWindowExW(clear, Kind, null, popup, -32000, -32000, 1, 1, 0, 0, GetModuleHandleW(null), 0);
                // Once and for all, or every look would have to take it out of its picture first.
                if (window != 0) SetWindowDisplayAffinity(window, WDA_EXCLUDEFROMCAPTURE);
                made.SetResult(window);
                if (window == 0) { Log.Info("eyes", "no window to keep covered pages awake"); return; }
                const int hide = 0, withoutFocus = 4;
                while (GetMessageW(out var msg, 0, 0, 0) > 0)
                {
                    if (msg.message == WM_WANTED)
                    {
                        ShowWindow(window, withoutFocus);
                        while (Environment.TickCount64 < Volatile.Read(ref until))
                        {
                            while (PeekMessageW(out var other, 0, 0, 0, 1)) Input.InputNative.DispatchMessageW(ref other);
                            Thread.Sleep(50);
                        }
                        ShowWindow(window, hide);
                    }
                    else ScreenNative.DispatchMessageW(ref msg);
                }
            }
            catch (Exception e) { Log.Error("awake", e); made.TrySetResult(0); }
        }) { IsBackground = true, Name = "Cue awake" }.Start();
        return made.Task.Result;
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
}
