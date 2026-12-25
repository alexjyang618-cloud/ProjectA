using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Cue.Core;
using Cue.Core.Look;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// Cue's own pointer: a small window that lets every click through, never gets the keyboard and is left out of screenshots, as the ring is.
/// <see cref="PointerMotion"/> says where it is; this puts it there. The pointer of Windows is neither read nor moved here.
/// </summary>
internal sealed class CuePointer : IPointer, IDisposable
{
    private readonly Dispatcher ui;
    private readonly Func<Settings> settings;
    private readonly Func<Area?> orb;
    private readonly PointerMotion motion;
    private readonly CuePointerView view = new();
    private readonly PointerWindow window;
    private Ring? ring;

    // Only on the UI thread.
    private bool frames, gone, refused;
    private TimeSpan lastFrame;

    /// <param name="orb">The monitor that the orb hangs on: it comes from there.</param>
    public CuePointer(Dispatcher ui, Func<Settings> settings, Func<Area?> orb)
    {
        (this.ui, this.settings, this.orb) = (ui, settings, orb);
        motion = new(static (x, y) => { var a = Area.Around(new(x, y, 0, 0)); return (In(a.Whole), a.Scale); });
        window = new(view);
        window.Shifted += () => Parts.Safely(() => { if (window.IsVisible) Lay(); });
        Theme.Changed += OnTheme;
    }

    /// <summary>For the checks.</summary>
    internal PointerMotion Motion => motion;
    internal nint Handle => window.Handle;
    internal bool Asleep => !frames && !window.IsVisible;

    /// <summary>It points at whatever this ring stands around.</summary>
    public void Join(Ring ring)
    {
        this.ring = ring;
        ring.Placed += OnPlaced;
        ring.Sight += OnSight;
    }

    // ---- from any thread ----

    public void Begin() => Post(motion.Begin);
    public void FlyTo(int x, int y) => Post(() => { if (On) { view.Wear(false, null); motion.FlyTo(x, y, Orb); } });
    public void Follow(int x, int y, int ms) => Post(() => { if (On) { view.Wear(false, null); motion.Follow(x, y, ms / 1000.0, Orb); } });
    public void Click() => Post(motion.Click);
    public void Rest(Box place) => Post(() => { if (On) { view.Wear(false, null); motion.Rest(place, Orb); } });
    public void End() => Post(() => motion.End(Orb));
    public void Hide() => Post(motion.Hide);

    private void OnSight(bool on) { if (!on) Post(motion.Lost); }

    // ---- on the UI thread ----

    /// <summary>Raised with every place of the ring, and with none when it goes.</summary>
    private void OnPlaced(RECT all) => Tell(() =>
    {
        if (all.Width <= 0) motion.Pointed();
        else if (On && ring is { Goal: { } control } r) { view.Wear(true, r.Ground); motion.Point(control, In(all), Orb, r.Shown); }
    });

    /// <summary>It is wanted, and Windows leaves it out of pictures of the screen: a place under it would be missing for Claude otherwise.</summary>
    private bool On
    {
        get
        {
            if (!settings().CuePointer) return false;
            if (window.Unseen || !Stage.HideFromCapture || window.Shroud()) return true;
            if (!refused) { refused = true; Log.Info("pointer", "Windows does not leave its window out of pictures of the screen, so Cue's pointer stays away"); }
            return false;
        }
    }

    private bool Calm => settings().ReducedMotion || !(Stage.Moves ?? SystemParameters.ClientAreaAnimation);

    private (double X, double Y) Orb { get { var a = orb() ?? Area.OfFront(); return PointerSpot.Orb(In(a.Work), a.Scale); } }

    private static Box In(RECT r) => new(r.Left, r.Top, r.Width, r.Height);

    private void Post(Action work)
    {
        if (!ui.HasShutdownStarted) ui.BeginInvoke(DispatcherPriority.Normal, () => Tell(work));
    }

    private void Tell(Action work) => Parts.Safely(() =>
    {
        if (gone) return;
        motion.Calm = Calm;
        work();
        if (motion.Dark) { if (window.IsVisible) window.Hide(); return; }
        if (!window.IsVisible)
        {
            Lay();
            window.Appear();
        }
        // Also when nothing moves: a menu that opened since would lie over it.
        Lay();
        if (motion.Moving) Wake();
    });

    /// <summary>The window around the tip, in pixels, so every monitor scale works.</summary>
    private void Lay()
    {
        var pose = motion.Pose;
        var at = PointerSpot.Window(pose.X, pose.Y, pose.Scale);
        window.Put(new() { Left = (int)at.X, Top = (int)at.Y, Right = (int)at.Right, Bottom = (int)at.Bottom });
        var pixel = VisualTreeHelper.GetDpi(view).DpiScaleX;
        view.Put(pose, (at.MidX, at.MidY), at.W / 2 / pixel, pixel);
    }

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
        // The press does not wait for a picture, so a late frame counts whole, up to a point.
        var dt = lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.1, (at - lastFrame).TotalSeconds);
        lastFrame = at;
        var busy = motion.Step(dt);
        if (motion.Dark) window.Hide(); else Lay();
        if (!busy) Sleep();
    });

    private void OnTheme() => Parts.Safely(() => { view.Redress(); if (window.IsVisible) Lay(); });

    public void Dispose()
    {
        if (!ui.CheckAccess()) { if (!ui.HasShutdownStarted) ui.BeginInvoke(Close); return; }
        Close();
    }

    private void Close()
    {
        if (gone) return;
        gone = true;
        Sleep();
        if (ring is { } r) { r.Placed -= OnPlaced; r.Sight -= OnSight; }
        Theme.Changed -= OnTheme;
        window.Close();
    }

    /// <summary>A clear window that is never clicked and never in front of the keyboard.</summary>
    private sealed class PointerWindow : Window
    {
        private readonly nint hwnd;
        private RECT place;

        public nint Handle => hwnd;
        /// <summary>Windows leaves it out of screenshots.</summary>
        public bool Unseen { get; private set; }
        /// <summary>It is on a monitor with another scale now, or the monitors have changed.</summary>
        public event Action? Shifted;

        public PointerWindow(CuePointerView view)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = 10; Height = 10; Left = -32000; Top = -32000; Title = "Cue";
            Content = view;
            hwnd = new WindowInteropHelper(this).EnsureHandle();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)((long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST));
            // Before it is ever up: a step takes a picture of the screen right before it presses, and hiding a window only then costs two frames.
            Shroud();
            HwndSource.FromHwnd(hwnd)?.AddHook((nint h, int m, nint w, nint l, ref bool handled) =>
            {
                // WPF resizes the window to Windows' suggestion. It is put back where it belongs afterwards.
                if (m is WM_DPICHANGED or WM_DISPLAYCHANGE) Dispatcher.BeginInvoke(() => { place = default; Shifted?.Invoke(); });
                return 0;
            });
        }

        public bool Shroud() => Unseen = UiNative.Hide(hwnd, Stage.HideFromCapture);

        public void Appear()
        {
            Shroud();
            Show();
            place = default;                                // WPF may have moved it to where it thinks the window is
        }

        /// <summary>In pixels, above everything.</summary>
        public void Put(RECT to)
        {
            var sized = to.Width == place.Width && to.Height == place.Height;
            var same = sized && to.Left == place.Left && to.Top == place.Top;
            place = to;
            SetWindowPos(hwnd, HWND_TOPMOST, to.Left, to.Top, to.Width, to.Height, SWP_NOACTIVATE | (same ? SWP_NOMOVE | SWP_NOSIZE : sized ? SWP_NOSIZE : 0));
        }
    }
}
