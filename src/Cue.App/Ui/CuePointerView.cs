using System.Windows;
using System.Windows.Media;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// Cue's own pointer as a picture, with its tip in the middle of the view: a small triangle in Cue's blue with a light edge and a soft
/// light of its own colour. It is drawn once for a scale and a set of colours, and then only turned, sized and faded. The ripple at a click
/// is drawn anew in each frame. It knows nothing of windows and monitors (<see cref="CuePointer"/> does).
/// </summary>
internal sealed class CuePointerView : FrameworkElement
{
    private readonly DrawingVisual body = new(), ripple = new();
    private readonly ScaleTransform size = new();
    private readonly RotateTransform turn = new();
    private readonly TranslateTransform place = new();
    private readonly VisualCollection all;
    private double drawn = double.NaN;      // the scale it was drawn for
    private bool rippled, ring;
    private bool? ground;

    public CuePointerView()
    {
        // The children first: WPF asks for them as soon as a property of the view is set, which is inside this constructor.
        all = new(this) { ripple, body };
        IsHitTestVisible = false;
        // Sized and turned around the tip.
        body.Transform = new TransformGroup { Children = { size, turn, place } };
    }

    // WPF may ask before the constructor has come to its first line.
    protected override int VisualChildrenCount => all?.Count ?? 0;
    protected override Visual GetVisualChild(int index) => all[index];

    /// <summary>Other colours.</summary>
    public void Redress() => drawn = double.NaN;

    /// <summary>At a ring it has the blue of that ring. Elsewhere the ground is not known, and the strong blue with its white edge is seen on any.</summary>
    public void Wear(bool ring, bool? ground)
    {
        if (ring == this.ring && ground == this.ground) return;
        (this.ring, this.ground, drawn) = (ring, ground, double.NaN);
    }

    private SolidColorBrush Blue => Theme.Now.HighContrast ? Theme.Now.Ink : ring ? Theme.On(ground).Accent : Palette.Light.Accent;

    /// <param name="tip">The place of the tip on the screen, in pixels: the middle of this view.</param>
    /// <param name="middle">That middle, in this view's units.</param>
    /// <param name="pixel">Pixels to a unit of this view. WPF hears of another monitor a moment later than Cue.</param>
    public void Put(PointerPose pose, (double X, double Y) tip, double middle, double pixel)
    {
        var unit = pose.Scale / pixel;
        if (drawn != pose.Scale) { drawn = pose.Scale; Draw(pose.Scale); }
        size.ScaleX = size.ScaleY = unit * pose.Size;
        turn.Angle = pose.Heading;
        place.X = place.Y = middle;
        body.Opacity = pose.Share;
        if (pose.Ripple is not { } far) { if (rippled) ripple.RenderOpen().Close(); rippled = false; return; }
        rippled = true;
        using var dc = ripple.RenderOpen();
        var at = new Point(middle + (pose.ClickX - tip.X) / pixel, middle + (pose.ClickY - tip.Y) / pixel);
        double wide = (4 + 13 * Ease.Out(far)) * unit, left = (1 - far) * pose.Share;
        dc.PushOpacity(left);
        dc.DrawEllipse(null, Line(Theme.Now.HighContrast ? Theme.Now.Paper : Brushes.White, 4 * unit), at, wide, wide);
        dc.DrawEllipse(null, Line(Blue, 2 * unit), at, wide, wide);
        dc.Pop();
    }

    /// <summary>In units, pointing to the right with its tip at 0, 0.</summary>
    private void Draw(double scale)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            static Point P((double X, double Y) p) => new(p.X, p.Y);
            var corners = PointerSpot.Shape;
            g.BeginFigure(P(corners[^1].To), true, true);
            foreach (var c in corners) { g.LineTo(P(c.From), true, true); g.QuadraticBezierTo(P(c.Bend), P(c.To), true, true); }
        }
        shape.Freeze();
        using var dc = body.RenderOpen();
        var now = Theme.Now;
        // The edge is whole pixels wide, and half of its line lies under the triangle.
        var edge = Math.Max(1, Math.Round(1.25 * scale, MidpointRounding.AwayFromZero)) / scale;
        if (now.HighContrast) { dc.DrawGeometry(null, Line(now.Paper, 2 * edge + 1), shape); dc.DrawGeometry(Blue, null, shape); return; }
        foreach (var (wide, alpha) in Light) dc.DrawGeometry(null, Line(Palette.Solid(Blue.Color with { A = alpha }), 2 * (edge + wide)), shape);
        dc.DrawGeometry(null, Line(Brushes.White, 2 * edge), shape);
        dc.DrawGeometry(Blue, null, shape);
    }

    /// <summary>Lines that lie over each other, each a little narrower, make a light that goes round the triangle. No blur has to be worked out while it flies.</summary>
    private static readonly (double Wide, byte Alpha)[] Light = [(9, 7), (7.6, 10), (6.2, 13), (4.8, 17), (3.5, 22), (2.3, 28), (1.2, 36)];

    private static Pen Line(Brush ink, double thick) { var p = new Pen(ink, thick) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }
}
