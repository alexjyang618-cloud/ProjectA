using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using Cue.Core;
using Cue.Core.Look;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// A window right behind one of Cue's clear windows. It holds all that is glass: the panes (<see cref="LensPane"/>) and the orb. Windows' own compositor blurs and blends it, at the full rate of the screen, and Cue never reads the screen for it. A thread
/// of its own draws the orb, one picture for each picture of the screen, so nothing that WPF does can hold it up.
/// Windows 11 only, and only where Windows really blurs (<see cref="Trusted"/>). Else WPF draws everything over pictures from <see cref="Frost"/>.
/// The pointer goes through it, it never has the keyboard, and it is left out of screenshots. Every member may be called from any thread.
/// </summary>
internal sealed class Lens : IDisposable
{
    /// <summary>How often the orb is drawn: not at all, some times a second, at every other refresh, or at each.</summary>
    public enum Pace { None, Seldom, Half, Full }

    // ---- the thread that all of them share ----

    private const string Class = "CueGlass";
    private delegate nint WndProc(nint hwnd, uint message, nint w, nint l);
    private static readonly WndProc Proc = DefWindowProcW;      // kept, or it would be collected while Windows still calls it
    private static readonly ConcurrentQueue<Action> Jobs = new();
    private static readonly AutoResetEvent Wake = new(false);
    private static readonly List<Lens> All = [];
    private static readonly Lazy<bool> Works = new(Begin);
    private static Compositor compositor = null!;
    private static LensNative.Easel easel = null!;
    private static OrbBeat beat = new(0);
    private static readonly CompositionBrush?[] Behind = new CompositionBrush?[2];
    private static CompositionCapabilities? abilities;
    private static volatile Heard heard = new(null, null, []);
    private static volatile string cannot = "this Windows cannot blur what is behind a window";
    private static string? told;
    private sealed record Heard(bool? Effects, bool? Fast, List<(uint Maker, uint Flags)> Cards);

    /// <summary>For the checks: as on a PC whose Windows cannot do it.</summary>
    internal static bool Forbidden { get; set; }
    /// <summary>For the checks: as on a PC of which this is true.</summary>
    internal static GlassFacts? Pretended { get; set; }
    /// <summary>What speaks for and against Windows' blur just now.</summary>
    internal static GlassFacts Facts => Pretended ?? new(heard.Effects, heard.Fast, heard.Cards is not [var first, ..] || GlassWay.StandIn(first.Maker, first.Flags), Theme.Remote, Theme.Saving);
    /// <summary>For the checks.</summary>
    internal static IReadOnlyList<(uint Maker, uint Flags)> Cards => heard.Cards;

    /// <summary>Null: this Windows cannot do it. The first time takes a tenth of a second, so not on the UI thread.</summary>
    public static Lens? Open()
    {
        if (Forbidden || !Works.Value) return null;
        var made = new TaskCompletionSource<Lens?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(() =>
        {
            try { made.SetResult(new Lens()); }
            catch (Exception e) { Log.Error("glass window", e); made.SetResult(null); }
        });
        return made.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// The one to use from now on: this one where Windows really blurs, or null, and then Cue does it itself. To be asked whenever something with glass
    /// comes up, since it changes while Cue runs: somebody connects from afar, or Windows begins to save energy. The log hears of each change, and why. On the UI thread.
    /// </summary>
    /// <param name="made">What <see cref="Open"/> gave.</param>
    public static Lens? Trusted(Lens? made)
    {
        var against = Forbidden ? "a check wants it so" : made is null ? cannot : GlassWay.Against(Facts);
        if (told != (against ?? "")) Log.Info("glass", (told = against ?? "") is "" ? "Windows blurs what is behind the glass" : $"Cue blurs what is behind the glass itself: {against}");
        // For the next time, should Windows not tell of a change.
        if (made is not null) Do(Ask);
        return against is null ? made : null;
    }

    /// <summary>Hears what Windows says of its effects. On the thread of the glass.</summary>
    private static void Ask()
    {
        try { heard = new(abilities?.AreEffectsSupported(), abilities?.AreEffectsFast(), LensNative.Cards()); }
        catch (Exception e) { heard = new(null, null, []); Log.Error("glass", e); }
    }

    private static bool Begin()
    {
        // The blur of what is behind a window came with Windows 11.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;
        using var ready = new ManualResetEventSlim();
        var works = false;
        var thread = new Thread(() =>
        {
            try
            {
                LensNative.Queue();
                compositor = new();
                easel = new(compositor);
                _ = Tone(false);        // an effect that Windows does not take fails here, and not with the first request
                try
                {
                    // For a window that is never shown.
                    abilities = LensNative.Abilities(Window());
                    abilities.Changed += (_, _) => Do(Ask);
                }
                catch (Exception e) { Log.Info("glass", "Windows does not tell what its effects can do: " + e.Message); }
                Ask();
                works = true;
            }
            catch (Exception e) { cannot = "Windows cannot do it: " + e.Message; }
            finally { ready.Set(); }
            if (works) Work();
        }) { IsBackground = true, Name = "Cue glass", Priority = ThreadPriority.AboveNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return works;
    }

    private static CompositionBrush Tone(bool dark) => Behind[dark ? 1 : 0] ??= LensNative.Behind(compositor, dark);

    private static void Do(Action job) { Jobs.Enqueue(job); Wake.Set(); }

    private static unsafe void Work()
    {
        var clock = Stopwatch.StartNew();
        beat = new(LensNative.Refresh());
        var last = 0.0;
        var pace = Pace.None;
        while (true)
        {
            while (Jobs.TryDequeue(out var job))
            {
                try { job(); }
                // Words without their glass could not be read. Then WPF draws all of it again.
                catch (Exception e) { for (var i = All.Count - 1; i >= 0; i--) All[i].Fail(e); }
            }
            var now = clock.Elapsed.TotalSeconds;
            // After a rest time begins anew: the first frame is one refresh long.
            if (pace == Pace.None) (beat, last) = (new(LensNative.Refresh()), now);
            var step = beat.Step(now - last);
            var late = pace == Pace.Full && now - last > 1.5 * beat.Period ? now - last : 0;
            last = now;
            pace = Pace.None;
            for (var i = All.Count - 1; i >= 0; i--) if (All[i].Next(step, late) is var wants && wants > pace) pace = wants;
            // The compositor takes over what was changed as soon as this thread looks at its messages.
            while (LensNative.PeekMessageW(out var message, 0, 0, 0, 1)) LensNative.DispatchMessageW(ref message);
            if (pace is Pace.Full or Pace.Half) { LensNative.NextFrame(); if (pace == Pace.Half) LensNative.NextFrame(); continue; }
            if (!Jobs.IsEmpty) continue;
            var handle = Wake.SafeWaitHandle.DangerousGetHandle();
            const uint anything = 0x4FF, alsoOld = 4, ever = uint.MaxValue;
            _ = LensNative.MsgWaitForMultipleObjectsEx(1, &handle, pace == Pace.Seldom ? 250 : ever, anything, alsoOld);
        }
    }

    // ---- one of them ----

    private readonly nint hwnd;
    private readonly DesktopWindowTarget target;
    private readonly Bead bead = new();
    private readonly SpriteVisual orb, ground, collar;
    private readonly CompositionEllipseGeometry round, wider;
    private readonly LensPane[] panes;
    private readonly (Rect At, double Corner, double Opacity)[] asked = [(Rect.Empty, 0, 0), (Rect.Empty, 0, 0)], last = [(Rect.Empty, 0, 0), (Rect.Empty, 0, 0)];
    private LensNative.Canvas? canvas;
    private CompositionSurfaceBrush? paint;
    private readonly Drop drop = StageView.OrbDrop();
    private Palette palette = Palette.Light;
    private OrbInk usual, bad;
    private bool shown, clear, hasOrb, dressed, resting;
    private int wide, across, marked;
    private bool turned;                    // the orb was drawn at each refresh: seconds of that, and what came late
    private double ran, longest;
    private int lates;
    private double scale = 1;
    private Vector2 middle;

    /// <summary>Windows leaves it out of screenshots.</summary>
    public bool Unseen { get; private set; }
    /// <summary>For the checks: how often the orb was drawn, and the window.</summary>
    internal int Pictures => bead.Pictures;
    internal nint Handle => hwnd;
    /// <summary>For the measurements: the last four bits of the number of the picture are drawn beside the orb, this many pixels each.</summary>
    internal int Marks { get; set; }
    /// <summary>How loud the voice is, asked for each picture.</summary>
    public Func<double>? Voice { get; set; }

    /// <summary>A new one, not shown yet.</summary>
    private static nint Window()
    {
        var c = new WNDCLASSEXW { cbSize = Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc), hInstance = GetModuleHandleW(null), lpszClassName = Class };
        RegisterClassExW(ref c);            // fails the second time, and then it is there
        const long unpainted = 0x00200000;  // everything in it comes from the compositor
        var made = CreateWindowExW((uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | unpainted), Class, "", unchecked((uint)WS_POPUP), 0, 0, 1, 1, 0, 0, c.hInstance, 0);
        return made != 0 ? made : throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    private Lens()
    {
        hwnd = Window();
        SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
        const int seesBehind = 17;
        var yes = 1;
        if (DwmSetWindowAttribute(hwnd, seesBehind, ref yes, sizeof(int)) != 0) { DestroyWindow(hwnd); throw new NotSupportedException("no blur behind windows"); }

        target = LensNative.Target(compositor, hwnd);
        var root = compositor.CreateContainerVisual();
        root.RelativeSizeAdjustment = Vector2.One;
        target.Root = root;
        // From the ground up: the message, the text, the glass of the orb, and its picture.
        var note = new LensPane(compositor, easel, root);
        panes = [new(compositor, easel, root), note];
        SpriteVisual Disc(out CompositionEllipseGeometry shape)
        {
            var visual = compositor.CreateSpriteVisual();
            visual.Clip = compositor.CreateGeometricClip(shape = compositor.CreateEllipseGeometry());
            visual.IsVisible = false;
            root.Children.InsertAtTop(visual);
            return visual;
        }
        (collar, ground) = (Disc(out wider), Disc(out round));
        orb = compositor.CreateSpriteVisual();
        orb.IsVisible = false;
        root.Children.InsertAtTop(orb);
        All.Add(this);
    }

    /// <summary>Shows it behind that window, in the same place. Also when it is there already: it may have got out of order.</summary>
    /// <param name="front">The window that everything else of it is drawn in.</param>
    /// <param name="at">In pixels.</param>
    public void Come(nint front, RECT at, double scale) => Do(() =>
    {
        SetWindowPos(hwnd, front, at.Left, at.Top, at.Width, at.Height, SWP_NOACTIVATE | (shown ? 0 : SWP_NOREDRAW));
        if (this.scale != scale || across != at.Width) { (this.scale, across) = (scale, at.Width); Size(); }
        Unseen = UiNative.Hide(hwnd, Stage.HideFromCapture);
        if (shown) return;
        shown = true;
        Frame(0);
        ShowWindow(hwnd, SW_SHOWNA);
        SetWindowPos(hwnd, front, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    });

    public void Hide() => Do(() =>
    {
        if (!shown) return;
        shown = false;
        // When the orb does not turn smoothly on some PC, the log says so in numbers.
        if (ran > 0.5) Log.Info("glass", $"the orb: {ran / beat.Period:0} pictures in {ran:0.0} s, {lates} came late, the longest after {longest * 1000:0} ms");
        (ran, lates, longest, turned) = (0, 0, 0, false);
        ShowWindow(hwnd, SW_HIDE);
        foreach (var pane in panes) { pane.Drop.Jump(false); pane.Forget(); }
    });

    /// <summary>The colours, and whether anything can be seen through it.</summary>
    public void Dress(Palette now, bool see) => Do(() =>
    {
        if (dressed && now == palette && see == clear) return;
        (palette, clear, dressed) = (now, see, true);
        (usual, bad) = see ? (now.Bead.Clear, now.BeadTrouble.Clear) : (now.Bead, now.BeadTrouble);
        var behind = see ? Tone(now.Dark) : null;
        ground.Brush = collar.Brush = behind;
        if (behind is not null) foreach (var pane in panes) pane.Dress(now, behind);
        for (var i = 0; i < panes.Length; i++) Lay(i);
    });

    /// <summary>Does everything once, unseen, so that the first real use finds it ready.</summary>
    public void Warm(double scale) => Do(() =>
    {
        if (shown) return;
        this.scale = scale;
        Draw();
        foreach (var pane in panes)
        {
            pane.Put(new(0, 0, 200, 60), 18, 1, scale);
            pane.Carry(new byte[16], 2, 2);
            pane.Forget();
            pane.Put(Rect.Empty, 0, 0, scale);
        }
    });

    /// <summary>Changes the orb: its look, the ring, whether it is red.</summary>
    public void Orb(Action<Bead> change) => Do(() => change(bead));

    /// <summary>The orb drops in, leaves, or is there or away at once.</summary>
    public void Move(Action<Drop> how) => Do(() => { hasOrb = true; how(drop); });

    /// <summary>It has nothing to do for a long time: it is drawn only now and then.</summary>
    public void Rest(bool quiet) { if (quiet != resting) Do(() => resting = quiet); }

    /// <summary>Where a pane hangs when it is at rest, in the units of the window in front. Empty: there is none.</summary>
    /// <param name="which">0 for the text, 1 for the message.</param>
    public void Pane(int which, Rect at, double corner, double opacity = 1)
    {
        // Compared here, so that what stands still wakes nobody.
        if (last[which] == (at, corner, opacity)) return;
        last[which] = (at, corner, opacity);
        Do(() => { asked[which] = (at, corner, opacity); Lay(which); });
    }

    /// <summary>A pane drops in, leaves, or is there or away at once.</summary>
    public void Hang(int which, Action<Drop> how) => Do(() => how(panes[which].Drop));

    /// <summary>On its way a pane carries this picture of its words, premultiplied BGRA, until <see cref="Release"/>.</summary>
    public void Carry(int which, byte[] pixels, int wide, int high) => Do(() => panes[which].Carry(pixels, wide, high));
    public void Release(int which) => Do(panes[which].Release);

    // ---- on its thread ----

    private void Lay(int which) { var (at, corner, opacity) = asked[which]; panes[which].Put(clear ? at : Rect.Empty, corner, opacity, scale); }

    private void Size()
    {
        // Where StageView hangs its own orb: in the middle of the strip, on whole pixels.
        middle = new((float)Math.Round(across / 2.0), (float)Math.Round((StageView.Top + StageView.OrbSize / 2 + Ui.Orb.Collar) * scale));
        void Fit(SpriteVisual visual, CompositionEllipseGeometry shape, double r)
        {
            var radius = (float)(r * scale);
            visual.Size = new(2 * radius);
            (shape.Center, shape.Radius) = (new(radius), new(radius));
        }
        Fit(ground, round, OrbBody.Pane);
        Fit(collar, wider, OrbBody.Ringed);
        (wide, hung) = (0, (float.NaN, 0));
        for (var i = 0; i < panes.Length; i++) Lay(i);
    }

    /// <summary>Windows does not do it any more: its compositor was started anew, or something else is lost. On the thread of the glass.</summary>
    public event Action? Lost;

    private Pace Next(double dt, double late)
    {
        if (shown && turned) (ran, lates, longest) = (ran + dt, lates + (late > 0 ? 1 : 0), Math.Max(longest, late > 0 ? late : dt));
        try { return Frame(dt); }
        catch (Exception e) { Fail(e); return Pace.None; }
    }

    private void Fail(Exception e)
    {
        Log.Error("glass", e);
        cannot = "Windows' compositor was lost";
        All.Remove(this);
        shown = false;
        ShowWindow(hwnd, SW_HIDE);
        Lost?.Invoke();
    }

    /// <summary>One frame. How soon it wants the next.</summary>
    private Pace Frame(double dt)
    {
        if (!shown) return Pace.None;
        var moves = false;
        foreach (var pane in panes) moves |= pane.Step(dt);
        var orbs = hasOrb ? Turn(dt) : Pace.None;
        turned = orbs == Pace.Full;
        return moves ? Pace.Full : orbs;
    }

    private Pace Turn(double dt)
    {
        var moving = drop.Step(dt);
        See(!drop.Away);
        if (drop.Away) return Pace.None;
        bead.Level = Voice?.Invoke() ?? 0;
        var changes = bead.Step(dt);
        if (bead.Stale(scale, usual, bad) || Marks != marked) Draw();
        See(true);

        // On its way by parts of a pixel, at rest on whole ones.
        var down = drop.Moving ? (float)(drop.Value * scale) : (float)Math.Round(drop.Value * scale);
        if (hung != (down, wide))
        {
            hung = (down, wide);
            void Hang(SpriteVisual visual, double half) => visual.Offset = new((float)(middle.X - half), (float)(middle.Y - half) + down, 0);
            Hang(orb, wide / 2.0);
            Hang(ground, OrbBody.Pane * scale);
            Hang(collar, OrbBody.Ringed * scale);
        }
        if (moving) return Pace.Full;
        // Nothing travels, but the voice still shows.
        if (!changes) return bead.Calm && bead.Look is OrbLook.Listening ? Pace.Half : Pace.None;
        return resting ? Pace.Seldom : bead.Look is OrbLook.Rest && bead.Ring is null ? Pace.Half : Pace.Full;
    }

    // What was said to the compositor last. Asking it takes longer than painting the orb.
    private (float Down, int Wide) hung = (float.NaN, 0);
    private (bool Orb, bool Glass, float Collar) seen;

    private void See(bool here)
    {
        var now = (here, here && clear, here && clear ? (float)bead.Collared : 0);
        if (now == seen) return;
        seen = now;
        (orb.IsVisible, ground.IsVisible, collar.IsVisible, collar.Opacity) = (now.Item1, now.Item2, now.Item3 > 0, now.Item3);
    }

    private void Draw()
    {
        var pixels = bead.Paint(scale, usual, bad);
        var fresh = canvas is null || wide != bead.Wide;
        if (fresh)
        {
            wide = bead.Wide;
            canvas?.Dispose();
            paint?.Dispose();
            canvas = easel.Make(wide, wide);
            paint = compositor.CreateSurfaceBrush(canvas.Surface);
            paint.Stretch = CompositionStretch.None;
            (orb.Brush, orb.Size) = (paint, new(wide));
        }
        if (Marks > 0) Mark(pixels);
        marked = Marks;
        canvas!.Put(pixels, fresh || bead.Whole || Marks > 0 ? 0 : (int)(wide / 2.0 - (OrbBody.Ringed + 1) * scale));
    }

    private void Mark(byte[] pixels)
    {
        for (var y = wide / 2; y < wide / 2 + Marks; y++)
            for (var x = 0; x < 4 * Marks; x++)
            {
                var one = pixels.AsSpan((y * wide + x) * 4, 4);
                one.Fill((bead.Pictures >> x / Marks & 1) != 0 ? (byte)255 : (byte)0);
                one[3] = 255;
            }
    }

    /// <summary>For the measurements: where on the screen the marks are, in pixels from the corner of the window.</summary>
    internal (int X, int Y) MarksAt => ((int)middle.X - wide / 2, (int)middle.Y);

    public void Dispose() => Do(() =>
    {
        All.Remove(this);
        target.Root = null;
        target.Dispose();
        canvas?.Dispose();
        DestroyWindow(hwnd);
    });
}
