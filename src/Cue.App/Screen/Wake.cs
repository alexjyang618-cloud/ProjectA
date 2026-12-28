// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Accessibility;
using Cue.Core;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// Chrome, Edge and every app built on them (Teams, Slack, Discord, VS Code) keep their pages out of UI Automation until
/// something asks the way a screen reader does. Two ways, the quiet one first:
///
/// 1. <see cref="Knock"/> asks that one window what a screen reader asks first. It touches no other app.
/// 2. <see cref="Announce"/> turns on Windows' "a screen reader is running" flag for a moment. Every app hears it, and some
///    change their ways while it is on: a PowerShell opened then starts without its line editor, and VS Code asks about
///    screen readers. So it stays on for a few seconds, and only when knocking did not help.
/// </summary>
internal static class Wake
{
    private sealed class App { public int Knocks, Calls, Helped; public bool Worked, Called; public long FirstMs, LastMs; }
    private static readonly ConcurrentDictionary<int, App> Apps = new();

    static Wake()
    {
        // A normal exit and a crash both put the flag back. A killed process cannot, but the flag is never saved, so it ends with the Windows session.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Quiet();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Quiet();
    }

    /// <summary>The page showed up. Next time an empty page is only an empty page.</summary>
    public static void Worked(int pid)
    {
        var app = Apps.GetOrAdd(pid, _ => new App());
        if (app.Called) app.Helped++;
        app.Called = false;
        app.Worked = true;
        app.Knocks = 0;
    }

    public static bool HasWorked(int pid) => Apps.TryGetValue(pid, out var a) && a.Worked;

    /// <summary>Asked again and again, and no page ever came. Waiting for it would make every read of this app slow.</summary>
    public static bool InVain(int pid) => Apps.TryGetValue(pid, out var a) && !a.Worked && a.Knocks > 8 && Environment.TickCount64 - a.FirstMs > 10_000;

    /// <summary>
    /// The page is not there: ask for it. Returns at once when it just did. Blocks for a few milliseconds, so only on a worker.
    /// </summary>
    public static void Ask(int pid, IReadOnlyList<nint> webViews)
    {
        var app = Apps.GetOrAdd(pid, _ => new App());
        var now = Environment.TickCount64;
        if (app.Knocks > 0 && now - app.LastMs < 250) return;
        app.LastMs = now;
        if (app.Knocks++ == 0) app.FirstMs = now;
        foreach (var view in webViews) Knock(view);
        // Knocked, waited, and still nothing. A page that is still loading needs up to a second after the first knock.
        if (app.Knocks < 4 || now - app.FirstMs < 1200) return;
        // Telling every app is for apps that need it: not when knocking has worked here before, nor when telling did not help twice.
        if (app.Helped == 0 && (app.Worked || app.Calls >= 2)) return;
        app.Calls++;
        app.Called = true;
        Announce(stay: app.Helped >= 2);
    }

    // ---- asking one window -----------------------------------------------------------------------------------------

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider { [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out nint found); }

    private static readonly Guid AccessibleId = new("618736e0-3c3d-11cf-810c-00aa00389b71"), Accessible2Id = new("e89f726e-c4f4-4c19-bb19-b647d7fa8478");

    public static void Knock(nint webView)
    {
        try
        {
            if (!Answers(webView, 120)) return;
            // Chrome puts out a question that only screen readers answer (object id 1), and then waits for someone to ask for a name.
            SendMessageTimeoutW(webView, WM_GETOBJECT, 0, 1, SMTO_ABORTIFHUNG, 120, out _);
            if (Accessible(webView) is not { } acc) return;
            _ = acc.get_accName(0);
            _ = acc.accChildCount;
            // Asking for the interface that only screen readers use says it once more. The answer cannot cross processes; asking is enough.
            if (acc is IServiceProvider services)
            {
                Guid service = AccessibleId, wanted = Accessible2Id;
                if (services.QueryService(ref service, ref wanted, out var found) == 0 && found != 0) Marshal.Release(found);
            }
        }
        catch (Exception e) when (Uia.Known(e)) { }
    }

    private static IAccessible? Accessible(nint hwnd)
    {
        var id = AccessibleId;
        return AccessibleObjectFromWindow(hwnd, OBJID_CLIENT, ref id, out var found) == 0 ? found as IAccessible : null;
    }

    /// <summary>The page in this window is still loading.</summary>
    public static bool Busy(nint webView)
    {
        const int busy = 0x800;
        try { return Answers(webView, 80) && Accessible(webView)?.get_accState(0) is int state && (state & busy) != 0; }
        catch (Exception e) when (Uia.Known(e)) { return false; }
    }

    /// <summary>
    /// A text cursor blinks in this window: true or false when the app says so, null when it does not. Browsers do, and it
    /// is the surest sign that a plain-looking box on a page takes text.
    /// </summary>
    public static bool? Caret(nint hwnd)
    {
        const uint caret = 0xFFFFFFF8;
        const int invisible = 0x8000, offscreen = 0x10000;
        try
        {
            var id = AccessibleId;
            if (!Answers(hwnd, 80) || AccessibleObjectFromWindow(hwnd, caret, ref id, out var found) != 0 || found is not IAccessible acc) return null;
            return acc.get_accState(0) is int state ? (state & (invisible | offscreen)) == 0 : null;
        }
        catch (Exception e) when (Uia.Known(e)) { return null; }
    }

    // ---- telling every app -----------------------------------------------------------------------------------------

    private static int on;
    private static long offAt;

    private static void Announce(bool stay)
    {
        Volatile.Write(ref offAt, stay ? long.MaxValue : Environment.TickCount64 + 3000);
        if (Interlocked.CompareExchange(ref on, 1, 0) != 0) return;
        // On its own thread: Windows tells every window in turn, and a hung one can hold that up for seconds.
        new Thread(() =>
        {
            try
            {
                if (!SystemParametersInfoGet(SPI_GETSCREENREADER, 0, out var already, 0) || already != 0) { Volatile.Write(ref on, 0); return; }
                SystemParametersInfoSet(SPI_SETSCREENREADER, 1, 0, SPIF_SENDCHANGE);
                Log.Info("eyes", "asked all apps for their pages");
                while (Environment.TickCount64 < Volatile.Read(ref offAt)) Thread.Sleep(250);
                Quiet();
            }
            catch (Exception e) { Log.Error("screen reader flag", e); }
        }) { IsBackground = true, Name = "Cue page wake" }.Start();
    }

    /// <summary>Puts the flag back if Cue turned it on. Safe to call at any time.</summary>
    public static void Quiet()
    {
        if (Interlocked.Exchange(ref on, 0) != 1) return;
        // The flag changes at once; telling every window can take long when one hangs, and Cue may be closing.
        var tell = new Thread(() => SystemParametersInfoSet(SPI_SETSCREENREADER, 0, 0, SPIF_SENDCHANGE)) { IsBackground = true };
        tell.Start();
        tell.Join(1000);
    }
}

/// <summary>
/// Knows the last real window the owner worked in, and wakes the page of a browser as soon as it comes to the front, so
/// it is there by the time the owner presses the talk key. Costs nothing while the owner stays in one window.
/// </summary>
internal sealed class Watch : IDisposable
{
    private readonly WinEventProc onFront;
    private uint thread;
    private nint last;

    public nint Last => Volatile.Read(ref last);

    public Watch()
    {
        onFront = (_, _, hwnd, _, _, _, _) => { try { Seen(hwnd); } catch (Exception e) { Log.Error("front watch", e); } };
        new Thread(() =>
        {
            UsePhysicalPixels();
            thread = GetCurrentThreadId();
            var hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, onFront, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            Seen(GetForegroundWindow());
            while (GetMessageW(out var msg, 0, 0, 0) > 0) DispatchMessageW(ref msg);
            if (hook != 0) UnhookWinEvent(hook);
        }) { IsBackground = true, Name = "Cue front watch" }.Start();
    }

    private void Seen(nint hwnd)
    {
        Workplace.Came(hwnd);
        // The copy that Windows lays over a hung window comes and goes with it. What was there before counts.
        if (!AppWindow.Real(hwnd) || Behind(hwnd) != hwnd) return;
        Volatile.Write(ref last, hwnd);
        // Not on this thread: a busy browser would hold up the next event.
        _ = Task.Run(async () =>
        {
            for (int n = 0; n < 3; n++)
            {
                await Task.Delay(n == 0 ? 250 : 900);
                if (GetForegroundWindow() != hwnd) return;
                var pid = Pid(hwnd);
                if (Wake.HasWorked(pid)) return;
                if (AppWindow.Of(hwnd)?.WebViews() is not { Count: > 0 } views) return;
                foreach (var v in views) Wake.Knock(v);
            }
        });
    }

    public void Dispose() { if (thread != 0) PostThreadMessageW(thread, WM_QUIT, 0, 0); }
}
