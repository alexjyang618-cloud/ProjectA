using System.Windows;
using System.Windows.Media;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>
/// A piece of frosted glass: the blurred screen behind it (from <see cref="Frost"/>), milk over that, a bright line inside the
/// edge, a dark hairline outside it, and a soft shadow. Drawn, not laid out, so its place and size can change every frame.
/// </summary>
internal sealed class Glass : FrameworkElement
{
    /// <summary>Room the shadow needs on every side.</summary>
    public const double Shade = 40;
    private const int Layers = 16;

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

    public void Put(Rect panel, double round)
    {
        if (panel == this.panel && round == this.round) return;
        (this.panel, this.round) = (panel, round);
        Shadow(); Pane();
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

    private Geometry Shape(double grow)
    {
        var r = Rect.Inflate(panel, grow, grow);
        var corner = Math.Max(0, Math.Min(Math.Min(r.Width, r.Height) / 2, round + grow));
        var g = new RectangleGeometry(r, corner, corner);
        g.Freeze();
        return g;
    }

    private bool Nothing => panel.IsEmpty || panel.Width < 4 || panel.Height < 4;

    /// <summary>
    /// Thin layers in place of a blur effect: the same look at a fraction of the cost. Only outside the glass, which would show
    /// the shadow through.
    /// </summary>
    private void Shadow()
    {
        using var dc = shadow.RenderOpen();
        if (Nothing || Theme.Now.HighContrast) return;
        const double down = 9, soft = 14;
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Rect.Inflate(panel, Shade + down, Shade + down)), Shape(-0.5));
        outside.Freeze();
        dc.PushClip(outside);
        dc.PushTransform(new TranslateTransform(0, down));
        var strength = (Theme.Now.Dark ? 0.42 : 0.17) * depth;
        var ink = Theme.Now.Dark ? Colors.Black : Color.FromRgb(17, 34, 68);
        // Each layer adds what a Gaussian edge gains between its rim and the next one further in.
        double before = 0;
        for (var i = 0; i < Layers; i++)
        {
            var grow = soft * (2.1 - 4.2 * i / (Layers - 1));
            var whole = strength / (1 + Math.Exp(1.7 * grow / soft));
            var add = (whole - before) / (1 - before);
            before = whole;
            var a = (byte)Math.Round(add * 255);
            if (a > 0) dc.DrawGeometry(Palette.Solid(Color.FromArgb(a, ink.R, ink.G, ink.B)), null, Shape(grow));
        }
    }

    private void Pane()
    {
        Drawn++;
        using var dc = pane.RenderOpen();
        if (Nothing) return;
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
            dc.DrawGeometry(now.Glass, null, shape);
        }
        else dc.DrawGeometry(now.Paper, null, shape);
        dc.DrawGeometry(null, Line(now.GlassRim), Shape(-0.5));
        dc.DrawGeometry(null, Line(now.GlassEdge), Shape(0.5));
    }

    private static Pen Line(Brush ink) { var p = new Pen(ink, 1); p.Freeze(); return p; }
}
