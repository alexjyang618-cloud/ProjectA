using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Cue.App.Screen;
using Cue.Core;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// Puts the numbers on the screen: one clear window over all of them that lets every click through, never gets the keyboard and is left out of
/// screenshots, as the ring is. Some times a second it asks Windows where the window under them is, which takes a few millionths of a second. When
/// that was moved, they go with it; when it has another size or cannot be seen, they go and say so.
/// </summary>
internal sealed class Numbers : INumbers, IDisposable
{
    private const int Tick = 30;            // ms between two looks at the window under them
    private const int Fading = 6;           // so many looks later the empty window is put away

    private readonly Dispatcher ui;
    private readonly Func<Settings> settings;
    private readonly NumbersView view = new();
    private readonly NumbersWindow window;
    private readonly DispatcherTimer follow;
    private int turn;                       // grows with every Show and Hide: whoever has an older one is late

    // Only on the UI thread.
    private IReadOnlyList<(int N, Box Badge)> marks = [];
    private nint under, front;              // the window they are on, and the one that had the keyboard when they came
    private Box home;                       // where the window was when they were made
    private int dx, dy;                     // it was moved by so much since
    private int empty;
    private bool frames, gone;
    private TimeSpan lastFrame;

    public event Action? Lost;

    /// <param name="over">The lowest window of the overlay: what Cue says stays above the numbers.</param>
    public Numbers(Dispatcher ui, Func<Settings> settings, Func<nint> over)
    {
        (this.ui, this.settings) = (ui, settings);
        window = new(view, over);
        window.Shifted += () => Parts.Safely(() => { if (marks.Count > 0) Lay(); });
        follow = new(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(Tick) };
        follow.Tick += (_, _) => Parts.Safely(Follow);
        Theme.Changed += OnTheme;
    }

    // ---- from any thread ----

    public IReadOnlyList<Display> Displays
    {
        get
        {
            try { return [.. ScreenNative.Monitors().Select(m => new Display(m, Area.Around(m).Scale))]; }
            catch (Exception e) { Log.Error("numbers", e); return []; }
        }
    }

    public IReadOnlyList<Box> Over(ScreenState seen)
    {
        try { return AppWindow.Over((nint)seen.Handle, seen.Bounds); }
        catch (Exception e) { Log.Error("numbers", e); return []; }
    }

    public void Show(IReadOnlyList<NumberMark> marks, ScreenState seen) => Post(() =>
    {
        if (marks.Count == 0) { Leave(); return; }
        var fresh = this.marks.Count == 0;
        this.marks = [.. marks.Select(m => (m.N, m.Badge))];
        (under, front, home, dx, dy) = ((nint)seen.Handle, GetForegroundWindow(), seen.Bounds, 0, 0);
        if (fresh) view.Come(Calm);
        Lay();
        // WPF may have moved it to where it thinks the window is.
        if (!window.IsVisible) { window.Appear(); Lay(); }
        if (fresh && !Calm) Wake();
        follow.Start();
        // The window may have moved between the read and now.
        Follow();
    });

    public void Hide() => Post(Leave);

    // ---- on the UI thread ----

    private bool Calm => settings().ReducedMotion || !(Stage.Moves ?? SystemParameters.ClientAreaAnimation);

    /// <summary>
    /// At once, without a fade: something is about to be pressed there, or the page is moving under them. The window is hidden a moment later, when
    /// it is empty, because Windows shows its last picture again when it comes back.
    /// </summary>
    private void Leave()
    {
        Sleep();
        if (marks.Count == 0) return;
        (marks, empty) = ([], 0);
        view.Clear();
        window.Shrink();
    }

    /// <summary>The window around all of them, and each in its place there. In pixels, so every monitor and every scale works.</summary>
    private void Lay()
    {
        var corner = Put();
        view.Draw(marks, corner, VisualTreeHelper.GetDpi(view).DpiScaleX);
    }

    /// <returns>Its upper left corner, as if nothing had moved since the numbers were made.</returns>
    private (int X, int Y) Put()
    {
        const int air = 4;                  // for the line of shade around a badge
        int left = (int)Math.Floor(marks.Min(m => m.Badge.X)) - air, top = (int)Math.Floor(marks.Min(m => m.Badge.Y)) - air;
        int right = (int)Math.Ceiling(marks.Max(m => m.Badge.Right)) + air, bottom = (int)Math.Ceiling(marks.Max(m => m.Badge.Bottom)) + air;
        window.Put(new() { Left = left + dx, Top = top + dy, Right = right + dx, Bottom = bottom + dy });
        // Where a copy of the screen cannot leave this window out, only the badges are taken for covered, and not all that is between them.
        Camera.WithoutUs.Covers(window.Handle, [.. marks.Select(m => m.Badge with { X = m.Badge.X + dx, Y = m.Badge.Y + dy })]);
        return (left, top);
    }

    private void Follow()
    {
        if (marks.Count == 0)
        {
            if (++empty < Fading) return;
            follow.Stop();
            window.Hide();
            return;
        }
        if (under == 0 || home.Empty) return;
        var now = ScreenNative.Bounds(under);
        // The desktop is as large as all monitors together, and is no window that moves.
        var desk = home == ScreenNative.VirtualDesktop;
        if (!IsWindow(under) || IsIconic(under) || !desk && (Math.Abs(now.W - home.W) > 1 || Math.Abs(now.H - home.H) > 1) || Other())
        {
            Leave();
            Lost?.Invoke();
            return;
        }
        var by = desk ? (0, 0) : ((int)(now.X - home.X), (int)(now.Y - home.Y));
        if (by == (dx, dy)) return;
        (dx, dy) = by;
        // Nothing in the picture has changed, only its place.
        Put();
    }

    /// <summary>Another program has come to the front. The numbers lie above every window, so they must not wait for the next read.</summary>
    private bool Other() => GetForegroundWindow() is var now && now != front && now != under && AppWindow.Real(now) && ScreenNative.Pid(now) != ScreenNative.Pid(under);

    private void Wake()
    {
        if (frames || gone) return;
        frames = true;
        lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Sleep()
    {
        if (!frames) return;
        frames = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e) => Parts.Safely(() =>
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (at == lastFrame) return;                        // WPF may ask twice for one frame
        var dt = lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (at - lastFrame).TotalSeconds);
        lastFrame = at;
        if (!view.Step(dt)) Sleep();
    });

    private void OnTheme() => Parts.Safely(() => { if (marks.Count > 0) Lay(); });

    /// <summary>What comes late, for numbers that are not wanted any more, does nothing.</summary>
    private void Post(Action work)
    {
        var mine = Interlocked.Increment(ref turn);
        if (!ui.HasShutdownStarted) ui.BeginInvoke(DispatcherPriority.Normal, () => { if (!gone && Volatile.Read(ref turn) == mine) Parts.Safely(work); });
    }

    public void Dispose()
    {
        Interlocked.Increment(ref turn);
        if (!ui.CheckAccess()) { if (!ui.HasShutdownStarted) ui.BeginInvoke(Close); return; }
        Close();
    }

    private void Close()
    {
        if (gone) return;
        gone = true;
        follow.Stop();
        Sleep();
        Theme.Changed -= OnTheme;
        window.Close();
    }

    /// <summary>A clear window that is never clicked and never in front of the keyboard, like the ring's.</summary>
    private sealed class NumbersWindow : Window
    {
        private readonly nint hwnd;
        private readonly Func<nint> over;
        private RECT place;

        public nint Handle => hwnd;
        /// <summary>It is on a monitor with another scale now, or the monitors have changed.</summary>
        public event Action? Shifted;

        public NumbersWindow(NumbersView view, Func<nint> over)
        {
            this.over = over;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = 10; Height = 10; Left = -32000; Top = -32000; Title = "Cue";
            Content = view;
            hwnd = new WindowInteropHelper(this).EnsureHandle();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)((long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST));
            HwndSource.FromHwnd(hwnd)?.AddHook((nint h, int m, nint w, nint l, ref bool handled) =>
            {
                // WPF resizes the window to Windows' suggestion. It is put back where it belongs afterwards.
                if (m is WM_DPICHANGED or WM_DISPLAYCHANGE) Dispatcher.BeginInvoke(() => { place = default; Shifted?.Invoke(); });
                return 0;
            });
        }

        public void Appear()
        {
            // Before it can be seen for the first time, so that no copy of the screen ever has it.
            UiNative.Hide(hwnd, Stage.HideFromCapture);
            if (!IsVisible) Show();
            place = default;
        }

        /// <summary>In pixels: above every program, and right under what Cue itself has there.</summary>
        public void Put(RECT to)
        {
            var same = to.Left == place.Left && to.Top == place.Top && to.Right == place.Right && to.Bottom == place.Bottom;
            place = to;
            var how = SWP_NOACTIVATE | (same ? SWP_NOMOVE | SWP_NOSIZE : 0);
            var above = over();
            // A window that is put under one which is not above all others is not above them any more, either.
            var top = above != 0 && ((long)GetWindowLongPtr(above, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
            SetWindowPos(hwnd, top ? above : HWND_TOPMOST, to.Left, to.Top, to.Width, to.Height, how);
        }

        /// <summary>Nothing of it is seen from now on. It stays on its monitor, so its scale stays too.</summary>
        public void Shrink()
        {
            SetWindowPos(hwnd, 0, place.Left, place.Top, 1, 1, SWP_NOACTIVATE | SWP_NOZORDER);
            place = default;
        }
    }
}
