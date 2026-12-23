using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>
/// The stage as a picture: panel, lamps, the act on it and a toast above. It knows nothing of windows, monitors or time
/// limits (Stage does), so a test can draw any state of it. Sizes are in WPF units (1/96 inch at the monitor's scale).
/// </summary>
internal sealed class StageView : Canvas
{
    // A whole number of lamps between the margins: the first and the last one stand right at the edges of the text.
    public const double Narrow = 556, Wide = 724, Gap = 20;
    private const double Side = 24, Head = 19, Lip = 36, Rise = 10;

    private readonly Canvas stage = new() { Opacity = 0 };
    private readonly Backdrop panel = new();
    private readonly Canvas boards = new();
    private readonly RectangleGeometry curtain = new();
    private readonly Footlights lamps = new((int)((Wide - 2 * Side) / Footlights.Pitch) + 1);
    private readonly Canvas note = new() { Opacity = 0 };
    private readonly Backdrop notePanel = new();
    private FrameworkElement? noteWords;

    private readonly List<Layer> leaving = [];
    private Layer? front;
    private Glide width = new(Narrow, 0.085), height = new(60, 0.085), here = new(0, 0.05), noteHere = new(0, 0.06), noteLift = new(0, 0.085);
    private double noteHeight, unlit;

    /// <summary>An act and how visible it is.</summary>
    private sealed class Layer(Act act)
    {
        public Act Act { get; } = act;
        public double Seen { get; set; }
        public TranslateTransform Shift { get; } = new();
    }

    public StageView()
    {
        Theme.Dress(this);
        ClipToBounds = false;
        Background = null;                       // nothing drawn means the pointer goes through
        boards.Clip = curtain;
        stage.Children.Add(panel);
        stage.Children.Add(boards);
        stage.Children.Add(lamps);               // light lies in front of what it falls on
        note.Children.Add(notePanel);
        Children.Add(note);
        Children.Add(stage);
        AutomationProperties.SetName(this, "Cue");
        SizeChanged += (_, _) => { Refit(); Place(); };
    }

    /// <summary>New colours (high contrast came or went). The act has to be made again by whoever made it.</summary>
    public void Redress()
    {
        Theme.Dress(this);
        foreach (var e in new UIElement[] { panel, notePanel, lamps }) e.InvalidateVisual();
    }

    /// <summary>Things that travel or fade show at once.</summary>
    public bool Calm { get; set; }
    /// <summary>What is on the stage, or null.</summary>
    public Act? Act => front?.Act;
    public Lamps Lamp => lamps.Mode;
    internal int Pictures => lamps.Pictures;
    public double Level { set => lamps.Level = value; }
    /// <summary>Progress, or time left.</summary>
    public double Share { set => lamps.Share = value; }
    public bool Up => here.Target > 0;
    public bool NoteUp => noteHere.Target > 0;
    /// <summary>Nothing at all can be seen.</summary>
    public bool Dark => here.Value <= 0 && here.Target <= 0 && noteHere.Value <= 0 && noteHere.Target <= 0;

    /// <summary>The parts the pointer may use, in this view's units.</summary>
    public Rect Panel => panel.Panel;
    public Rect Note => notePanel.Panel;

    private double Room => ActualWidth > 0 ? ActualWidth : double.IsNaN(Width) ? Wide : Width;
    private double Tall => ActualHeight > 0 ? ActualHeight : double.IsNaN(Height) ? 700 : Height;

    /// <summary>How wide an act of this kind may be here, without the panel's own margins.</summary>
    public double Fits(bool wide) => Math.Min(wide ? Wide : Narrow, Room - 2 * Backdrop.Shade) - 2 * Side;

    /// <summary>Puts an act on the stage. The old one fades while the panel finds its new size.</summary>
    public void Enter(Act act, Lamps light)
    {
        lamps.Mode = light;
        if (front is { } old) leaving.Add(old);
        front = new(act);
        act.RenderTransform = front.Shift;
        act.Opacity = 0;
        boards.Children.Add(act);
        act.SizeChanged += (_, _) => { if (front?.Act == act) { Refit(); Place(); Moved?.Invoke(); } };
        Refit();
        if (here.Value <= 0) { width.Jump(width.Target); height.Jump(height.Target); }
        here.Target = 1;
        // A first act is there with the first frame; only a change of act takes time.
        if (leaving.Count == 0 || Calm) { front.Seen = 1; act.Opacity = 1; }
        if (Calm) { width.Jump(width.Target); height.Jump(height.Target); here.Jump(1); Sweep(); }
        else if (here.Value < 0.35) here.Value = 0.35;
        Place();
    }

    /// <summary>The act changed its own content or light.</summary>
    public void Light(Lamps light) => lamps.Mode = light;

    /// <summary>Raised when the act changed its size by itself, so frames are needed.</summary>
    public event Action? Moved;

    public void Leave()
    {
        here.Target = 0;
        if (Calm) here.Jump(0);
        Place();
    }

    /// <summary>Shows a toast above the stage, or where the stage would be.</summary>
    public void Say(string title, string text, Action close)
    {
        if (noteWords is not null) note.Children.Remove(noteWords);
        const double wide = 400;
        var lamp = new Ellipse { Width = 7, Height = 7, Fill = Theme.Now.Amber, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 7, 12, 0) };
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = title, FontFamily = Theme.Text, FontSize = 14.5, FontWeight = FontWeights.SemiBold, LineHeight = 20, Foreground = Theme.Now.Limelight, TextWrapping = TextWrapping.Wrap });
        if (text.Length > 0) words.Children.Add(new TextBlock { Text = text, FontFamily = Theme.Text, FontSize = 13.5, LineHeight = 19.5, Foreground = Theme.Now.Dimmer, TextWrapping = TextWrapping.Wrap, MaxHeight = 6 * 19.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 1, 0, 0) });
        var button = new Button { Style = Theme.Style("Cue.Quiet"), Content = Signs.Draw(Signs.Close, 14, Theme.Now.Dimmer), Padding = new(6), Focusable = false, VerticalAlignment = VerticalAlignment.Top, Margin = new(8, -4, -8, 0) };
        AutomationProperties.SetName(button, "Close");
        button.Click += (_, _) => close();
        var row = new DockPanel { Width = Math.Min(wide, Room - 2 * Backdrop.Shade) - 40 };
        DockPanel.SetDock(lamp, Dock.Left); DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(lamp); row.Children.Add(button); row.Children.Add(words);
        AutomationProperties.SetName(row, title + ". " + text);
        AutomationProperties.SetLiveSetting(row, AutomationLiveSetting.Assertive);
        noteWords = row;
        note.Children.Add(row);
        row.Measure(new(row.Width, double.PositiveInfinity));
        noteHeight = row.DesiredSize.Height + 27;
        noteHere.Target = 1;
        if (Calm) noteHere.Jump(1); else noteHere.Value = Math.Max(noteHere.Value, 0.2);
        noteLift.Jump(NoteLift);
        Place();
    }

    public void Unsay()
    {
        noteHere.Target = 0;
        if (Calm) noteHere.Jump(0);
        Place();
    }

    private double NoteLift => Up ? height.Target + 12 : 0;

    /// <summary>Finds the size the act wants.</summary>
    private void Refit()
    {
        if (front is null) return;
        var act = front.Act;
        var inner = Fits(act.Wide);
        act.Width = inner;
        act.MaxHeight = Math.Max(120, Tall - Gap - Backdrop.Shade - Head - Lip);
        act.Measure(new(inner, double.PositiveInfinity));
        width.Target = inner + 2 * Side;
        height.Target = Math.Ceiling(act.DesiredSize.Height) + Head + Lip;
        if (Calm) { width.Jump(width.Target); height.Jump(height.Target); }
    }

    /// <summary>
    /// The lamps go on. Soft light looks the same with 30 pictures a second as with 60, for half the work, so whoever owns
    /// this view calls it from a slow clock while nothing else moves.
    /// </summary>
    public void Glow(double dt)
    {
        lamps.Calm = Calm;
        lamps.Step(Math.Min(dt, 0.05));          // after a hitch, go on from where it was
        unlit = 0;
    }

    /// <summary>One frame. True while anything still moves; the lamps do not count.</summary>
    public bool Step(double dt)
    {
        dt = Math.Min(dt, 0.05);                 // after a hitch, go on from where it was
        var busy = here.Step(dt, 0.004) | width.Step(dt) | height.Step(dt) | noteHere.Step(dt, 0.004);
        noteLift.Target = NoteLift;
        busy |= noteLift.Step(dt);
        if (front is { Seen: < 1 } f)
        {
            // The old act goes first, then the new one comes: two texts on top of each other cannot be read.
            var waits = leaving.Count > 0 && leaving[^1].Seen > 0.45;
            if (!waits) { f.Seen = Math.Min(1, f.Seen + dt / 0.14); f.Act.Opacity = Ease.Out(f.Seen); }
            busy = true;
        }
        if (front is { } playing) busy |= playing.Act.Step(dt, Calm);
        for (var i = leaving.Count - 1; i >= 0; i--)
        {
            var old = leaving[i];
            old.Seen = Math.Max(0, Math.Min(1, old.Seen) - dt / 0.08);
            old.Act.Opacity = old.Seen;
            busy = true;
            if (old.Seen > 0) continue;
            boards.Children.Remove(old.Act);
            leaving.RemoveAt(i);
        }
        if (here.Value <= 0 && here.Target <= 0) { Sweep(); if (front is { } gone) { boards.Children.Remove(gone.Act); front = null; } lamps.Mode = Lamps.Off; lamps.Settle(0); }
        else if ((unlit += dt) > 0.03) Glow(unlit);
        if (noteHere.Value <= 0 && noteHere.Target <= 0 && noteWords is not null) { note.Children.Remove(noteWords); noteWords = null; }
        Place();
        return busy;
    }

    private void Sweep()
    {
        foreach (var old in leaving) boards.Children.Remove(old.Act);
        leaving.Clear();
    }

    /// <summary>For pictures: everything at rest, with the lamps as they would be at this moment.</summary>
    public void Settle(double time, IReadOnlyList<double>? voice = null)
    {
        width.Jump(width.Target); height.Jump(height.Target); here.Jump(here.Target); noteHere.Jump(noteHere.Target); noteLift.Jump(NoteLift);
        Sweep();
        if (front is { } f) { f.Seen = 1; f.Act.Opacity = 1; }
        if (voice is not null) lamps.Hear(voice);
        lamps.Calm = Calm;
        lamps.Span = Row(width.Value);
        lamps.Settle(time);
        Place();
    }

    /// <summary>The lamps run as wide as the text above them.</summary>
    private static double Row(double panelWidth) => panelWidth - 2 * Side + 2;

    private void Place()
    {
        double room = Room, foot = Tall - Gap;
        var pixel = VisualTreeHelper.GetDpi(this).DpiScaleY is > 0 and var d ? d : 1;
        double Snap(double v) => Math.Round(v * pixel) / pixel;

        double w = Snap(width.Value), h = Snap(height.Value), left = Snap((room - w) / 2);
        var top = foot - h + Snap((1 - here.Value) * Rise);
        panel.Panel = new(left, top, w, h);
        curtain.Rect = new(left + 4, top + 1, Math.Max(0, w - 8), Math.Max(0, h - Lip + 16));
        stage.Opacity = here.Value;
        stage.Visibility = here.Value > 0 || here.Target > 0 ? Visibility.Visible : Visibility.Hidden;
        lamps.Span = Row(w);
        SetLeft(lamps, Snap((room - lamps.Width) / 2));
        SetTop(lamps, top + h - lamps.Height - 7);
        foreach (var layer in front is { } f ? leaving.Append(f) : leaving)
        {
            layer.Shift.X = Snap((room - layer.Act.Width) / 2);
            // What grows upwards stands on its foot, so the line that matters stays where the eye is.
            layer.Shift.Y = layer.Act.Grounded ? top + h - Lip - layer.Act.DesiredSize.Height : top + Head;
        }

        note.Opacity = noteHere.Value;
        note.Visibility = noteHere.Value > 0 || noteHere.Target > 0 ? Visibility.Visible : Visibility.Hidden;
        if (noteWords is { } words)
        {
            var nw = words.Width + 40;
            var nt = foot - Snap(noteLift.Value) - noteHeight + Snap((1 - noteHere.Value) * Rise);
            notePanel.Panel = new(Snap((room - nw) / 2), nt, nw, Math.Ceiling(noteHeight));
            SetLeft(words, notePanel.Panel.Left + 20);
            SetTop(words, nt + 13);
        }
        else notePanel.Panel = default;
    }
}
