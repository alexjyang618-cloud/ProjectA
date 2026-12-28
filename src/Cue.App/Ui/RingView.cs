using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cue.Core;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The line around what the owner should click, and the words beside it on a pill of glass, as a picture: it knows nothing of windows and
/// monitors (<see cref="Ring"/> does). The line is soft blue and follows the shape of the thing where that is known; else it is a rounded box.
/// Sizes are in units.
/// </summary>
internal sealed class RingView : Canvas
{
    /// <summary>The widest the words get, on their glass.</summary>
    public const double Wide = 320;
    private const double Away = 14, Slide = 10, Late = 0.075;
    /// <summary>In seconds: the line goes once round, and one line takes the place of another.</summary>
    private const double Round = 0.4, Swap = 0.2;

    /// <summary>One line. It is drawn from its own corner and then only moved.</summary>
    private sealed class Layer
    {
        public readonly DrawingVisual Visual = new();
        public Outline? Line;
        /// <summary>What it was made from: a found shape, or null for the rounded box.</summary>
        public Outline? Of;
        /// <summary>What it lies on. Null: not known, so it is taken from Windows' mode.</summary>
        public bool? Dark;
        /// <summary>It is cut off at the edge of the screen.</summary>
        public bool Cut;
        public double Drawn = -1;
    }

    private Layer front = new(), back = new();
    private readonly Glass glass = new(0.7);
    private readonly TextBlock words = new()
    {
        FontFamily = Theme.Text, FontSize = 14, FontWeight = FontWeights.Medium, LineHeight = 20, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 60,
    };
    private readonly Canvas pill = new() { Opacity = 0 };
    private readonly TranslateTransform slide = new();
    // The line is there at once and draws itself, so its spring only counts on the way out. The words come after it, as the orb's text does.
    private readonly Drop close = new(-Away, 0.70, 0.24, 0.20), out_ = new(-Slide, 0.70, 0.24, 0.16);
    private double round = 1, swap = 1;      // how far the line is on its way round, and how far the new one has taken over
    private Rect at;
    private double corner, thick = 2.5, rim = 1;
    private (int X, int Y) side = (0, 1);

    public RingView()
    {
        Theme.Dress(this);
        IsHitTestVisible = false;
        Background = null;
        AddVisualChild(back.Visual); AddVisualChild(front.Visual);
        pill.RenderTransform = slide;
        pill.Children.Add(glass);
        pill.Children.Add(words);
        Children.Add(pill);
    }

    // The ring lies under the words: where they stand in it, they can be read.
    protected override int VisualChildrenCount => base.VisualChildrenCount + 2;
    protected override Visual GetVisualChild(int index) => index switch { 0 => back.Visual, 1 => front.Visual, _ => base.GetVisualChild(index - 2) };

    public bool Up => close.Here;
    /// <summary>Nothing of it can be seen.</summary>
    public bool Dark => close.Away && out_.Away;
    public bool Moving => close.Moving || out_.Moving || Up && (round < 1 || swap < 1);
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

    /// <summary>Hangs both up. The ring is given by its outer edge, and is a rounded box as long as <see cref="Trace"/> knows nothing better.</summary>
    /// <param name="pixel">Pixels to a unit: lines are whole pixels thick.</param>
    public void Put(Rect ring, double corner, Rect words, (int X, int Y) side, double pixel)
    {
        double Whole(double units) => Math.Max(1, Math.Round(units * pixel, MidpointRounding.AwayFromZero)) / pixel;
        if ((Whole(2.5), Whole(1)) is var lines && lines != (thick, rim)) ((thick, rim), front.Drawn, back.Drawn) = (lines, -1, -1);
        (at, this.corner, this.side) = (ring, corner, side);
        glass.Put(words, Math.Min(18, words.Height / 2));
        SetLeft(this.words, words.X + 16);
        SetTop(this.words, words.Y + 8);
        if (front.Of is null) Plain(front);
        Draw();
    }

    /// <summary>The shape that was found, to be called after <see cref="Put"/>. Null: the rounded box.</summary>
    /// <param name="unit">Units to one of its own.</param>
    /// <param name="corner">Where the top left corner of the control is.</param>
    /// <param name="screen">The line stays in here.</param>
    /// <param name="dark">What it lies on is dark. Null: not known.</param>
    public void Trace(Outline? shape, double unit, Point corner, Rect screen, bool? dark, bool calm)
    {
        if (shape != front.Of || dark != front.Dark)
        {
            // The new line fades in over the old one, which goes. Nothing jumps, and there is never none.
            if (Up && !calm && round > 0)
            {
                (front, back) = (back, front);
                swap = 0;
            }
            else swap = 1;
            (front.Of, front.Line, front.Drawn, front.Cut) = (shape, null, -1, false);
        }
        if (front.Dark != dark) (front.Dark, front.Drawn) = (dark, -1);
        if (shape is null) Plain(front);
        else
        {
            var edge = thick / 2 + rim;
            var place = shape.Bounds;
            var free = new Box((screen.X + edge - corner.X) / unit, (screen.Y + edge - corner.Y) / unit, Math.Max(1, (screen.Width - 2 * edge) / unit), Math.Max(1, (screen.Height - 2 * edge) / unit));
            var whole = place.X >= free.X && place.Y >= free.Y && place.Right <= free.Right && place.Bottom <= free.Bottom;
            // Only at the edge of the screen its form depends on where it is.
            if (front.Line is null || !whole || front.Cut) (front.Line, front.Drawn, front.Cut) = ((whole ? shape : shape.Within(free)).To(unit), -1, !whole);
            front.Visual.Offset = new(corner.X, corner.Y);
        }
        Draw();
    }

    /// <summary>The rounded box. The middle of its line, from the outer edge in.</summary>
    private void Plain(Layer layer)
    {
        if (at.IsEmpty || at.Width <= 0) return;
        var inset = thick / 2 + rim;
        var box = new Box(inset, inset, Math.Max(1, at.Width - 2 * inset), Math.Max(1, at.Height - 2 * inset));
        var line = Outline.Rounded(box, corner - inset);
        if (layer.Line is null || layer.Line.Bounds != line.Bounds || layer.Line.Points.Count != line.Points.Count) (layer.Line, layer.Drawn) = (line, -1);
        layer.Visual.Offset = new(at.X, at.Y);
    }

    /// <summary>What Windows blends behind the words. Null: the glass is drawn here.</summary>
    public Lens? Lens { get; set { field = value; glass.Open = value is not null && See; Draw(); } }
    /// <summary>Whether glass may be see-through at all.</summary>
    public bool See { get; set { field = value; glass.Open = value && Lens is not null; } } = true;

    /// <summary>The blurred screen behind the words, and where it lies in this view's units.</summary>
    public void Show(ImageSource? picture, Rect place) => glass.Show(picture, place);

    public void Come(bool calm)
    {
        close.Jump(true);
        (round, swap) = (calm ? 1 : 0, 1);
        if (calm) out_.Jump(true); else out_.Come(Late);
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
        // On its way out the line stays as far as it came.
        if (Up && round < 1) (round, busy) = (Math.Min(1, round + dt / Round), true);
        if (swap < 1) (swap, busy) = (Math.Min(1, swap + dt / Swap), true);
        Draw();
        return busy;
    }

    /// <summary>Other colours.</summary>
    public void Redress() { Theme.Dress(this); words.Foreground = Theme.Now.Ink; glass.Redraw(); front.Drawn = back.Drawn = -1; Draw(); }

    private static double There(double value, double from) => Math.Clamp(1 - value / from, 0, 1);

    private void Draw()
    {
        pill.Opacity = There(out_.Value, -Slide);
        // It comes out from behind the ring. In the ring there is nothing to come from.
        (slide.X, slide.Y) = side == (0, 0) ? (0, -out_.Value) : (out_.Value * side.X, out_.Value * side.Y);
        Lens?.Pane(0, pill.Opacity <= 0 || out_.Away ? Rect.Empty : Rect.Offset(glass.Panel, slide.X, slide.Y), Math.Min(18, glass.Panel.Height / 2), pill.Opacity);
        var there = There(close.Value, -Away);
        front.Visual.Opacity = there * Soft(swap);
        back.Visual.Opacity = there * (1 - Soft(swap));
        Paint(front);
        if (swap < 1) Paint(back);
    }

    /// <summary>Begins and ends gently.</summary>
    private static double Soft(double t) => t * t * (3 - 2 * t);

    /// <summary>Around the line, in units further out, and how much of it can be seen there: the light that it gives off.</summary>
    private static readonly (double Out, double Strength)[] Light = [(10, 0.02), (8.5, 0.025), (7, 0.03), (5.5, 0.035), (4, 0.04), (2.5, 0.05), (1, 0.06)];

    private void Paint(Layer layer)
    {
        var share = Soft(round);
        if (layer.Line is not { } line || layer.Drawn == share) return;
        layer.Drawn = share;
        using var dc = layer.Visual.RenderOpen();
        if (share <= 0) return;
        var now = Theme.Now;
        var on = Theme.On(layer.Dark);
        var way = Way(line.Part(share), share >= 1);
        if (!now.HighContrast)
        {
            // Light only falls outwards. What is shown keeps its own colours.
            var inside = Way(line.Points, true);
            var b = line.Bounds;
            var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new(b.X - 20, b.Y - 20, b.W + 40, b.H + 40)), inside);
            outside.Freeze();
            dc.PushClip(outside);
            foreach (var (far, strength) in Light) dc.DrawGeometry(null, Line(Faint(on.Accent, strength), thick + 2 * far), way);
            dc.Pop();
        }
        // A hairline of paper on either side. On paper it is not seen, and on a blue button or a photo it sets the line apart.
        dc.DrawGeometry(null, Line(now.HighContrast ? now.Paper : Faint(on.Paper, 0.8), thick + 2 * rim), way);
        dc.DrawGeometry(null, Line(now.HighContrast ? now.Ink : on.Accent, thick), way);
    }

    private static StreamGeometry Way(IReadOnlyList<(double X, double Y)> points, bool closed)
    {
        var g = new StreamGeometry();
        using (var to = g.Open())
            if (points.Count > 1)
            {
                to.BeginFigure(new(points[0].X, points[0].Y), closed, closed);
                to.PolyLineTo([.. points.Skip(1).Select(p => new Point(p.X, p.Y))], true, true);
            }
        g.Freeze();
        return g;
    }

    private static SolidColorBrush Faint(SolidColorBrush of, double strength) { var c = of.Color; return Palette.Solid(Color.FromArgb((byte)Math.Round(255 * strength), c.R, c.G, c.B)); }

    private static Pen Line(Brush ink, double thick)
    {
        var p = new Pen(ink, thick) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return p;
    }
}
