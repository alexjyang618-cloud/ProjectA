using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Cue.Core;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The overlay as a picture: the orb, the text on its glass, and a message under or in place of it. Each hangs by itself from
/// the upper edge. It knows nothing of windows, monitors or time limits (Stage does), so a test can draw any state of it.
/// Sizes are in WPF units (1/96 inch at the monitor's scale).
/// </summary>
internal sealed class StageView : Canvas
{
    /// <summary>The widest card.</summary>
    public const double Wide = 520;
    internal const double Top = 6, OrbSize = 60;
    private const double Between = 8;
    /// <summary>The text starts under the ring that the orb may have.</summary>
    private const double Under = Top + OrbSize + 2 * Orb.Collar;
    private const double TextLate = 0.075, OrbLateOut = 0.08;

    private readonly Orb orb = new(OrbSize);
    private readonly GlassBox text = new(), note = new();
    private readonly Drop orbDrop = OrbDrop(), textDrop = TextDrop(), noteDrop = TextDrop();
    private Glide notePlace = new(Under, 0.085);
    // What drops is laid out where it will hang and only shifted from there, so that on its way nothing has to be drawn again.
    private readonly TranslateTransform orbShift = new(), textShift = new(), noteShift = new();
    private double unlit;
    private Lens? lens;                      // Windows draws the glass and the orb, right behind this view
    private bool see = true;
    private bool noted;                      // a message has its place under the text
    public StageView()
    {
        hangs = [(text, textDrop), (note, noteDrop)];
        Theme.Dress(this);
        ClipToBounds = true;                     // what hangs above the edge is not there
        Background = null;                       // nothing drawn means the pointer goes through
        foreach (var e in new UIElement[] { note, text, orb }) Children.Add(e);
        orb.RenderTransform = orbShift;
        (text.RenderTransform, note.RenderTransform) = (textShift, noteShift);
        AutomationProperties.SetName(this, "Cue");
        SizeChanged += (_, _) => { Refit(Calm, Calm); Place(); Moved?.Invoke(); };
        text.Resized += OnResized;
        note.Resized += OnResized;
        text.Touched += () => stale[0] = true;
        Place();
    }

    private void OnResized() { stale[0] = stale[1] = true; Refit(Calm, Calm); Place(); Moved?.Invoke(); }

    /// <summary>New colours. The act has to be made again by whoever made it.</summary>
    public void Redress()
    {
        Theme.Dress(this);
        foreach (var g in new[] { text, note }) g.Redraw();
        orb.InvalidateVisual();
        lens?.Dress(Theme.Now, see);
    }

    /// <summary>How the orb and the text come and go. What Windows blends behind this view moves by the same.</summary>
    internal static Drop OrbDrop() => new(-112, 0.66, 0.255, 0.34);
    internal static Drop TextDrop() => new(-160, 0.70, 0.27, 0.33);

    /// <summary>What Windows blends behind this view. With it the glass here is clear, and the orb hangs there. Null: everything is drawn here.</summary>
    public Lens? Lens
    {
        get => lens;
        set
        {
            if (lens == value) return;
            lens = value;
            if (lens is not null)
            {
                var (look, trouble, ring, calm, there) = (orb.Look, orb.Trouble, orb.Ring, orb.Calm, orbDrop.Here);
                lens.Dress(Theme.Now, see);
                lens.Orb(b => (b.Calm, b.Look, b.Trouble, b.Ring) = (calm, look, trouble, ring));
                lens.Move(d => d.Jump(there));
                for (var i = 0; i < 2; i++) { var here = (i == 0 ? textDrop : noteDrop).Here; lens.Hang(i, d => d.Jump(here)); }
            }
            Clear();
            Place();
        }
    }

    /// <summary>Whether glass may be see-through at all.</summary>
    public bool See { get => see; set { if (see == value) return; see = value; lens?.Dress(Theme.Now, see); Clear(); Place(); } }

    private bool Composed => lens is not null && see;
    private void Clear() => text.Open = note.Open = Composed;

    // What WPF draws is on the screen some frames later than what Windows blends. So while a pane drops or leaves, Windows moves its words as
    // well, as a picture, and the real ones are away for that time.
    private readonly (GlassBox Box, Drop Drop)[] hangs;
    /// <summary>Its words have changed since their picture was taken; it has still to set off, and since when.</summary>
    private readonly bool[] stale = new bool[2], owed = new bool[2], carried = new bool[2];
    private readonly long[] since = new long[2], until = new long[2];

    private const double Overlap = 0.035;
    private static long Now => System.Diagnostics.Stopwatch.GetTimestamp();
    private static long Ticks(double seconds) => (long)(seconds * System.Diagnostics.Stopwatch.Frequency);

    /// <summary>Has a pane come, once there is a picture of its words.</summary>
    private void Send(int which, double late, bool fresh)
    {
        var drop = hangs[which].Drop;
        if (fresh && lens is not null) { var up = drop.Up; lens.Hang(which, d => { d.Up = up; d.Jump(false); }); }
        drop.Come(late);
        if (lens is null || !drop.Moving) return;
        if (Composed) (owed[which], since[which]) = (true, Now + Ticks(late));
        else lens.Hang(which, d => d.Come(late));
    }

    /// <summary>Has it leave.</summary>
    private void Dismiss(int which)
    {
        var drop = hangs[which].Drop;
        // Its picture lies over the words for two frames before they go and it moves, or there would be a pane without words in between.
        var rests = Composed && drop.Here && !carried[which] && !owed[which];
        if (rests) { Picture(which); until[which] = Now + Ticks(0.02); }
        drop.Go();
        owed[which] = false;
        var up = drop.Up;
        lens?.Hang(which, d => { d.Up = up; d.Go(rests ? Overlap : 0); });
    }

    /// <summary>At once, there or away.</summary>
    private void Land(int which, bool here)
    {
        hangs[which].Drop.Jump(here);
        owed[which] = false;
        var up = hangs[which].Drop.Up;
        lens?.Hang(which, d => { d.Up = up; d.Jump(here); });
    }

    private void Picture(int which)
    {
        stale[which] = false;
        if (hangs[which].Box.Picture(VisualTreeHelper.GetDpi(this).DpiScaleX) is var (pixels, wide, high)) lens!.Carry(which, pixels, wide, high);
    }

    /// <summary>Before each frame: what has to be known behind this view for the way.</summary>
    private void Carry()
    {
        for (var i = 0; i < 2; i++)
        {
            if (!Composed || !hangs[i].Drop.Moving || !owed[i] && !carried[i]) { stale[i] = owed[i] = false; continue; }
            if (owed[i] || stale[i]) Picture(i);
            if (!owed[i]) continue;
            owed[i] = false;
            var late = Math.Max(0, (since[i] - Now) / (double)Ticks(1));
            lens!.Hang(i, d => d.Come(late));
        }
    }

    /// <summary>Changes the orb, here and behind.</summary>
    private void Behind(Action<Bead> behind) => lens?.Orb(behind);
    /// <summary>Has the orb come or go, here and behind.</summary>
    private void Hang(Action<Drop> how) { how(orbDrop); lens?.Move(how); }

    /// <summary>Things that travel or fade show at once.</summary>
    public bool Calm { get; set { if (field == value) return; field = orb.Calm = value; Behind(b => b.Calm = value); } }
    /// <summary>What is on the glass, or null.</summary>
    public Act? Act => text.Act;
    public OrbLook Look => orb.Look;
    internal Orb Orb => orb;
    internal int Pictures => lens?.Pictures ?? orb.Pictures;
    /// <summary>How loud. The orb behind asks for that itself.</summary>
    public double Level { set { if (lens is null) orb.Level = value; } }
    /// <summary>Progress or time left, 0 to 1. Null: no ring.</summary>
    public double? Share { get => orb.Ring; set { if (orb.Ring == value) return; orb.Ring = value; Behind(b => b.Ring = value); } }
    public bool Up => textDrop.Here;
    public bool NoteUp => noteDrop.Here;
    /// <summary>Nothing at all can be seen.</summary>
    public bool Dark => orbDrop.Away && textDrop.Away && noteDrop.Away;
    /// <summary>The orb listens or works, so its dots are worth every frame.</summary>
    public bool Lively => orbDrop.Here && orb.Look is not (OrbLook.Rest or OrbLook.Waiting);

    /// <summary>The parts the pointer may use, in this view's units.</summary>
    public Rect Panel => Shifted(text.Panel, Composed ? textDrop.Value : textShift.Y);
    public Rect Note => Shifted(note.Panel, Composed ? noteDrop.Value + notePlace.Value - notePlace.Target : noteShift.Y);
    private static Rect Shifted(Rect place, double by) => place.IsEmpty ? place : Rect.Offset(place, 0, by);
    /// <summary>Where on the screen anything of the overlay is drawn now, or will be in a moment.</summary>
    /// <param name="strip">This view, in pixels of the screen.</param>
    public List<Cue.Core.Box> Covers(Cue.Core.Box strip, double scale)
    {
        static Cue.Core.Box In(Rect r) => r.IsEmpty ? default : new(r.X, r.Y, r.Width, r.Height);
        // A message glides up when the text above it goes, and is then for a moment lower than its place.
        var low = Math.Max(0, notePlace.Value - notePlace.Target);
        return StageCover.Of(strip, scale, orbDrop.Away ? null : (Room / 2, Top + orb.Height / 2), hangs.Where(h => !h.Drop.Away).Select(h => new StageCover.Pane(In(h.Box.Whole) is var at && low > 0 ? at with { H = at.H + low } : at, h.Drop.Moving || low > 0)));
    }

    /// <summary>Something is dropping in or leaving.</summary>
    public bool Moving => orbDrop.Moving || textDrop.Moving || noteDrop.Moving;
    /// <summary>For the checks: where the upper edge of the orb's box is now.</summary>
    internal double OrbTop => GetTop(orb) + orbShift.Y;
    /// <summary>The stop button, or empty.</summary>
    public Rect Stop
    {
        get
        {
            if (!Up || text.Act?.StopSign is not { IsVisible: true } sign || sign.ActualWidth <= 0 || !IsAncestorOf(sign)) return Rect.Empty;
            var at = sign.TransformToAncestor(this).TransformBounds(new(0, 0, sign.ActualWidth, sign.ActualHeight));
            return Composed ? Shifted(at, textDrop.Value) : at;         // on its way it is where Windows shows it
        }
    }

    /// <summary>What of the screen the glass needs to know, in this view's units: all it covers now, will cover, or may cover next.</summary>
    public Rect Frosted
    {
        get
        {
            var foot = Under;
            if (Up) foot = Math.Max(foot, Under + Math.Max(text.Tall, 60));
            if (NoteUp) foot = Math.Max(foot, notePlace.Target + note.Tall);
            foot = Math.Max(foot, Math.Max(Up ? text.Panel.Bottom : 0, NoteUp ? note.Panel.Bottom : 0));     // where they hang, not where they are on the way
            var wide = Math.Max(400, Math.Max(text.Act?.Most ?? 0, note.Act?.Most ?? 0));
            return new(Math.Max(0, (Room - wide) / 2), 0, Math.Min(Room, wide), Math.Min(Tall, foot));
        }
    }

    /// <summary>The blurred screen, and where it lies in this view's units.</summary>
    public void Show(ImageSource? picture, Rect place)
    {
        text.Show(picture, place); note.Show(picture, place);
        orb.Show(picture, place.IsEmpty ? place : Rect.Offset(place, -GetLeft(orb), -GetTop(orb)));
    }

    private double Room => ActualWidth > 0 ? ActualWidth : double.IsNaN(Width) ? Wide + 2 * Glass.Shade : Width;
    private double Tall => ActualHeight > 0 ? ActualHeight : double.IsNaN(Height) ? 700 : Height;

    /// <summary>The width of a card that would like to be this wide.</summary>
    public double Fits(double most) => Math.Min(most, Room - 24);

    /// <summary>Puts an act under the orb. The old one fades while the glass finds its new size.</summary>
    public void Enter(Act act, OrbLook look, bool trouble = false)
    {
        var fresh = textDrop.Away;
        text.Enter(act, fresh || Calm);
        Shine(look, trouble);
        Refit(fresh || Calm, Calm);
        if (fresh) { textDrop.Up = Hidden(Under, text); textDrop.Jump(false); }
        if (Calm) { Hang(d => d.Jump(true)); Land(0, true); }
        else { Hang(d => d.Come()); Send(0, TextLate, fresh); }
        stale[0] = true;
        Lay();
        Place();
    }

    /// <summary>The act changed its own content.</summary>
    public void Renew() { stale[0] = true; Refit(Calm, Calm); Lay(); Place(); }

    public void Shine(OrbLook look, bool trouble = false)
    {
        if (orb.Look == look && orb.Trouble == trouble) return;
        (orb.Look, orb.Trouble) = (look, trouble);
        Behind(b => (b.Look, b.Trouble) = (look, trouble));
    }

    /// <summary>Raised when an act changed its size by itself, so frames are needed.</summary>
    public event Action? Moved;

    public void Leave()
    {
        textDrop.Up = Hidden(Under, text);
        if (Calm) Land(0, false); else Dismiss(0);
        // A message may still hang there. The orb over it has nothing to do any more.
        if (NoteUp) { Shine(OrbLook.Rest); Share = null; }
        Lift();
        Lay();
        Place();
    }

    /// <summary>The orb stays as long as anything hangs under it.</summary>
    private void Lift()
    {
        if (Up || NoteUp) return;
        if (Calm) Hang(d => d.Jump(false)); else Hang(d => d.Go(OrbLateOut));
    }

    /// <summary>Shows a message under the text, or in its place when there is none.</summary>
    public void Say(string title, string body, Action close, IReadOnlyList<(string Word, bool Main, Action Click)>? buttons = null)
    {
        var fresh = noteDrop.Away;
        note.Enter(new NoteAct(title, body, close, buttons), fresh || Calm);
        if (!Up) { Shine(OrbLook.Rest); Share = null; }
        noted = true;
        Refit(Calm, fresh || Calm);
        Lay();
        if (fresh) { notePlace.Jump(notePlace.Target); noteDrop.Up = Hidden(notePlace.Target, note); noteDrop.Jump(false); }
        if (Calm) { Hang(d => d.Jump(true)); Land(1, true); }
        else { Hang(d => d.Come()); Send(1, Up ? 0 : TextLate, fresh); }
        stale[1] = true;
        Place();
    }

    public void Unsay()
    {
        noteDrop.Up = Hidden(notePlace.Value, note);
        if (Calm) Land(1, false); else Dismiss(1);
        noted = false;
        Refit(Calm, Calm);
        Lift();
        Place();
    }

    /// <summary>How far up something is out of sight, with its shadow.</summary>
    private static double Hidden(double place, GlassBox box) => -(place + box.Tall + Glass.Shade);

    /// <summary>The message hangs under the text, or moves up when that goes.</summary>
    private void Lay() { notePlace.Target = Up ? Under + text.Tall + Between : Under; if (Calm || noteDrop.Away) notePlace.Jump(notePlace.Target); }

    /// <summary>The message is short and has to be seen, so a long card makes room for it: cards can be scrolled.</summary>
    private void Refit(bool textNow, bool noteNow)
    {
        var tall = Tall - Under - Glass.Shade;
        note.Fit(Room - 24, tall, noteNow);
        text.Fit(Room - 24, noted ? Math.Max(120, tall - note.Tall - Between) : tall, textNow);
    }

    /// <summary>
    /// The orb goes on by itself. While it only rests, 30 pictures a second look as good as 60 for half the work, so whoever owns
    /// this view calls it from a slow clock while nothing else moves.
    /// </summary>
    public bool Glow(double dt)
    {
        unlit = 0;
        return lens is null && orb.Step(Math.Min(dt, 0.05));          // after a hitch, go on from where it was
    }

    /// <summary>One frame. True while anything still moves; a resting orb does not count.</summary>
    public bool Step(double dt)
    {
        dt = Math.Min(dt, 0.05);
        Carry();
        var busy = orbDrop.Step(dt) | textDrop.Step(dt) | noteDrop.Step(dt);
        busy |= text.Step(dt, Calm) | note.Step(dt, Calm);
        Lay();
        busy |= notePlace.Step(dt);
        if (textDrop.Away && text.Act is not null) text.Clear();
        if (noteDrop.Away && note.Act is not null) note.Clear();
        // The orb needs no more than 60 pictures a second, whatever the monitor can.
        if (!orbDrop.Away && (unlit += dt) > 0.012) Glow(unlit);
        busy |= Lively && !Calm && lens is null;
        Place();
        return busy;
    }

    /// <summary>For pictures: everything at rest, with the orb as it would be this many seconds after it came.</summary>
    public void Settle(double seconds, double level = 0, double? sharp = null)
    {
        foreach (var d in new[] { orbDrop, textDrop, noteDrop }) d.Jump(d.Here);
        Refit(true, true);
        text.Settle(); note.Settle();
        Lay();
        notePlace.Jump(notePlace.Target);
        for (var i = 0; i < 60; i++) { text.Act?.Step(0.05, true); note.Act?.Step(0.05, true); }
        (orb.Level, orb.Sharpness) = (level, sharp);
        orb.Settle(seconds);
        Place();
    }

    private void Place()
    {
        var pixel = VisualTreeHelper.GetDpi(this).DpiScaleY is > 0 and var d ? d : 1;
        double Snap(double v) => Math.Round(v * pixel) / pixel;
        var middle = Room / 2;
        double left = Snap(middle - orb.Width / 2), top = Snap(Top);
        if (GetLeft(orb) != left) SetLeft(orb, left);
        if (GetTop(orb) != top) SetTop(orb, top);
        text.Place(middle, Under, Snap);
        note.Place(middle, notePlace.Target, Snap);
        var slide = notePlace.Value - notePlace.Target;         // the text above it grew or went
        Shift(orbShift, orbDrop.Value, orbDrop.Moving, pixel, orb);
        Shift(textShift, Composed ? 0 : textDrop.Value, !Composed && textDrop.Moving, pixel, text);
        Shift(noteShift, slide + (Composed ? 0 : noteDrop.Value), slide != 0 || !Composed && noteDrop.Moving, pixel, note);
        orb.Visibility = orbDrop.Away || lens is not null ? Visibility.Hidden : Visibility.Visible;
        text.Visibility = textDrop.Away ? Visibility.Hidden : Visibility.Visible;
        note.Visibility = noteDrop.Away ? Visibility.Hidden : Visibility.Visible;
        for (var i = 0; i < 2; i++)
        {
            var (box, drop) = hangs[i];
            // The last of the spring nobody sees. The real words come back with it, and whoever types sees them at once.
            var now = Composed && drop.Moving && !(drop.Here && Math.Abs(drop.Value) < 0.5 && Math.Abs(drop.Speed) < 15);
            box.Carried = now && Now >= until[i];
            if (carried[i] && !now) lens?.Release(i);
            carried[i] = now;
            lens?.Pane(i, drop.Away ? Rect.Empty : Shifted(box.Panel, i == 1 ? slide : 0), box.Round);
        }
    }

    /// <summary>
    /// On its way each of them is one finished picture that is moved, also by parts of a pixel: whole ones would make the slow end of
    /// the spring step along. At rest it stands on whole pixels and is drawn sharp again.
    /// </summary>
    private static void Shift(TranslateTransform by, double to, bool moving, double pixel, params UIElement[] what)
    {
        // The last half pixel nobody sees, but between two pixels text is a little soft.
        if (Math.Abs(to * pixel) < 0.5) to = 0;
        if (by.Y != to) by.Y = to;
        foreach (var e in what)
            if (moving != e.CacheMode is not null) e.CacheMode = moving ? new BitmapCache(pixel) { SnapsToDevicePixels = false } : null;
    }
}
