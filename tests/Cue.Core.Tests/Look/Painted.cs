namespace Cue.Core.Tests.Look;

/// <summary>A small picture that a test draws itself, with soft edges as on a real screen.</summary>
internal sealed class Painted
{
    public readonly int W, H;
    public readonly uint[] Pixels;

    public Painted(int w, int h, uint ground) : this(w, h, (_, _) => ground) { }
    public Painted(int w, int h, Func<int, int, uint> ground)
    {
        (W, H, Pixels) = (w, h, new uint[w * h]);
        for (var i = 0; i < Pixels.Length; i++) Pixels[i] = ground(i % w, i / w);
    }

    /// <summary>Whatever is inside, in this colour.</summary>
    public Painted Draw(Func<double, double, bool> inside, uint colour, double strength = 1) => Draw(inside, (_, _) => colour, strength);
    public Painted Draw(Func<double, double, bool> inside, Func<int, int, uint> colour, double strength = 1)
    {
        for (var i = 0; i < Pixels.Length; i++)
        {
            var hits = 0;
            for (var s = 0; s < 16; s++) if (inside(i % W + (s % 4 + 0.5) / 4, i / W + (s / 4 + 0.5) / 4)) hits++;
            if (hits > 0) Pixels[i] = Mix(Pixels[i], colour(i % W, i / W), strength * hits / 16);
        }
        return this;
    }

    public static uint Grey(double v) => (uint)Math.Clamp(v, 0, 255) * 0x010101;
    private static uint Mix(uint a, uint b, double t)
    {
        uint One(int by) => (uint)Math.Round(((a >> by) & 255) * (1 - t) + ((b >> by) & 255) * t) << by;
        return One(16) | One(8) | One(0);
    }

    // ---- shapes ----

    /// <summary>A heart as buttons have it, in a square of this size, from its top left corner: two round lobes, and a point below.</summary>
    public static Func<double, double, bool> Heart(double left, double top, double size) => (x, y) =>
    {
        double u = Math.Abs((x - left) / size - 0.5), v = (y - top) / size;
        const double r = 0.265, cx = 0.225, cy = 0.33, foot = 0.95;
        if ((u - cx) * (u - cx) + (v - cy) * (v - cy) <= r * r) return true;
        // Below the lobes, inside of the line that touches the lobe and ends in the point.
        double far = cx * cx + (cy - foot) * (cy - foot), side = Math.Atan2(cy - foot, cx) + Math.Asin(r / Math.Sqrt(far));
        var touches = foot + Math.Sin(side) * Math.Sqrt(far - r * r);
        return v >= cy && v <= foot && u <= (v < touches ? cx : (v - foot) / Math.Tan(side));
    };
    public static Func<double, double, bool> Disc(double x, double y, double r) => (u, v) => (u - x) * (u - x) + (v - y) * (v - y) <= r * r;
    public static Func<double, double, bool> Slab(Box b, double corner = 0) => (x, y) =>
    {
        double dx = Math.Max(0, Math.Abs(x - b.MidX) - b.W / 2 + corner), dy = Math.Max(0, Math.Abs(y - b.MidY) - b.H / 2 + corner);
        return dx * dx + dy * dy <= corner * corner && x >= b.X && x <= b.Right && y >= b.Y && y <= b.Bottom;
    };
    /// <summary>Only the edge of it, this thick. Slow, and good enough for a test.</summary>
    public static Func<double, double, bool> Line(Func<double, double, bool> of, double thick) => (x, y) =>
    {
        if (!of(x, y)) return false;
        for (var i = 0; i < 16; i++) if (!of(x + thick * Math.Cos(i * Math.PI / 8), y + thick * Math.Sin(i * Math.PI / 8))) return true;
        return false;
    };

    /// <summary>Something like letters: uprights with a bar or a bowl, some with a gap.</summary>
    public Painted Write(double left, double top, double high, int letters, uint colour)
    {
        double wide = high * 0.55, step = high * 0.75, thick = Math.Max(1.2, high * 0.13);
        for (var i = 0; i < letters; i++)
        {
            var x = left + i * step;
            Draw(Slab(new(x, top + (i % 3 == 1 ? high * 0.3 : 0), thick, high * (i % 3 == 1 ? 0.7 : 1))), colour);
            Draw(i % 2 == 0 ? Slab(new(x, top + high - thick, wide, thick)) : Line(Disc(x + wide / 2, top + high * 0.7, wide / 2), thick), colour);
        }
        return this;
    }

    /// <summary>The edge of a shape as places, to measure against.</summary>
    public static IEnumerable<(double X, double Y)> Edge(Func<double, double, bool> of, double x, double y, double far)
    {
        // Close enough together that the space between two of them does not count.
        var n = Math.Max(120, (int)(3 * far));
        for (var i = 0; i < n; i++)
        {
            double dx = Math.Cos(i * 2 * Math.PI / n), dy = Math.Sin(i * 2 * Math.PI / n), r = far;
            while (r > 0 && !of(x + dx * r, y + dy * r)) r -= 0.1;
            yield return (x + dx * r, y + dy * r);
        }
    }
}
