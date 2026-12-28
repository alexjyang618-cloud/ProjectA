namespace Cue.Core.Look;

/// <summary>
/// The outline of a pane: a box whose straight sides flow into its corners. A plain rounded corner is a piece of a circle, and the eye
/// sees where it starts; here the bend begins earlier and grows. Where a side is too short for that, as at the ends of a pill, it is a circle.
/// </summary>
public static class GlassLine
{
    /// <summary>Curves in one outline, and points in it: two handles and an end for each.</summary>
    public const int Curves = 16, Points = 3 * Curves;

    /// <summary>The outline as curves (Bézier), clockwise from the end of the upper left corner. Gives the place where it starts.</summary>
    /// <param name="into">Has room for <see cref="Points"/>.</param>
    public static (double X, double Y) Of(double x, double y, double wide, double high, double corner, Span<(double X, double Y)> into)
    {
        double least = Math.Min(wide, high) / 2, r = Math.Clamp(corner, 0.01, Math.Max(0.01, least)), flow = Math.Clamp(least / r - 1, 0, 0.6);
        // From the side in: a curve that begins at a and bends more and more, then a shorter piece of the circle, and out the same way.
        const double degree = Math.PI / 180;
        double all = (1 + flow) * r, turn = 90 * (1 - flow) * degree, arc = Math.Sin(turn / 2) * r * Math.Sqrt(2), handle = r * Math.Tan(22.5 * flow * degree);
        double c = handle * Math.Cos(45 * flow * degree), d = c * Math.Tan(45 * flow * degree), b = (all - arc - c - d) / 3, a = 2 * b;
        // The piece of the circle as one curve: how long its handles are, and which way they point.
        double pull = 4.0 / 3 * Math.Tan(turn / 4) * r, lean = 45 * flow * degree, px = pull * Math.Cos(lean), py = pull * Math.Sin(lean);
        var n = 0;
        // Each corner is drawn the same way, from where one side ends to where the next begins: u goes along the one, v along the other.
        for (var k = 0; k < 4; k++)
        {
            var (cx, cy) = k switch { 0 => (x + wide, y), 1 => (x + wide, y + high), 2 => (x, y + high), _ => (x, y) };
            var (ux, uy) = k switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };
            (double, double) At(double u, double v) => (cx + ux * u - uy * v, cy + uy * u + ux * v);
            void Add(double u1, double v1, double u2, double v2, double u3, double v3, Span<(double, double)> to) => (to[n++], to[n++], to[n++]) = (At(u1, v1), At(u2, v2), At(u3, v3));
            Add(-all + a, 0, -all + a + b, 0, -all + a + b + c, d, into);
            Add(-all + a + b + c + px, d + py, -d - py, all - a - b - c - px, -d, all - a - b - c, into);
            Add(0, all - a - b, 0, all - a, 0, all, into);
            // The side, as a curve that is straight.
            var side = (k % 2 == 0 ? high : wide) - all;
            Add(0, all, 0, side, 0, side, into);
        }
        return (x + wide - all, y);
    }
}
