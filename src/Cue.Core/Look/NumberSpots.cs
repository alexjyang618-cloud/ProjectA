namespace Cue.Core.Look;

/// <summary>
/// Where the number of each control stands, in screen pixels: over its top left corner and mostly outside of it, so that what it labels can still be read.
/// docs/DESIGN.md has the sizes.
/// </summary>
/// <remarks>
/// Two numbers never touch. When a corner is taken, or a number there would lie on the middle of something small, the next place around the same
/// control is tried. Small controls choose before large ones, because a row can carry its number anywhere and an icon cannot; among those, the one
/// that is read first. A control with no free place left gets no number.
/// </remarks>
public static class NumberSpots
{
    /// <summary>The badge in units: its height, its width around the figures, and the room for each of them, which is the same for a 1 and an 8.</summary>
    public const double High = 20, Around = 11.6, Figure = 7.4;
    /// <summary>So much of the badge lies on its control.</summary>
    public const double Over = 6;
    /// <summary>Free between two badges.</summary>
    private const double Gap = 1;
    /// <summary>Under this in both directions a control is small: it chooses first, and its middle stays free.</summary>
    private const double Small = 72;

    private static double Px(double units, double scale) => Math.Round(units * scale, MidpointRounding.AwayFromZero);

    public static (double W, double H) Size(int n, double scale) => (Math.Max(Px(High, scale), Px(Around + Figure * (n < 10 ? 1 : n < 100 ? 2 : 3), scale)), Px(High, scale));

    /// <param name="wanted">The controls with their numbers, in reading order.</param>
    /// <param name="screens">The monitors. A number is as large as its monitor asks for, and does not hang over the edge of it.</param>
    /// <returns>A place for each control, or null for one that has to go without.</returns>
    public static IReadOnlyList<Box?> Place(IReadOnlyList<(int N, Box Control)> wanted, IReadOnlyList<Display> screens)
    {
        var spots = new Box?[wanted.Count];
        var hearts = wanted.Select(w => Heart(w.Control, On(w.Control, screens).Scale)).ToArray();
        var taken = new List<Box>(wanted.Count);
        foreach (var i in Enumerable.Range(0, wanted.Count).OrderBy(i => IsSmall(wanted[i].Control, On(wanted[i].Control, screens).Scale) ? 0 : 1))
        {
            var (n, control) = wanted[i];
            var (screen, scale) = On(control, screens);
            var (w, h) = Size(n, scale);
            var best = double.MaxValue;
            var order = 0;
            foreach (var (x, y) in Ways(control, w, h, scale))
            {
                var at = new Box(Math.Clamp(Math.Round(x), screen.X, Math.Max(screen.X, screen.Right - w)), Math.Clamp(Math.Round(y), screen.Y, Math.Max(screen.Y, screen.Bottom - h)), w, h);
                var cost = order++ * 0.02;
                if (cost >= best) break;
                if (!at.Hits(Wider(control, 1)) || taken.Any(t => t.Hits(Wider(at, Px(Gap, scale))))) continue;
                for (var k = 0; k < hearts.Length && cost < best; k++)
                    if (hearts[k] is { Empty: false } heart && at.Hits(heart)) cost += (k == i ? 1.2 : 1) * Shared(at, heart) / (heart.W * heart.H);
                if (cost < best) (best, spots[i]) = (cost, at);
            }
            if (spots[i] is { } spot) taken.Add(spot);
        }
        return spots;
    }

    /// <summary>The monitor of a control. One that is on none, or with none known, counts at its own place.</summary>
    public static Display On(Box control, IReadOnlyList<Display> screens)
    {
        foreach (var s in screens) if (control.MidX >= s.Whole.X && control.MidX < s.Whole.Right && control.MidY >= s.Whole.Y && control.MidY < s.Whole.Bottom) return s;
        return new(new(control.X - 1000, control.Y - 1000, control.W + 2000, control.H + 2000), screens.Count > 0 ? screens[0].Scale : 1);
    }

    /// <summary>The places around a control, best first: its corners, the middle of its left side, then along its upper edge and down its left one.</summary>
    private static IEnumerable<(double X, double Y)> Ways(Box c, double w, double h, double scale)
    {
        var over = Px(Over, scale);
        double left = c.X - w + over, above = c.Y - h + over, right = c.Right - over, below = c.Bottom - over;
        yield return (left, above);
        // In a list the one above is as near, so it keeps to its own line.
        yield return (left, c.MidY - h / 2);
        yield return (c.X, above);
        yield return (right, above);
        yield return (left, below);
        yield return (right, c.MidY - h / 2);
        yield return (right, below);
        yield return (c.MidX - w / 2, above);
        yield return (c.MidX - w / 2, below);
        var step = Px(4, scale);
        for (var x = c.X + step; x <= Math.Min(right, c.X + 6 * w); x += step) yield return (x, above);
        for (var y = c.Y; y <= Math.Min(below, c.Y + 6 * h); y += step) yield return (left, y);
    }

    private static bool IsSmall(Box c, double scale) => c.W < Small * scale && c.H < Small * scale;

    /// <summary>The middle of a small control, where its sign or its word is. Of a large one it is the beginning, where its words begin.</summary>
    private static Box Heart(Box c, double scale)
    {
        var tall = Math.Min(c.H, 20 * scale) * 0.7;
        if (IsSmall(c, scale)) return new(c.X + c.W * 0.22, c.MidY - tall / 2, c.W * 0.56, tall);
        return new(c.X + 8 * scale, (c.H > 48 * scale ? c.Y + 14 * scale : c.MidY) - tall / 2, Math.Min(c.W - 16 * scale, 48 * scale), tall);
    }

    private static Box Wider(Box b, double by) => new(b.X - by, b.Y - by, b.W + 2 * by, b.H + 2 * by);
    private static double Shared(Box a, Box b) => Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    /// <summary>All of it: the controls of a window that get a number, each with its number and its place.</summary>
    /// <param name="old">What stands there now, so that it keeps its numbers. Empty: numbered from 1.</param>
    /// <param name="then">The read that the old ones were made from.</param>
    public static IReadOnlyList<NumberMark> Marks(ScreenState seen, IReadOnlyList<Display> screens, IReadOnlyList<NumberMark>? old = null, ScreenState? then = null)
    {
        var chosen = NumberChoice.Of(seen, b => On(b, screens).Scale);
        while (true)
        {
            var numbers = NumberChoice.Numbers(chosen, seen.Bounds, old ?? [], then?.Bounds ?? default);
            var spots = Place([.. chosen.Select((c, i) => (numbers[i], c.Box))], screens);
            // One that has no place must not leave a hole in the numbers. Each round is shorter than the one before.
            if (spots.All(s => s is not null)) return [.. chosen.Select((c, i) => new NumberMark(numbers[i], c, spots[i]!.Value))];
            chosen = [.. chosen.Where((_, i) => spots[i] is not null)];
        }
    }
}
