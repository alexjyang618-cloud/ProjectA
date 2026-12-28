using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Look;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// Shows the owner where to click. A window of its own, no larger than the ring and its words, that lets every click through, never gets the
/// keyboard and is left out of screenshots. A thread asks for the place of the control some times a second, and the ring goes with it. The same
/// thread has small pictures of the control taken, so that the line goes around its shape. Where that is not possible it is a rounded box.
/// </summary>
internal sealed class Ring : IRing, IDisposable
{
    /// <summary>Between two looks at the control, in ms: while it moves, and once it stands still.</summary>
    private const int Lively = 90, Still = 180;
    /// <summary>So many looks in a row must miss it before the ring goes: a page that is drawn anew is without its controls for a moment.</summary>
    private const int Misses = 2;
    /// <summary>Room for the shadow, and for the ring that comes from further out. In units.</summary>
    private const double Room = Glass.Shade;

    private readonly Dispatcher ui;
    private readonly Eyes eyes;
    private readonly Func<Settings> settings;
    private readonly RingView view = new();
    private readonly RingWindow window;
    private readonly Frost frost;
    private Lens? made, lens;               // the window right behind this one in which Windows can blend the glass, and the same while it is used
    private bool asked;                     // whether there is one is known
    private readonly AutoResetEvent wake = new(false);
    private readonly Helper tracer = new("Cue ring shape");
    private int turn;                       // grows with every Show and Hide: whoever has an older one is late
    private volatile Boxed? now;

    // Only on the UI thread.
    private Size words;
    private Glide x = new(0, Pace), y = new(0, Pace), w = new(0, Pace), h = new(0, Pace);
    private const double Pace = 0.05;
    private RECT last;
    private Box shown;
    private bool? ground;
    private Traced shape;                   // what was found in the picture of the control, and how large the control was in it
    private Box pictured;
    private bool known;
    private bool frames, gone;
    private TimeSpan lastFrame;

    private sealed record Boxed(Box Box);

    /// <summary>The part of the screen that it covers, in pixels; empty when it is not there. Also raised when its line goes around something else in there. On the UI thread.</summary>
    public event Action<RECT>? Placed;
    public event Action<bool>? Sight;
    public Box? Now => now?.Box;

    // For Cue's own pointer, on the UI thread, while Placed is raised.
    /// <summary>Where the control is that the ring stands around, or is on its way to. Null: it is not up.</summary>
    public Box? Goal => view.Up ? new(x.Target, y.Target, w.Target, h.Target) : null;
    /// <summary>What its line goes around there: the control, or the shape in it.</summary>
    public Box Shown => shown;
    /// <summary>What the line lies on is dark. Null: not known.</summary>
    public bool? Ground => ground;

    /// <summary>For the checks.</summary>
    internal RingView View => view;
    internal nint Handle => window.Handle;

    public Ring(Dispatcher ui, Eyes eyes, Func<Settings> settings)
    {
        (this.ui, this.eyes, this.settings) = (ui, eyes, settings);
        window = new(view);
        frost = new(ui);
        frost.Changed += () => Parts.Safely(Frosted);
        _ = Task.Run(Lens.Open).ContinueWith(t => ui.BeginInvoke(() => Parts.Safely(() => Adopt(t.IsCompletedSuccessfully ? t.Result : null))), TaskScheduler.Default);
        window.Shifted += () => Parts.Safely(Lay);
        Theme.Changed += OnTheme;
    }

    /// <summary>Windows could make its glass, or not (null). Whether it is used is asked anew each time a ring comes.</summary>
    private void Adopt(Lens? one)
    {
        if (gone) { one?.Dispose(); return; }
        (made, asked) = (one, true);
        made?.Hang(0, d => d.Jump(true));     // the words slide out by themselves
        if (made is not null) made.Lost += () => ui.BeginInvoke(() => Parts.Safely(() => { made = null; Use(null); if (view.Up) Watch(); }));
        Choose();
    }

    /// <summary>Who blends the glass under the words from now on: Windows, or WPF. Not while a ring is up.</summary>
    private void Choose() { if (asked && !window.IsVisible) Use(Lens.Trusted(made)); }

    private void Use(Lens? now) { if (now != lens) lens = view.Lens = window.Lens = now; }

    // ---- from any thread ----

    public void Show(Mark mark)
    {
        var mine = Interlocked.Increment(ref turn);
        now = null;
        wake.Set();
        // The last one is over, also when its Hide came too late to be done: what goes by its place must not take this one for the same.
        Post(mine, () => { Choose(); if (view.Up) view.Go(Calm); Tell(default); words = view.Say(mark.Caption); (shape, pictured, known) = (default, default, false); });
        Worker.Run("Cue ring", () => { Watch(mark, mine); return true; });
    }

    public void Hide()
    {
        var mine = Interlocked.Increment(ref turn);
        now = null;
        wake.Set();
        Post(mine, Leave);
    }

    /// <summary>On a thread of its own, for as long as this mark is shown.</summary>
    private void Watch(Mark mark, int mine)
    {
        var follow = new Follow(eyes, mark);
        bool? seen = null;
        var (missed, same) = (0, 0);
        var tracing = Tracing.Of(mark, settings(), Area.Around(mark.Place).Scale);
        Task<Traced?>? job = null;
        long since = 0;
        Box of = default;
        while (Volatile.Read(ref turn) == mine)
        {
            Box? at = null;
            try { at = follow.Look(); }
            catch (Exception e) when (Uia.Known(e)) { }
            catch (Exception e) { Log.Error("ring", e); }
            if (Volatile.Read(ref turn) != mine) return;
            missed = at is null ? missed + 1 : 0;
            if (at is { } box)
            {
                same = now?.Box == box ? same + 1 : 0;
                now = new(box);
                if (tracing is { } ways)
                {
                    var ms = Environment.TickCount64;
                    if (job is null && settings().Pictures && ways.Due(ms, box, same > 0)) (job, since, of) = (tracer.Run(() => Look(ways, box)), ms, box);
                    // The first line is drawn around the shape at once when that is known soon enough. After that nobody waits for it.
                    if (job is not null && seen != true) Task.WaitAny([job], Tracing.Wait);
                    if (Volatile.Read(ref turn) != mine) return;
                    if (job is { IsCompleted: true })
                    {
                        if (ways.Take(job.IsCompletedSuccessfully ? job.Result : null) is { } found) { var size = of; Post(mine, () => Shape(found, size)); }
                        job = null;
                    }
                    else if (job is not null && Environment.TickCount64 - since > Tracing.Late) { Log.Info("ring", "the picture of the control took too long"); tracing = null; }
                }
                // Now and then also when it stands still: a menu that opened since would lie over it.
                if (same % 6 == 0 || seen != true) Post(mine, () => Stand(box));
                if (seen != true) Sight?.Invoke(true);
                seen = true;
            }
            else if (seen is null || seen == true && missed >= Misses)
            {
                now = null;
                Post(mine, Leave);
                Sight?.Invoke(false);
                seen = false;
            }
            wake.WaitOne(same > 3 || seen == false ? Still : Lively);
        }
    }

    /// <summary>The shape of the control on the screen now. The picture is gone when this returns. Null: no picture, or the last one again.</summary>
    private static Traced? Look(Tracing ways, Box box)
    {
        try
        {
            var around = ways.Around(box);
            if (Eyes.SecretWindows().Any(b => b.Hits(around)) || Camera.Crop(around) is not { } p) return null;
            var print = 14695981039346656037UL;
            foreach (var one in p.Pixels) print = (print ^ one) * 1099511628211UL;
            return ways.New(print) ? Tracer.Trace(p.Pixels, p.W, p.H, box with { X = box.X - p.Area.X, Y = box.Y - p.Area.Y }, ways.Scale) : null;
        }
        catch (Exception e) { Log.Error("ring", e); return null; }
    }

    // ---- on the UI thread ----

    private void Shape(Traced found, Box of)
    {
        (shape, pictured, known) = (found, of, true);
        if (!view.Up) return;               // it is drawn when the ring comes
        Lay();
        Wake();
    }

    private bool Calm => settings().ReducedMotion || !(Stage.Moves ?? SystemParameters.ClientAreaAnimation);

    /// <summary>The control is here now.</summary>
    private void Stand(Box box)
    {
        (x.Target, y.Target, w.Target, h.Target) = (box.X, box.Y, box.W, box.H);
        if (view.Dark || !view.Up || Calm) { x.Jump(box.X); y.Jump(box.Y); w.Jump(box.W); h.Jump(box.H); }
        Lay();
        if (!view.Up)
        {
            window.Appear();
            // First up, then its place: only a ring that is up says where it is, and the pointer and the orb wait for that.
            view.Come(Calm);
            Lay();              // WPF may have moved it to where it thinks the window is
        }
        Watch();
        Wake();
    }

    private void Leave()
    {
        if (view.Up) view.Go(Calm);
        Tell(default);
        Wake();
    }

    /// <summary>The window as large as what is in it, and both where they belong. In pixels, so every monitor scale works.</summary>
    private void Lay()
    {
        if (words.Width <= 0 || w.Value <= 0) return;
        var control = new Box(x.Value, y.Value, w.Value, h.Value);
        var area = Area.Around(control);
        var work = area.Work;
        // A menu can lie over the taskbar, and what is on the taskbar itself is outside of the free part.
        var free = control.MidY >= work.Top && control.MidY < work.Bottom && control.MidX >= work.Left && control.MidX < work.Right ? work : area.Whole;
        var spot = RingSpot.Of(control, new(free.Left, free.Top, free.Width, free.Height), area.Scale, words.Width, words.Height);
        var room = Math.Ceiling(Room * area.Scale);
        int left = (int)(Math.Min(spot.Ring.X, spot.Words.X) - room), top = (int)(Math.Min(spot.Ring.Y, spot.Words.Y) - room);
        int right = (int)(Math.Max(spot.Ring.Right, spot.Words.Right) + room), bottom = (int)(Math.Max(spot.Ring.Bottom, spot.Words.Bottom) + room);
        window.Put(new() { Left = left, Top = top, Right = right, Bottom = bottom });
        // What WPF takes for a unit: the scale of the monitor, once Windows has told it.
        var scale = VisualTreeHelper.GetDpi(view).DpiScaleX;
        Rect In(Box b) => new((b.X - left) / scale, (b.Y - top) / scale, b.W / scale, b.H / scale);
        view.Put(In(spot.Ring), spot.Corner / scale, In(spot.Words), spot.Side, scale);
        // Its glass is a window of its own, and only the words stand on it.
        if (lens is not null) Camera.WithoutUs.Covers(lens.Handle, StageCover.Of(new(left, top, right - left, bottom - top), scale, null, [new(new((spot.Words.X - left) / scale, (spot.Words.Y - top) / scale, spot.Words.W / scale, spot.Words.H / scale), false)]));
        // A control of which only a part can still be seen has a box around that part.
        var fits = shape.Path is not null && Tracing.Alike(pictured, new(0, 0, w.Target, h.Target));
        view.Trace(fits ? shape.Path : null, 1 / scale, new((control.X - left) / scale, (control.Y - top) / scale),
            new((area.Whole.Left - left) / scale, (area.Whole.Top - top) / scale, area.Whole.Width / scale, area.Whole.Height / scale), known ? shape.Dark : null, Calm);
        if (frost.Picture is not null) Frosted();
        // One that fades has said that it is gone, though it may still glide.
        if (view.Up) Tell(new() { Left = left + (int)room, Top = top + (int)room, Right = right - (int)room, Bottom = bottom - (int)room },
            PointerSpot.Shown(new(x.Target, y.Target, w.Target, h.Target), fits ? shape.Path : null, area.Scale), known ? shape.Dark : null);
    }

    private void Tell(RECT place, Box thing = default, bool? dark = null)
    {
        if (place.Left == last.Left && place.Top == last.Top && place.Right == last.Right && place.Bottom == last.Bottom && thing == shown && dark == ground) return;
        (last, shown, ground) = (place, thing, dark);
        Placed?.Invoke(place);
    }

    /// <summary>Has the glass look at what is behind the words now.</summary>
    private void Watch()
    {
        var see = Theme.Transparency && !Theme.Now.HighContrast;
        view.See = see;
        if (lens is not null) { lens.Dress(Theme.Now, see); if (frost.Picture is not null) { frost.Rest(); view.Show(null, Rect.Empty); } return; }
        if (see && window is { Unseen: true, IsVisible: true })
            frost.Watch(window.OnScreen(view.Words), Area.Around(new(x.Value, y.Value, w.Value, h.Value)).Scale, !view.Moving);
        else { frost.Rest(); view.Show(null, Rect.Empty); }
    }

    private void Frosted() { if (window.IsVisible) view.Show(frost.Picture, window.OnView(frost.Where)); }

    private void Wake()
    {
        if (frames || gone) return;
        frames = true;
        lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e) => Parts.Safely(() =>
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (at == lastFrame) return;                        // WPF may ask twice for one frame
        var dt = lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (at - lastFrame).TotalSeconds);
        lastFrame = at;
        var moved = x.Step(dt) | y.Step(dt) | w.Step(dt) | h.Step(dt);
        if (moved) Lay();
        var busy = moved | view.Step(dt);
        if (view.Dark) { window.Hide(); frost.Rest(); view.Show(null, Rect.Empty); busy = false; } else Watch();
        if (busy) return;
        frames = false;
        CompositionTarget.Rendering -= OnFrame;
    });

    private void OnTheme() => Parts.Safely(() => { view.Redress(); if (view.Up) { Lay(); Watch(); } });

    /// <summary>What comes late, for a ring that is not shown any more, does nothing.</summary>
    private void Post(int mine, Action work)
    {
        if (ui.HasShutdownStarted) return;
        ui.BeginInvoke(DispatcherPriority.Normal, () => { if (!gone && Volatile.Read(ref turn) == mine) Parts.Safely(work); });
    }

    public void Dispose()
    {
        Interlocked.Increment(ref turn);
        wake.Set();
        if (!ui.CheckAccess()) { if (!ui.HasShutdownStarted) ui.BeginInvoke(Close); return; }
        Close();
    }

    private void Close()
    {
        if (gone) return;
        gone = true;
        if (frames) CompositionTarget.Rendering -= OnFrame;
        Theme.Changed -= OnTheme;
        made?.Dispose();
        frost.Dispose();
        tracer.Dispose();
        window.Close();
    }

    /// <summary>A clear window that is never clicked and never in front of the keyboard.</summary>
    private sealed class RingWindow : Window
    {
        private readonly nint hwnd;
        private RECT place;

        public nint Handle => hwnd;
        public Lens? Lens { get; set; }
        /// <summary>Windows leaves it out of screenshots, so what is behind it can be read while it is up.</summary>
        public bool Unseen { get; private set; }
        /// <summary>It is on a monitor with another scale now, or the monitors have changed.</summary>
        public event Action? Shifted;

        public RingWindow(RingView view)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = 10; Height = 10; Left = -32000; Top = -32000; Title = "Cue";
            Content = view;
            hwnd = new WindowInteropHelper(this).EnsureHandle();
            IsVisibleChanged += (_, _) => { if (!IsVisible) Lens?.Hide(); };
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
            Unseen = UiNative.Hide(hwnd, Stage.HideFromCapture);
            if (!IsVisible) Show();
            place = default;
        }

        /// <summary>In pixels, above everything. A menu that opened since is above everything too, so it is said each time.</summary>
        public void Put(RECT to)
        {
            var same = to.Left == place.Left && to.Top == place.Top && to.Right == place.Right && to.Bottom == place.Bottom;
            place = to;
            if (same) SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            else SetWindowPos(hwnd, HWND_TOPMOST, to.Left, to.Top, to.Width, to.Height, SWP_NOACTIVATE);
            if (IsVisible) Lens?.Come(hwnd, to, VisualTreeHelper.GetDpi(this).DpiScaleX);
        }

        /// <summary>A place of the view in screen pixels, and one on the screen in the view's units.</summary>
        public RECT OnScreen(Rect at)
        {
            if (at.IsEmpty || !GetWindowRect(hwnd, out var me)) return default;
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            return new() { Left = me.Left + (int)Math.Floor(at.Left * scale), Top = me.Top + (int)Math.Floor(at.Top * scale), Right = me.Left + (int)Math.Ceiling(at.Right * scale), Bottom = me.Top + (int)Math.Ceiling(at.Bottom * scale) };
        }

        public Rect OnView(RECT at)
        {
            if (at.Width <= 0 || !GetWindowRect(hwnd, out var me)) return Rect.Empty;
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            return new((at.Left - me.Left) / scale, (at.Top - me.Top) / scale, at.Width / scale, at.Height / scale);
        }
    }
}
