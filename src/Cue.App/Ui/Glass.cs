using System.Windows;
using System.Windows.Media;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// A pane of glass: the blurred screen behind it, an even tint over that, a thin line inside its edge, a dark hairline outside it, and a soft
/// shadow. No light is painted on it. Where Windows blends the glass (<see cref="Lens"/>) nothing is drawn here; else what is behind it
/// comes from a picture (<see cref="Frost"/>). Drawn, not laid out, so its place and size can change every frame.
/// </summary>
internal sealed class Glass : FrameworkElement
{
    /// <summary>Room the shadow needs on every side.</summary>
    public const double Shade = GlassShade.Room;

    // Two pictures: the shadow only changes when the glass moves, the pane also when what is behind it does.
    private readonly DrawingVisual shadow = new(), pane = new();
    private readonly double depth;
    private Rect panel, seen;
    private double round;
    private ImageSource? behind;

    /// <summary>For the checks: how often any glass was drawn anew. Moving it should not need that.</summary>
    internal static int Drawn { get; private set; }

    /// <param name="depth">How strong the shadow is: 1 for the text, less for smaller things.</param>
    public Glass(double depth = 1)
    {
        this.depth = depth;
        IsHitTestVisible = false;
        AddVisualChild(shadow); AddVisualChild(pane);
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? shadow : pane;

    /// <summary>Where the glass is, in this element's own units.</summary>
    public Rect Panel => panel;

    /// <summary>Windows blends it, in the window behind this one. Here it only catches the pointer.</summary>
    public bool Open { get; set { if (field == value) return; field = value; Redraw(); } }

    public void Put(Rect panel, double round)
    {
        if (panel == this.panel && round == this.round) return;
        (this.panel, this.round) = (panel, round);
        Redraw();
    }

    /// <summary>The blurred screen, and where it lies in this element's units. Null: plain paper.</summary>
    public void Show(ImageSource? picture, Rect place)
    {
        if (picture == behind && place == seen) return;
        (behind, seen) = (picture, place);
        Pane();
    }

    /// <summary>Other colours.</summary>
    public void Redraw() { Shadow(); Pane(); }

    private bool Nothing => panel.IsEmpty || panel.Width < 4 || panel.Height < 4;

    private Geometry Shape(double grow) => Smooth(Rect.Inflate(panel, grow, grow), round + grow);

    /// <summary>A box whose sides flow into its corners (<see cref="GlassLine"/>).</summary>
    internal static Geometry Smooth(Rect box, double corner)
    {
        Span<(double X, double Y)> points = stackalloc (double, double)[GlassLine.Points];
        var (x, y) = GlassLine.Of(box.X, box.Y, box.Width, box.Height, corner, points);
        var g = new StreamGeometry();
        using (var to = g.Open())
        {
            to.BeginFigure(new(x, y), true, true);
            for (var i = 0; i < points.Length; i += 3) to.BezierTo(new(points[i].X, points[i].Y), new(points[i + 1].X, points[i + 1].Y), new(points[i + 2].X, points[i + 2].Y), true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>
    /// Two shadows, as a thing has that floats: a wide one that says how high, and a small one close to its edge. Thin layers in place of
    /// a blur effect: the same look at a fraction of the cost. Only outside the glass, which would show them through.
    /// </summary>
    private void Shadow()
    {
        using var dc = shadow.RenderOpen();
        var now = Theme.Now;
        if (Open || Nothing || now.HighContrast) return;
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Rect.Inflate(panel, Shade + 12, Shade + 12)), Shape(-0.5));
        outside.Freeze();
        dc.PushClip(outside);
        foreach (var (soft, down, strength) in GlassShade.Layers(now.Dark)) Layers(dc, soft, down, strength * depth, soft > 5 ? 16 : 6, now.GlassShade);
        dc.Pop();
    }

    private void Layers(DrawingContext dc, double soft, double down, double strength, int layers, uint ink)
    {
        dc.PushTransform(new TranslateTransform(0, down));
        // Each layer adds what a Gaussian edge gains between its rim and the next one further in.
        double before = 0;
        for (var i = 0; i < layers; i++)
        {
            var grow = soft * (2.1 - 4.2 * i / (layers - 1));
            var whole = strength * GlassShade.Edge(grow, soft);
            var add = (whole - before) / (1 - before);
            before = whole;
            var a = (byte)Math.Round(add * 255);
            if (a == 0) continue;
            var r = Rect.Inflate(panel, Math.Max(-panel.Width / 2 + 1, grow), Math.Max(-panel.Height / 2 + 1, grow));
            var corner = Math.Max(0, Math.Min(Math.Min(r.Width, r.Height) / 2, round + grow));
            dc.DrawRoundedRectangle(Palette.Solid(Color.FromArgb(a, (byte)(ink >> 16), (byte)(ink >> 8), (byte)ink)), null, r, corner, corner);
        }
        dc.Pop();
    }

    private void Pane()
    {
        Drawn++;
        using var dc = pane.RenderOpen();
        if (Nothing) return;
        // Windows passes a click on to the app below where a clear window has nothing at all. This is next to nothing: nobody sees it, and a click on a card stays on the card.
        if (Open) { dc.DrawGeometry(Palette.Solid(Color.FromArgb(1, 0, 0, 0)), null, Shape(0)); return; }
        var now = Theme.Now;
        if (now.HighContrast)
        {
            dc.DrawGeometry(now.Ground, new Pen(now.Edge, 2), Shape(-1));
            return;
        }
        var shape = Shape(0);
        if (behind is not null && seen.Width > 0)
        {
            var blurred = new ImageBrush(behind) { ViewportUnits = BrushMappingMode.Absolute, Viewport = seen, Stretch = Stretch.Fill, TileMode = TileMode.FlipXY };
            RenderOptions.SetBitmapScalingMode(blurred, BitmapScalingMode.Linear);
            blurred.Freeze();
            dc.DrawGeometry(blurred, null, shape);
            dc.DrawGeometry(Palette.Solid(now.Glass), null, shape);
        }
        else dc.DrawGeometry(now.Paper, null, shape);
        dc.DrawGeometry(null, Line(now.GlassRim), Shape(-0.5));
        dc.DrawGeometry(null, Line(now.GlassEdge), Shape(0.5));
    }

    private static Pen Line(Brush ink) { var p = new Pen(ink, 1); p.Freeze(); return p; }
}
