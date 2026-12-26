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
    private const double Top = 6, OrbSize = 60, Between = 8;
    /// <summary>The text starts under the ring that the orb may have.</summary>
    private const double Under = Top + OrbSize + 2 * Orb.Collar;
    private const double TextLate = 0.075, OrbLateOut = 0.06;

    private readonly Glass collar = new(0.7) { Opacity = 0 };
    private readonly Orb orb = new(OrbSize);
    private readonly GlassBox text = new(), note = new();
    private readonly Drop orbDrop = new(-112, 0.66, 0.255, 0.34), textDrop = new(-160, 0.70, 0.27, 0.33), noteDrop = new(-160, 0.70, 0.27, 0.33);
    private Glide notePlace = new(Under, 0.085);
    // What drops is laid out where it will hang and only shifted from there, so that on its way nothing has to be drawn again.
    private readonly TranslateTransform orbShift = new(), textShift = new(), noteShift = new();
    private double unlit;
    private bool noted;                      // a message has its place under the text
    private ImageSource? frost;
    private Rect frosted;

    public StageView()
    {
        Theme.Dress(this);
        ClipToBounds = true;                     // what hangs above the edge is not there
        Background = null;                       // nothing drawn means the pointer goes through
        foreach (var e in new UIElement[] { note, text, collar, orb }) Children.Add(e);
        orb.RenderTransform = collar.RenderTransform = orbShift;
        (text.RenderTransform, note.RenderTransform) = (textShift, noteShift);
        AutomationProperties.SetName(this, "Cue");
        SizeChanged += (_, _) => { Refit(Calm, Calm); Place(); Moved?.Invoke(); };
        text.Resized += OnResized;
        note.Resized += OnResized;
        Place();
    }

    private void OnResized() { Refit(Calm, Calm); Place(); Moved?.Invoke(); }

    /// <summary>New colours. The act has to be made again by whoever made it.</summary>
    public void Redress()
    {
        Theme.Dress(this);
        foreach (var g in new[] { text, note }) g.Redraw();
        collar.Redraw();
        orb.InvalidateVisual();
    }

    /// <summary>Things that travel or fade show at once.</summary>
    public bool Calm { get; set { field = value; orb.Calm = value; } }
    /// <summary>What is on the glass, or null.</summary>
    public Act? Act => text.Act;
    public OrbLook Look => orb.Look;
    internal Orb Orb => orb;
    internal int Pictures => orb.Pictures;
    public double Level { set => orb.Level = value; }
    /// <summary>Progress or time left, 0 to 1. Null: no ring.</summary>
    public double? Share { get => orb.Ring; set => orb.Ring = value; }
    public bool Up => textDrop.Here;
    public bool NoteUp => noteDrop.Here;
    /// <summary>Nothing at all can be seen.</summary>
    public bool Dark => orbDrop.Away && textDrop.Away && noteDrop.Away;
    /// <summary>The orb listens or works, so its dots are worth every frame.</summary>
    public bool Lively => orbDrop.Here && orb.Look is not (OrbLook.Rest or OrbLook.Waiting);

    /// <summary>The parts the pointer may use, in this view's units.</summary>
    public Rect Panel => Shifted(text.Panel, textShift);
    public Rect Note => Shifted(note.Panel, noteShift);
    private static Rect Shifted(Rect place, TranslateTransform by) => place.IsEmpty ? place : Rect.Offset(place, 0, by.Y);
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
            return sign.TransformToAncestor(this).TransformBounds(new(0, 0, sign.ActualWidth, sign.ActualHeight));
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
        (frost, frosted) = (picture, place);
        text.Show(picture, place); note.Show(picture, place); collar.Show(picture, place);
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
        if (Calm) { orbDrop.Jump(true); textDrop.Jump(true); }
        else { orbDrop.Come(); textDrop.Come(TextLate); }
        Lay();
        Place();
    }

    /// <summary>The act changed its own content.</summary>
    public void Renew() { Refit(Calm, Calm); Lay(); Place(); }

    public void Shine(OrbLook look, bool trouble = false) => (orb.Look, orb.Trouble) = (look, trouble);

    /// <summary>Raised when an act changed its size by itself, so frames are needed.</summary>
    public event Action? Moved;

    public void Leave()
    {
        textDrop.Up = Hidden(Under, text);
        if (Calm) textDrop.Jump(false); else textDrop.Go();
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
        if (Calm) orbDrop.Jump(false); else orbDrop.Go(OrbLateOut);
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
        if (Calm) { orbDrop.Jump(true); noteDrop.Jump(true); }
        else { orbDrop.Come(); noteDrop.Come(Up ? 0 : TextLate); }
        Place();
    }

    public void Unsay()
    {
        noteDrop.Up = Hidden(notePlace.Value, note);
        if (Calm) noteDrop.Jump(false); else noteDrop.Go();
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
        var moves = orb.Step(Math.Min(dt, 0.05));          // after a hitch, go on from where it was
        Collar();
        return moves;
    }

    private void Collar() { if (collar.Opacity != orb.Collared) collar.Opacity = orb.Collared; }

    /// <summary>One frame. True while anything still moves; a resting orb does not count.</summary>
    public bool Step(double dt)
    {
        dt = Math.Min(dt, 0.05);
        var busy = orbDrop.Step(dt) | textDrop.Step(dt) | noteDrop.Step(dt);
        busy |= text.Step(dt, Calm) | note.Step(dt, Calm);
        Lay();
        busy |= notePlace.Step(dt);
        if (textDrop.Away && text.Act is not null) text.Clear();
        if (noteDrop.Away && note.Act is not null) note.Clear();
        // The orb needs no more than 60 pictures a second, whatever the monitor can.
        if (!orbDrop.Away && (unlit += dt) > 0.012) Glow(unlit);
        busy |= Lively && !Calm;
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
        Collar();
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
        collar.Put(new(left, top, orb.Width, orb.Height), orb.Width / 2);
        text.Place(middle, Under, Snap);
        note.Place(middle, notePlace.Target, Snap);
        var slide = notePlace.Value - notePlace.Target;         // the text above it grew or went
        Shift(orbShift, orbDrop.Value, orbDrop.Moving, pixel, orb, collar);
        Shift(textShift, textDrop.Value, textDrop.Moving, pixel, text);
        Shift(noteShift, noteDrop.Value + slide, noteDrop.Moving || slide != 0, pixel, note);
        orb.Visibility = collar.Visibility = orbDrop.Away ? Visibility.Hidden : Visibility.Visible;
        text.Visibility = textDrop.Away ? Visibility.Hidden : Visibility.Visible;
        note.Visibility = noteDrop.Away ? Visibility.Hidden : Visibility.Visible;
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
