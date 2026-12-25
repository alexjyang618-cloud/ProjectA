namespace Cue.Core.Look;

/// <summary>
/// A closed line around something, clockwise from the middle of its top. In whatever unit it was made, seen from the top left corner of the
/// control that it belongs to, so it goes along when that moves.
/// </summary>
public sealed class Outline
{
    /// <summary>The corners of the line. The last one is joined to the first.</summary>
    public IReadOnlyList<(double X, double Y)> Points => points;
    public Box Bounds { get; }
    /// <summary>Once round.</summary>
    public double Length => along[^1];

    private readonly (double X, double Y)[] points;
    private readonly double[] along;            // how far it is to each point, and at the end back to the first

    public Outline(IReadOnlyList<(double X, double Y)> points)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(points.Count, 3);
        this.points = [.. points];
        along = new double[points.Count + 1];
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        for (var i = 0; i < points.Count; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Count]);
            along[i + 1] = along[i] + Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            (left, top, right, bottom) = (Math.Min(left, a.X), Math.Min(top, a.Y), Math.Max(right, a.X), Math.Max(bottom, a.Y));
        }
        Bounds = new(left, top, right - left, bottom - top);
    }

    /// <summary>The line from its beginning, as far as this share of the way round.</summary>
    public IReadOnlyList<(double X, double Y)> Part(double share)
    {
        if (!(share > 0)) return [];
        if (share >= 1) return points;
        var far = share * Length;
        var part = new List<(double X, double Y)>();
        for (var i = 0; i < points.Length; i++)
        {
            part.Add(points[i]);
            if (along[i + 1] < far) continue;
            var (a, b, whole) = (points[i], points[(i + 1) % points.Length], along[i + 1] - along[i]);
            var t = whole > 0 ? (far - along[i]) / whole : 0;
            part.Add((a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
            break;
        }
        return part;
    }

    /// <summary>The same line in another unit, moved.</summary>
    public Outline To(double times, double dx = 0, double dy = 0) => new([.. points.Select(p => (p.X * times + dx, p.Y * times + dy))]);

    /// <summary>Nothing of it lies outside of this box: at the edge of the screen it goes along the edge.</summary>
    public Outline Within(Box box) => Bounds.X >= box.X && Bounds.Y >= box.Y && Bounds.Right <= box.Right && Bounds.Bottom <= box.Bottom || box.Empty ? this
        : new([.. points.Select(p => (Math.Clamp(p.X, box.X, box.Right), Math.Clamp(p.Y, box.Y, box.Bottom)))]);

    /// <summary>Nobody would see the difference: no point of either is further than this from the other line.</summary>
    public bool Near(Outline other, double far)
    {
        bool All(Outline a, Outline b) => a.points.All(p => b.Away(p) <= far);
        return All(this, other) && All(other, this);
    }

    /// <summary>How far a place is from the line.</summary>
    public double Away((double X, double Y) p)
    {
        var least = double.MaxValue;
        for (var i = 0; i < points.Length; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Length]);
            double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy, t = l > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l, 0, 1) : 0;
            double x = a.X + dx * t - p.X, y = a.Y + dy * t - p.Y;
            least = Math.Min(least, x * x + y * y);
        }
        return Math.Sqrt(least);
    }

    /// <summary>A box with round corners.</summary>
    public static Outline Rounded(Box box, double corner)
    {
        corner = Math.Clamp(corner, 0, Math.Min(box.W, box.H) / 2);
        var points = new List<(double X, double Y)> { (box.MidX, box.Y) };
        var steps = Math.Max(1, (int)Math.Ceiling(corner * Math.PI / 2 / 1.5));
        (double X, double Y)[] middles = [(box.Right - corner, box.Y + corner), (box.Right - corner, box.Bottom - corner), (box.X + corner, box.Bottom - corner), (box.X + corner, box.Y + corner)];
        for (var q = 0; q < 4; q++)
            for (var i = 0; i <= steps; i++)
            {
                var angle = (q - 1 + (double)i / steps) * Math.PI / 2;
                points.Add((middles[q].X + corner * Math.Cos(angle), middles[q].Y + corner * Math.Sin(angle)));
            }
        return new(points);
    }
}
