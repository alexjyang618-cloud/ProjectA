namespace Cue.Core.Look;

/// <summary>What was found in a small picture of a control.</summary>
/// <param name="Path">The line around the shape, in pixels from the control's top left corner. Null: nothing there that could be trusted.</param>
/// <param name="Dark">What the shape stands on is dark, so the line has to be a light one.</param>
public readonly record struct Traced(Outline? Path, bool Dark);

/// <summary>
/// Finds the shape of a control in a picture of it: the heart, not the box around the heart. What stands out from the ground is the shape;
/// the ground is known from the strip around the control. Whatever is in doubt is nothing, and then the ring is a rounded box as ever.
/// </summary>
public static class Tracer
{
    /// <summary>In units: how much of the screen around the control has to be in the picture, and how far the middle of the line stands off the shape.</summary>
    public const double Margin = 10, Off = 3;
    /// <summary>Larger pictures are traced smaller.</summary>
    private const int Side = 420;
    /// <summary>How much a pixel differs (0 to 255) to stand out: always, and on a ground without a pattern when nothing else is found.</summary>
    private const double Apart = 26, Hardly = 7;
    /// <summary>A ground as wild as this hides everything.</summary>
    private const double Wildest = 110;

    /// <param name="pixels">0x00RRGGBB, row by row.</param>
    /// <param name="control">In pixels of the picture.</param>
    /// <param name="scale">Pixels to a unit.</param>
    public static Traced Trace(ReadOnlySpan<uint> pixels, int w, int h, Box control, double scale)
    {
        if (w < 6 || h < 6 || pixels.Length < w * h || control.W < 4 || control.H < 4 || !(scale > 0)) return default;
        var cell = (Math.Max(w, h) + Side - 1) / Side;
        if (cell <= 1) return new Work(Colours(pixels, w, h, 1), w, h, control, scale).Find();
        var small = new Work(Colours(pixels, w, h, cell), w / cell, h / cell, new(control.X / cell, control.Y / cell, control.W / cell, control.H / cell), scale / cell).Find();
        return small with { Path = small.Path?.To(cell) };
    }

    private static float[] Colours(ReadOnlySpan<uint> from, int w, int h, int cell)
    {
        int cw = w / cell, ch = h / cell;
        var to = new float[cw * ch * 3];
        for (var y = 0; y < ch * cell; y++)
            for (var x = 0; x < cw * cell; x++)
            {
                var p = from[y * w + x];
                var o = (y / cell * cw + x / cell) * 3;
                to[o] += (p >> 16) & 255; to[o + 1] += (p >> 8) & 255; to[o + 2] += p & 255;
            }
        for (var i = 0; i < to.Length && cell > 1; i++) to[i] /= cell * cell;
        return to;
    }

    /// <summary>One connected part of what stands out, with everything that it encloses.</summary>
    private sealed class Piece
    {
        public readonly List<int> At = [];
        public int Left = int.MaxValue, Top = int.MaxValue, Right = int.MinValue, Bottom = int.MinValue;    // the last ones that belong to it
        public int Beyond;
        public int W => Right - Left + 1;
        public int H => Bottom - Top + 1;
        /// <summary>How much of its box it fills.</summary>
        public double Full => (double)At.Count / (W * H);
        public double Gap(Piece o)
        {
            double dx = Math.Max(0, Math.Max(Left - o.Right, o.Left - Right) - 1), dy = Math.Max(0, Math.Max(Top - o.Bottom, o.Top - Bottom) - 1);
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }

    private enum Fate { Found, Nothing, Foreign }

    private sealed class Work(float[] colours, int w, int h, Box control, double scale)
    {
        public Traced Find()
        {
            var ground = Ground(false);
            var dark = Dark(ground);
            var strict = Math.Max(Apart, 4 * ground.Rough);
            var fate = strict > Wildest ? (Fate.Nothing, null) : Shape(Apartness(ground, false), strict, strict > 1.6 * Apart);
            // The pale ground of a button that only holds words, or a pale drawing. Not first: a drawing should not become a box because the pointer is on it.
            if (fate.Item2 is null && ground.Rough < 1.5) fate = Shape(Apartness(ground, false), Hardly, false) is { Item2: { } } pale ? pale : fate;
            if (fate.Item2 is null && fate.Item1 == Fate.Foreign)
            {
                // The control has a ground of its own that goes on beyond it, as in a bar of tiles: known from the strip just inside of it.
                var inner = Ground(true);
                if (Math.Max(Apart, 4 * inner.Rough) is var t && t <= 1.6 * Apart && Shape(Apartness(inner, true), t, false, true) is { Item2: { } } own) (fate, dark) = (own, Dark(inner));
            }
            return new(fate.Item2 is { } shape ? Around(shape) : null, dark);
        }

        // ---- the ground ----

        /// <summary>A plane through the colours of the ground, so a gradient is one too. Rough: how far its pixels are from it.</summary>
        private sealed record Plane(double[] By, double Rough);

        private bool InStrip(int x, int y, bool inner)
        {
            double cx = x + 0.5, cy = y + 0.5, edge = Math.Max(1.5, 1.5 * scale);
            var inControl = cx > control.X - 0.5 && cx < control.Right + 0.5 && cy > control.Y - 0.5 && cy < control.Bottom + 0.5;
            if (!inner) return !inControl;
            return inControl && (cx < control.X + edge || cx > control.Right - edge || cy < control.Y + edge || cy > control.Bottom - edge);
        }

        private Plane Ground(bool inner)
        {
            var strip = new List<int>();
            for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) if (InStrip(x, y, inner)) strip.Add(y * w + x);
            // A control as large as the picture: what is around it is not known, and its own edge has to do.
            if (strip.Count < 24) for (var i = 0; i < w * h; i++) if (i % w == 0 || i % w == w - 1 || i / w == 0 || i / w == h - 1) strip.Add(i);
            var step = Math.Max(1, strip.Count / 3000);
            strip = [.. strip.Where((_, i) => i % step == 0)];

            // Weighted least squares again and again, and what lies far off counts less each time: a neighbour of the control is not the ground.
            var by = new double[9];
            for (var c = 0; c < 3; c++) by[c * 3] = Median(strip.Select(i => (double)colours[i * 3 + c]));
            for (var round = 0; round < 9; round++)
            {
                double s = 0, sx = 0, sy = 0, sxx = 0, sxy = 0, syy = 0;
                var v = new double[9];
                foreach (var i in strip)
                {
                    double x = X(i), y = Y(i), far = Far(by, i, x, y), k = far > 60 ? 0.0001 : 1 / Math.Max(1.5, far * far / 4);
                    s += k; sx += k * x; sy += k * y; sxx += k * x * x; sxy += k * x * y; syy += k * y * y;
                    for (var c = 0; c < 3; c++) { var p = k * colours[i * 3 + c]; v[c * 3] += p; v[c * 3 + 1] += p * x; v[c * 3 + 2] += p * y; }
                }
                var det = s * (sxx * syy - sxy * sxy) - sx * (sx * syy - sxy * sy) + sy * (sx * sxy - sxx * sy);
                if (Math.Abs(det) < 1e-9 * s * s * s || s <= 0) break;
                for (var c = 0; c < 3; c++)
                {
                    double a = v[c * 3], b = v[c * 3 + 1], d = v[c * 3 + 2];
                    by[c * 3] = (a * (sxx * syy - sxy * sxy) - sx * (b * syy - sxy * d) + sy * (b * sxy - sxx * d)) / det;
                    by[c * 3 + 1] = (s * (b * syy - d * sxy) - a * (sx * syy - sxy * sy) + sy * (sx * d - b * sy)) / det;
                    by[c * 3 + 2] = (s * (sxx * d - sxy * b) - sx * (sx * d - b * sy) + a * (sx * sxy - sxx * sy)) / det;
                }
            }
            return new(by, Median(strip.Select(i => Far(by, i, X(i), Y(i)))));
        }

        private double X(int i) => (i % w + 0.5) / w - 0.5;
        private double Y(int i) => (i / w + 0.5) / h - 0.5;

        /// <summary>The largest difference in one of the three colours.</summary>
        private double Far(double[] by, int i, double x, double y)
        {
            double most = 0;
            for (var c = 0; c < 3; c++) most = Math.Max(most, Math.Abs(colours[i * 3 + c] - by[c * 3] - by[c * 3 + 1] * x - by[c * 3 + 2] * y));
            return most;
        }

        private static double Median(IEnumerable<double> of)
        {
            double[] all = [.. of];
            Array.Sort(all);
            return all.Length == 0 ? 0 : all[all.Length / 2];
        }

        /// <summary>White has 4.2:1 on this grey and black 5:1: the middle, for the eye.</summary>
        private static bool Dark(Plane p) => 0.299 * p.By[0] + 0.587 * p.By[3] + 0.114 * p.By[6] < 124;

        private float[] Apartness(Plane ground, bool only)
        {
            var far = new float[w * h];
            for (var i = 0; i < far.Length; i++)
                if (!only || i % w + 0.5 > control.X && i % w + 0.5 < control.Right && i / w + 0.5 > control.Y && i / w + 0.5 < control.Bottom) far[i] = (float)Far(ground.By, i, X(i), Y(i));
            return far;
        }

        // ---- the shape ----

        private (Fate, bool[]?) Shape(float[] far, double least, bool wild, bool inside = false)
        {
            var mask = new bool[w * h];
            for (var i = 0; i < mask.Length; i++) mask[i] = far[i] > least;
            var pieces = Pieces(Filled(Closed(mask, w, h, 0.8 * scale), w, h));
            // Dirt, and the grain of a photo.
            pieces.RemoveAll(p => p.At.Count < Math.Max(3, 2.5 * scale * scale));
            if (pieces.Count is 0 or > 60) return (Fate.Nothing, null);
            var all = pieces.Sum(p => p.At.Count - p.Beyond);
            // What goes on beyond the control is not its shape: a line that runs through, the neighbours, or a ground that was taken for a drawing.
            var foreign = pieces.Where(p => p.Beyond > 0.12 * p.At.Count).ToList();
            if (foreign.Sum(p => p.At.Count - p.Beyond) > 0.2 * all) return (Fate.Foreign, null);
            if (inside && pieces.Any(p => p.Left <= control.X + 1 && p.Right >= control.Right - 2 || p.Top <= control.Y + 1 && p.Bottom >= control.Bottom - 2)) return (Fate.Foreign, null);
            pieces.RemoveAll(foreign.Contains);
            if (pieces.Count is 0 or > 40) return (Fate.Nothing, null);

            var main = pieces.MaxBy(p => p.At.Count)!;
            List<Piece> group = [main], rest = [.. pieces.Where(p => p != main)];
            // Bars and dots of one size stand further apart than the parts of other drawings do.
            double size = Math.Max(main.W, main.H), near = Math.Max(3.5 * scale, 0.2 * size), alike = Math.Max(3.5 * scale, 0.32 * size);
            for (var i = 0; i < group.Count; i++)
                foreach (var p in rest.Where(p => p.Gap(group[i]) <= (Alike(p, group[i]) ? alike : near)).ToList()) { group.Add(p); rest.Remove(p); }
            if (group.Count > 12) return (Fate.Nothing, null);

            int left = group.Min(p => p.Left), top = group.Min(p => p.Top), wide = group.Max(p => p.Right) + 1 - left, high = group.Max(p => p.Bottom) + 1 - top;
            if (Math.Max(wide, high) < 6 * scale || Math.Max(wide / control.W, high / control.H) < 0.25) return (Fate.Nothing, null);
            if (Words(group, wide, high)) return (Fate.Nothing, null);
            if (rest.Count > 0)
            {
                // A drawing with its name beside it is known by its height, and it must be a good part of the control: the picture at the start of a long row is not the row.
                if (wild || high < 1.4 * rest.Max(p => p.H) || control.W > 6 * wide || control.H > 6 * high) return (Fate.Nothing, null);
            }
            var shape = new bool[w * h];
            foreach (var p in group) foreach (var i in p.At) shape[i] = true;
            if (group.Count > 1) Hull(shape);
            return (Fate.Found, shape);
        }

        /// <summary>Letters in a row. Three dots and three bars are none, nor is a bar.</summary>
        private static bool Words(List<Piece> group, int wide, int high)
        {
            if (group.Count == 1) return wide > 2.6 * high && group[0].Full < 0.82;
            if (wide < 1.7 * high || group.Count == 2 && wide < 2.2 * high) return false;
            return !group.All(p => Alike(p, group[0]));
        }

        private static bool Alike(Piece a, Piece b) => a.Full > 0.7 && b.Full > 0.7 && Math.Abs(a.W - b.W) <= 1.5 + 0.15 * b.W && Math.Abs(a.H - b.H) <= 1.5 + 0.15 * b.H;

        private List<Piece> Pieces(bool[] mask)
        {
            var found = new List<Piece>();
            var seen = new bool[mask.Length];
            var next = new Stack<int>();
            var beyond = Math.Max(1.5, 2 * scale);
            for (var start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || seen[start]) continue;
                var piece = new Piece();
                found.Add(piece);
                if (found.Count > 4000) break;
                seen[start] = true;
                next.Push(start);
                while (next.TryPop(out var i))
                {
                    int x = i % w, y = i / w;
                    piece.At.Add(i);
                    (piece.Left, piece.Top, piece.Right, piece.Bottom) = (Math.Min(piece.Left, x), Math.Min(piece.Top, y), Math.Max(piece.Right, x), Math.Max(piece.Bottom, y));
                    if (x + 0.5 < control.X - beyond || x + 0.5 > control.Right + beyond || y + 0.5 < control.Y - beyond || y + 0.5 > control.Bottom + beyond) piece.Beyond++;
                    for (var v = Math.Max(0, y - 1); v <= Math.Min(h - 1, y + 1); v++)
                        for (var u = Math.Max(0, x - 1); u <= Math.Min(w - 1, x + 1); u++)
                            if (v * w + u is var n && mask[n] && !seen[n]) { seen[n] = true; next.Push(n); }
                }
            }
            return found;
        }

        /// <summary>Everything between the parts belongs to it: the space that a string around them holds.</summary>
        private void Hull(bool[] shape)
        {
            var corners = new List<(int X, int Y)>();
            for (var y = 0; y < h; y++)
            {
                var row = shape.AsSpan(y * w, w);
                if (row.IndexOf(true) is >= 0 and var a) { corners.Add((a, y)); if (row.LastIndexOf(true) is var b && b != a) corners.Add((b, y)); }
            }
            static long Turn((int X, int Y) o, (int X, int Y) a, (int X, int Y) b) => (long)(a.X - o.X) * (b.Y - o.Y) - (long)(a.Y - o.Y) * (b.X - o.X);
            corners.Sort();
            var hull = new List<(int X, int Y)>();
            foreach (var line in new[] { corners, Enumerable.Reverse(corners).ToList() })
            {
                var from = hull.Count;
                foreach (var p in line)
                {
                    while (hull.Count >= from + 2 && Turn(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
            }
            if (hull.Count < 3) { foreach (var (x, y) in hull) shape[y * w + x] = true; return; }
            int top = corners.Min(c => c.Y), bottom = corners.Max(c => c.Y), left = corners.Min(c => c.X), right = corners.Max(c => c.X);
            for (var y = top; y <= bottom; y++)
                for (var x = left; x <= right; x++)
                {
                    if (shape[y * w + x]) continue;
                    var inside = true;
                    for (var i = 0; i < hull.Count && inside; i++) inside = Turn(hull[i], hull[(i + 1) % hull.Count], (x, y)) >= 0;
                    shape[y * w + x] = inside;
                }
        }

        // ---- the line ----

        private Outline? Around(bool[] shape)
        {
            // The line runs where the distance to the shape is Off. A little blur first, and small steps and dents are gone from it.
            var off = Off * scale + 0.5;           // it is measured from the middle of a pixel, and the shape ends at its edge
            var pad = (int)Math.Ceiling(off + 3 * scale) + 3;
            int pw = w + 2 * pad, ph = h + 2 * pad;
            var room = new bool[pw * ph];
            for (var y = 0; y < h; y++) shape.AsSpan(y * w, w).CopyTo(room.AsSpan((y + pad) * pw + pad));
            var far = Distance(room, pw, ph);
            for (var i = 0; i < far.Length; i++) far[i] = MathF.Sqrt(far[i]);
            Blur(far, pw, ph, 0.8 * scale);
            if (Line(far, pw, ph, (float)off) is not { } loop) return null;
            loop = Even(loop, Math.Max(1, 1.4 * scale));
            if (loop.Count < 8) return null;
            for (var round = 0; round < 2; round++)
            {
                var was = loop.ToArray();
                for (var i = 0; i < was.Length; i++)
                {
                    var (a, b, c) = (was[(i + was.Length - 1) % was.Length], was[i], was[(i + 1) % was.Length]);
                    loop[i] = ((a.X + 2 * b.X + c.X) / 4, (a.Y + 2 * b.Y + c.Y) / 4);
                }
            }
            // From the middle of its top.
            double middle = (loop.Min(p => p.X) + loop.Max(p => p.X)) / 2;
            var first = 0;
            var best = double.MaxValue;
            for (var i = 0; i < loop.Count; i++)
            {
                var (a, b) = (loop[i], loop[(i + 1) % loop.Count]);
                if ((a.X - middle) * (b.X - middle) <= 0 && Math.Min(a.Y, b.Y) < best) (first, best) = (i, Math.Min(a.Y, b.Y));
            }
            // A pixel's own middle is half a pixel in.
            double dx = 0.5 - pad - control.X, dy = 0.5 - pad - control.Y;
            return new([.. Enumerable.Range(0, loop.Count).Select(i => loop[(first + i) % loop.Count]).Select(p => (p.X + dx, p.Y + dy))]);
        }

        /// <summary>The longest closed line on which the field has this value, clockwise.</summary>
        private static List<(double X, double Y)>? Line(float[] f, int w, int h, float at)
        {
            // Each place where the line crosses between two neighbours has one name: to the right of a pixel, or below it.
            var next = new Dictionary<int, int>();
            void Join(int from, int to) => next[from] = to;
            for (var y = 0; y < h - 1; y++)
                for (var x = 0; x < w - 1; x++)
                {
                    int i = y * w + x, up = 2 * i, down = 2 * (i + w), left = 2 * i + 1, right = 2 * (i + 1) + 1;
                    var kind = (f[i] < at ? 1 : 0) | (f[i + 1] < at ? 2 : 0) | (f[i + w + 1] < at ? 4 : 0) | (f[i + w] < at ? 8 : 0);
                    // The inside is always to the right of the way.
                    switch (kind)
                    {
                        case 1: Join(up, left); break;
                        case 2: Join(right, up); break;
                        case 3: Join(right, left); break;
                        case 4: Join(down, right); break;
                        case 5: Join(up, left); Join(down, right); break;
                        case 6: Join(down, up); break;
                        case 7: Join(down, left); break;
                        case 8: Join(left, down); break;
                        case 9: Join(up, down); break;
                        case 10: Join(right, up); Join(left, down); break;
                        case 11: Join(right, down); break;
                        case 12: Join(left, right); break;
                        case 13: Join(up, right); break;
                        case 14: Join(left, up); break;
                    }
                }
            (double X, double Y) Place(int name)
            {
                int i = name / 2, x = i % w, y = i / w, o = name % 2 == 0 ? i + 1 : i + w;
                var t = Math.Clamp((at - f[i]) / (double)(f[o] - f[i]), 0, 1);
                return name % 2 == 0 ? (x + t, y) : (x, y + t);
            }
            List<(double X, double Y)>? best = null;
            double most = 0;
            while (next.Count > 0)
            {
                var start = next.Keys.First();
                var loop = new List<(double X, double Y)>();
                var name = start;
                while (next.Remove(name, out var then)) { loop.Add(Place(name)); name = then; }
                double area = 0;
                for (var i = 0; i < loop.Count; i++) { var (a, b) = (loop[i], loop[(i + 1) % loop.Count]); area += a.X * b.Y - b.X * a.Y; }
                if (name == start && Math.Abs(area) > most) (best, most) = (area < 0 ? [.. Enumerable.Reverse(loop)] : loop, Math.Abs(area));
            }
            return best;
        }

        /// <summary>Points at even distances along it.</summary>
        private static List<(double X, double Y)> Even(List<(double X, double Y)> loop, double step)
        {
            var line = new Outline(loop);
            var n = (int)Math.Round(line.Length / step);
            var to = new List<(double X, double Y)>(n);
            double gone = 0;
            for (int i = 0, k = 0; k < n; i++)
            {
                var (a, b) = (loop[i % loop.Count], loop[(i + 1) % loop.Count]);
                var l = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                for (; k < n && k * line.Length / n is var want && (want <= gone + l || i >= loop.Count - 1); k++)
                {
                    var t = l > 0 ? Math.Clamp((want - gone) / l, 0, 1) : 0;
                    to.Add((a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
                }
                gone += l;
            }
            return to;
        }

        private static void Blur(float[] f, int w, int h, double sigma)
        {
            var reach = (int)Math.Ceiling(2.5 * sigma);
            var k = Enumerable.Range(-reach, 2 * reach + 1).Select(i => Math.Exp(-i * i / (2 * sigma * sigma))).ToArray();
            var sum = k.Sum();
            var to = new float[f.Length];
            void Along(float[] a, float[] b, int n, int lines, int step, int line)
            {
                for (var l = 0; l < lines; l++)
                    for (var i = 0; i < n; i++)
                    {
                        double v = 0;
                        for (var j = -reach; j <= reach; j++) v += k[j + reach] * a[l * line + Math.Clamp(i + j, 0, n - 1) * step];
                        b[l * line + i * step] = (float)(v / sum);
                    }
            }
            Along(f, to, w, h, 1, w);
            Along(to, f, h, w, w, 1);
        }
    }

    // ---- masks ----

    /// <summary>Gaps up to twice this are closed, and nothing gets larger.</summary>
    private static bool[] Closed(bool[] mask, int w, int h, double by)
    {
        // With room around it, or what touches the edge would be eaten from there.
        var pad = (int)Math.Ceiling(by) + 1;
        int pw = w + 2 * pad, ph = h + 2 * pad;
        var room = new bool[pw * ph];
        for (var y = 0; y < h; y++) mask.AsSpan(y * w, w).CopyTo(room.AsSpan((y + pad) * pw + pad));
        var far = Distance(room, pw, ph);
        var outside = new bool[room.Length];
        var most = (float)(by * by + 0.01);
        for (var i = 0; i < room.Length; i++) outside[i] = far[i] > most;
        far = Distance(outside, pw, ph);
        var closed = new bool[mask.Length];
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) closed[y * w + x] = mask[y * w + x] || far[(y + pad) * pw + x + pad] > most;
        return closed;
    }

    /// <summary>With everything that it encloses: a heart drawn as a line is a heart.</summary>
    private static bool[] Filled(bool[] mask, int w, int h)
    {
        var outside = new bool[mask.Length];
        var next = new Stack<int>();
        void Reach(int i) { if (!mask[i] && !outside[i]) { outside[i] = true; next.Push(i); } }
        for (var x = 0; x < w; x++) { Reach(x); Reach((h - 1) * w + x); }
        for (var y = 0; y < h; y++) { Reach(y * w); Reach(y * w + w - 1); }
        while (next.TryPop(out var i))
        {
            if (i % w > 0) Reach(i - 1);
            if (i % w < w - 1) Reach(i + 1);
            if (i >= w) Reach(i - w);
            if (i < mask.Length - w) Reach(i + w);
        }
        return [.. outside.Select(o => !o)];
    }

    /// <summary>The square of the distance to the nearest marked pixel, after Felzenszwalb and Huttenlocher.</summary>
    private static float[] Distance(bool[] mask, int w, int h)
    {
        const float none = 1e9f;
        var d = new float[mask.Length];
        for (var i = 0; i < d.Length; i++) d[i] = mask[i] ? 0 : none;
        var n = Math.Max(w, h);
        float[] line = new float[n], z = new float[n + 1];
        var v = new int[n];
        void Along(int from, int step, int count)
        {
            for (var i = 0; i < count; i++) line[i] = d[from + i * step];
            var k = 0;
            (v[0], z[0], z[1]) = (0, -none * 4, none * 4);
            for (var q = 1; q < count; q++)
            {
                double At() => ((double)line[q] + (double)q * q - line[v[k]] - (double)v[k] * v[k]) / (2.0 * q - 2.0 * v[k]);
                var s = At();
                while (s <= z[k] && k > 0) { k--; s = At(); }
                (v[++k], z[k], z[k + 1]) = (q, (float)s, none * 4);
            }
            k = 0;
            for (var q = 0; q < count; q++)
            {
                while (z[k + 1] < q) k++;
                d[from + q * step] = Math.Min(none, (q - v[k]) * (float)(q - v[k]) + line[v[k]]);
            }
        }
        for (var x = 0; x < w; x++) Along(x, w, h);
        for (var y = 0; y < h; y++) Along(y * w, 1, w);
        return d;
    }
}
