using System.Diagnostics;
using Cue.App.Input;
using Cue.Core;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>A job stays in one window while the owner is in another: see <see cref="Workplace"/>. What of that the eyes have to do is here.</summary>
public sealed partial class Eyes
{
    public void Stay(long window) => Workplace.Stay((nint)window);

    public Task<ScreenState> GlanceAsync(CancellationToken ct) => ReadAsync(false, HardMs, ct, theirs: true);

    public void Acts(bool opens) => Workplace.Acts(opens);

    public Task ActedAsync()
    {
        var home = Workplace.Home;
        var front = GetForegroundWindow();
        // What Cue has opened came to the front while the owner was working in another window. Unless they have gone there themselves, they get it back.
        if (home == 0 || front == home || !IsWindow(home) || !(front == 0 || Workplace.Has(front) || AppWindow.Own(front))) { Workplace.Acted(); Owner.PassKeys?.Invoke(); return Task.CompletedTask; }
        return Task.Run(() =>
        {
            Owner.HoldKeys?.Invoke(home);
            try { Workplace.Returned(home); Raise.To(home, CancellationToken.None); }
            finally { Workplace.Acted(); Owner.PassKeys?.Invoke(); }
        });
    }

    /// <summary>The window that counts now: the one of the job, or else the one in front. Null: the job's is closed, or there is none.</summary>
    internal AppWindow? Front() => Workplace.Now() switch { 0 => AppWindow.Front(watch.Last), -1 => null, var stays => AppWindow.Of(stays) };

    // ---- a window that nobody sees ---------------------------------------------------------------------------------

    /// <summary>
    /// Before every look and every step in a window that the owner is not in: a page that is covered altogether is kept working (<see cref="Awake"/>).
    /// A minimized window has nothing to read at all, so it comes back, behind the one the owner is in.
    /// </summary>
    internal void Uncover(AppWindow front)
    {
        if (!Workplace.Elsewhere) return;
        if (IsIconic(front.Hwnd))
        {
            const int withoutFocus = 4;
            var theirs = GetForegroundWindow();
            ShowWindowAsync(front.Hwnd, withoutFocus);
            for (var n = 0; n < 40 && IsIconic(front.Hwnd); n++) Thread.Sleep(10);
            const uint noSize = 1, noMove = 2, noActivate = 0x10;
            SetWindowPos(front.Hwnd, theirs, 0, 0, 0, 0, noSize | noMove | noActivate);
        }
        if (!Paged(front) || AppWindow.Shows(front.Hwnd, Choose.Meet(Bounds(front.Hwnd), VirtualDesktop))) return;
        // Longer than a step and the look after it take, and shorter than Claude mostly thinks.
        if (!Awake.Keep(AwakeMs)) return;
        // The window with the page comes back as soon as it is drawn, and a frame later it says what is on it.
        for (var n = 0; n < 20 && front.WebViews().Count == 0; n++) Thread.Sleep(15);
        Thread.Sleep(50);
        Log.Info("eyes", "a page that is covered goes on working");
    }

    private const int AwakeMs = 4000;

    /// <summary>It shows pages, or is an app built like that. The window of the page itself is put away while nobody sees it.</summary>
    private static bool Paged(AppWindow front)
    {
        if (ClassName(front.Hwnd).StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return true;
        var paged = false;
        EnumChildWindows(front.Hwnd, (h, _) => !(paged = ClassName(h).StartsWith("Chrome_", StringComparison.Ordinal)), 0);
        return paged;
    }

    // ---- what waits for a look -------------------------------------------------------------------------------------

    private IDisposable? waiting;

    /// <summary>The owner's pointer rests where it brought something up. It goes back once that was read, after this time at the latest, or when they want it.</summary>
    internal void AfterLook(IDisposable give, int mostMs, Func<bool> now)
    {
        Interlocked.Exchange(ref waiting, give)?.Dispose();
        _ = Worker.Run("Cue pointer back", () =>
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < mostMs && ReferenceEquals(Volatile.Read(ref waiting), give) && !now();) Thread.Sleep(30);
            give.Dispose();
            Interlocked.CompareExchange(ref waiting, null, give);
            return true;
        });
    }

    private void Looked() => Interlocked.Exchange(ref waiting, null)?.Dispose();
}
