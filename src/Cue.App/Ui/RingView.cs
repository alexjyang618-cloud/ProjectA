using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cue.Core;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The ring around what the owner should click, and the words beside it on a pill of glass, as a picture: it knows nothing of windows and
/// monitors (<see cref="Ring"/> does). Sizes are in units.
/// </summary>
internal sealed class RingView : Canvas
{
    /// <summary>The widest the words get, on their glass.</summary>
    public const double Wide = 320;
    private const double Grow = 14, Slide = 10, Late = 0.075;

    private readonly DrawingVisual ring = new();
    private readonly Glass glass = new(0.7);
    private readonly TextBlock words = new()
    {
        FontFamily = Theme.Text, FontSize = 14, FontWeight = FontWeights.Medium, LineHeight = 20, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 60,
    };
    private readonly Canvas pill = new() { Opacity = 0 };
    private readonly TranslateTransform slide = new();
    // The same springs as the orb and its text: the ring draws in a little too tight and lets go, and the words come after it.
    private readonly Drop close = new(-Grow, 0.70, 0.24, 0.20), out_ = new(-Slide, 0.70, 0.24, 0.16);
    private Rect at;
    private double corner, thick = 2.5, rim = 1, drawn = double.NaN;
    private (int X, int Y) side = (0, 1);

    public RingView()
    {
        Theme.Dress(this);
        IsHitTestVisible = false;
        Background = null;
        AddVisualChild(ring);
        pill.RenderTransform = slide;
        pill.Children.Add(glass);
        pill.Children.Add(words);
        Children.Add(pill);
    }

    // The ring lies under the words: where they stand in it, they can be read.
    protected override int VisualChildrenCount => base.VisualChildrenCount + 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? ring : base.GetVisualChild(index - 1);

    public bool Up => close.Here;
    /// <summary>Nothing of it can be seen.</summary>
    public bool Dark => close.Away && out_.Away;
    public bool Moving => close.Moving || out_.Moving;
    /// <summary>Where the words stand, in this view's units.</summary>
    public Rect Words => glass.Panel;

    /// <summary>The size of the words on their glass.</summary>
    public Size Say(string caption)
    {
        words.Text = caption;
        words.Foreground = Theme.Now.Ink;
        words.Width = double.NaN;
        words.Measure(new(Wide - 32, double.PositiveInfinity));
        words.Width = Math.Ceiling(words.DesiredSize.Width) + 1;
        words.Measure(new(words.Width, double.PositiveInfinity));
        Parts.Announce(words);
        return new(words.Width + 32, words.DesiredSize.Height + 16);
    }

    /// <summary>Hangs both up. The ring is given by its outer edge.</summary>
    /// <param name="pixel">Pixels to a unit: lines are whole pixels thick.</param>
    public void Put(Rect ring, double corner, Rect words, (int X, int Y) side, double pixel)
    {
        double Whole(double units) => Math.Max(1, Math.Round(units * pixel, MidpointRounding.AwayFromZero)) / pixel;
        (thick, rim) = (Whole(2.5), Whole(1));
        if (ring != at || corner != this.corner) (at, this.corner, drawn) = (ring, corner, double.NaN);
        this.side = side;
        glass.Put(words, Math.Min(18, words.Height / 2));
        SetLeft(this.words, words.X + 16);
        SetTop(this.words, words.Y + 8);
        Draw();
    }

    /// <summary>The blurred screen behind the words, and where it lies in this view's units.</summary>
    public void Show(ImageSource? picture, Rect place) => glass.Show(picture, place);

    public void Come(bool calm)
    {
        if (calm) { close.Jump(true); out_.Jump(true); } else { close.Come(); out_.Come(Late); }
        Draw();
    }

    public void Go(bool calm)
    {
        if (calm) { close.Jump(false); out_.Jump(false); } else { close.Go(); out_.Go(); }
        Draw();
    }

    /// <summary>One frame. True while it comes or goes.</summary>
    public bool Step(double dt)
    {
        dt = Math.Min(dt, 0.05);
        var busy = close.Step(dt) | out_.Step(dt);
        Draw();
        return busy;
    }

    /// <summary>Other colours.</summary>
    public void Redress() { Theme.Dress(this); words.Foreground = Theme.Now.Ink; glass.Redraw(); drawn = double.NaN; Draw(); }

    private static double There(double value, double from) => Math.Clamp(1 - value / from, 0, 1);

    private void Draw()
    {
        pill.Opacity = There(out_.Value, -Slide);
        // It comes out from behind the ring. In the ring there is nothing to come from.
        (slide.X, slide.Y) = side == (0, 0) ? (0, -out_.Value) : (out_.Value * side.X, out_.Value * side.Y);
        ring.Opacity = There(close.Value, -Grow);
        if (close.Value == drawn || at.IsEmpty || at.Width <= 0) return;
        drawn = close.Value;
        using var dc = ring.RenderOpen();
        var now = Theme.Now;
        // One line of ink with a light one on either side, so that it is seen on any app. The middle of the line, from the outer edge in.
        var whole = thick + 2 * rim;
        var r = Rect.Inflate(at, -close.Value - whole / 2, -close.Value - whole / 2);
        var round = Math.Max(0, Math.Min(corner - close.Value - whole / 2, Math.Min(r.Width, r.Height) / 2));
        dc.DrawRoundedRectangle(null, Line(now.Paper, whole), r, round, round);
        dc.DrawRoundedRectangle(null, Line(now.Ink, thick), r, round, round);
    }

    private static Pen Line(Brush ink, double thick) { var p = new Pen(ink, thick); p.Freeze(); return p; }
}
