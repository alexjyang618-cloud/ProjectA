using System.Windows;
using System.Windows.Media;

namespace Cue.App.Ui;

/// <summary>
/// The panel itself: a dark slab with round shoulders and an almost square foot, a hairline that keeps it apart from black
/// windows, and a soft shadow that keeps it apart from white ones. Drawn, not laid out, so its size can change every frame.
/// </summary>
internal sealed class Backdrop : FrameworkElement
{
    /// <summary>Room the shadow needs around the panel.</summary>
    public const double Shade = 30;
    private static readonly SolidColorBrush Shadow = Palette.Solid(Color.FromArgb(5, 0, 0, 0));
    private static readonly Pen Edge = Line();
    private Rect panel;
    private StreamGeometry? shape;

    public Backdrop() => IsHitTestVisible = false;

    /// <summary>Where the panel is, in this element's own units.</summary>
    public Rect Panel
    {
        get => panel;
        set { if (value == panel) return; panel = value; shape = null; InvalidateVisual(); }
    }

    private static Pen Line()
    {
        var b = new LinearGradientBrush(Color.FromArgb(0x5C, 0x9F, 0xB0, 0xD0), Color.FromArgb(0x66, 0xFF, 0xBE, 0x86), 90);
        b.GradientStops.Insert(1, new(Color.FromArgb(0x30, 0x9F, 0xB0, 0xD0), 0.6));
        b.Freeze();
        var p = new Pen(b, 1);
        p.Freeze();
        return p;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (panel.Width < 8 || panel.Height < 8) return;
        var now = Theme.Now;
        if (now.HighContrast)
        {
            dc.DrawRectangle(now.Blackout, new Pen(now.Edge, 2), Rect.Inflate(panel, -1, -1));
            return;
        }
        // Many thin layers instead of a blur effect: the same look at a fraction of the cost.
        // Hollow, because the panel covers their middle, and the lamps make that part be drawn again every frame.
        var hole = new RectangleGeometry(Rect.Inflate(panel, -8, -8), 10, 10);
        for (var k = 14; k >= 1; k--)
        {
            var spread = (Shade - 4) * Math.Pow(k / 14.0, 1.7);
            var r = panel;
            r.Inflate(spread, spread);
            r.Offset(0, 5);
            dc.DrawGeometry(Shadow, null, Ring(new(r, 14 + spread, 14 + spread), hole));
        }
        dc.DrawGeometry(now.Blackout, null, shape ??= Slab(panel, 18, 8));
        dc.DrawGeometry(null, Edge, Slab(Rect.Inflate(panel, -0.5, -0.5), 17.5, 7.5));
    }

    private static GeometryGroup Ring(RectangleGeometry outside, RectangleGeometry inside)
    {
        var g = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { outside, inside } };
        g.Freeze();
        return g;
    }

    /// <summary>A rectangle with one radius at the top and another at the bottom.</summary>
    public static StreamGeometry Slab(Rect r, double top, double foot)
    {
        top = Math.Min(top, r.Height / 2); foot = Math.Min(foot, r.Height / 2);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            Size t = new(top, top), f = new(foot, foot);
            c.BeginFigure(new(r.Left + top, r.Top), true, true);
            c.LineTo(new(r.Right - top, r.Top), true, false);
            c.ArcTo(new(r.Right, r.Top + top), t, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new(r.Right, r.Bottom - foot), true, false);
            c.ArcTo(new(r.Right - foot, r.Bottom), f, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new(r.Left + foot, r.Bottom), true, false);
            c.ArcTo(new(r.Left, r.Bottom - foot), f, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new(r.Left, r.Top + top), true, false);
            c.ArcTo(new(r.Left + top, r.Top), t, 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
