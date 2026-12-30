namespace Cue.Core.Look;

/// <summary>
/// Where the number of each control stands, in screen pixels: at its upper left and mostly outside of it, so that what it labels can still be read.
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
    /// <summary>What is lower than this is a line of words: a link, or a row in a tree.</summary>
    private const double Line = 26;

    private static double Px(double units, double scale) => Math.Round(units * scale, MidpointRounding.AwayFromZero);

    public static (double W, double H) Size(int n, double scale) => (Math.Max(Px(High, scale), Px(Around + Figure * (n < 10 ? 1 : n < 100 ? 2 : 3), scale)), Px(High, scale));

    /// <param name="wanted">The controls with their numbers, in reading order.</param>
    /// <param name="screens">The monitors. A number is as large as its monitor asks for, and does not hang over the edge of it.</param>
    /// <returns>A place for each control, or null for one that has to go without.</returns>
    public static IReadOnlyList<Box?> Place(IReadOnlyList<(int N, Control Control)> wanted, IReadOnlyList<Display> screens)
    {
        var spots = new Box?[wanted.Count];
        var hearts = wanted.Select(w => Heart(w.Control.Box, On(w.Control.Box, screens).Scale)).ToArray();
        var taken = new List<Box>(wanted.Count);
        foreach (var i in Enumerable.Range(0, wanted.Count).OrderBy(i => IsSmall(wanted[i].Control.Box, On(wanted[i].Control.Box, screens).Scale) ? 0 : 1))
        {
            var (n, control) = wanted[i];
            var (screen, scale) = On(control.Box, screens);
            var (w, h) = Size(n, scale);
            var best = double.MaxValue;
            var order = 0;
            foreach (var (x, y) in Ways(control, w, h, scale))
            {
                var at = new Box(Math.Clamp(Math.Round(x), screen.X, Math.Max(screen.X, screen.Right - w)), Math.Clamp(Math.Round(y), screen.Y, Math.Max(screen.Y, screen.Bottom - h)), w, h);
                var cost = order++ * 0.02;
                if (cost >= best) break;
                if (!at.Hits(Wider(control.Box, 1)) || taken.Any(t => t.Hits(Wider(at, Px(Gap, scale))))) continue;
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

    /// <summary>
    /// The places around a control, best first. A button or an icon has its number on its upper edge, at the left, and not hanging out over the corner:
    /// there it would stand between two icons, and nobody could tell whose it is. A field has it inside, at its right end. What else is read as a line, a row or a link, has it at the left end,
    /// where neither the line above nor the label of the field is in its way. Then come the corners, and places further along the upper edge and the left one.
    /// </summary>
    private static IEnumerable<(double X, double Y)> Ways(Control what, double w, double h, double scale)
    {
        var c = what.Box;
        // Of something tiny it takes no more than a quarter.
        double overX = Math.Min(Px(Over, scale), Math.Round(c.W / 4)), overY = Math.Min(Px(Over, scale), Math.Round(c.H / 4));
        double left = c.X - w + overX, above = c.Y - h + overY, right = c.Right - overX, below = c.Bottom - overY, middle = c.MidX - w / 2;
        // The label of a field stands right before it, and a number at its left end covers the last letters of that: "Full na". Its own right
        // end is where a field is empty most of the time, so the number stands inside, there. A low field is no line of words.
        var field = (what.IsField || what.Role is "password") && c.H <= 64 * scale && c.W >= 3 * w;
        if (field) yield return (c.Right - w - Px(4, scale), c.MidY - h / 2);
        // The words of a link begin right at its edge.
        if (c.H < Line * scale && c.W > c.H) yield return (c.X - w, c.MidY - h / 2);
        else if (IsLine(what, scale)) yield return (left, c.MidY - h / 2);
        else if (Math.Min(c.W, c.H) >= High * scale)
        {
            var lean = Px(3, scale);
            var at = w + lean < c.W ? c.X - lean : middle;
            yield return (at, above);
            yield return (at, below);
            yield return (middle, above);
            yield return (middle, below);
        }
        yield return (left, above);
        yield return (left, c.MidY - h / 2);
        yield return (c.X, above);
        yield return (right, above);
        yield return (left, below);
        yield return (right, c.MidY - h / 2);
        yield return (right, below);
        var step = Px(4, scale);
        for (var x = c.X + step; x <= Math.Min(right, c.X + 6 * w); x += step) yield return (x, above);
        for (var y = c.Y; y <= Math.Min(below, c.Y + 6 * h); y += step) yield return (left, y);
        yield return (middle, above);
        yield return (middle, below);
    }

    private static bool IsLine(Control c, double scale) =>
        (c.IsField || c.Role is "password" or "popup" or "row" or "listitem" or "treeitem" or "menuitem") && c.Box.H <= 64 * scale && c.Box.W > 2.2 * c.Box.H;

    private static bool IsSmall(Box c, double scale) => c.W < Small * scale && c.H < Small * scale;

    /// <summary>The middle of a small control, where its sign or its word is. Of a large one it is the beginning, where its words begin.</summary>
    private static Box Heart(Box c, double scale)
    {
        var tall = Math.Min(c.H, 20 * scale) * 0.7;
        if (IsSmall(c, scale)) return new(c.X + c.W * 0.22, c.MidY - tall / 2, c.W * 0.56, tall);
        return new(c.X + 14 * scale, (c.H > 48 * scale ? c.Y + 14 * scale : c.MidY) - tall / 2, Math.Min(c.W - 22 * scale, 48 * scale), tall);
    }

    private static Box Wider(Box b, double by) => new(b.X - by, b.Y - by, b.W + 2 * by, b.H + 2 * by);
    private static double Shared(Box a, Box b) => Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    /// <summary>All of it: the controls of a window that get a number, each with its number and its place.</summary>
    /// <param name="old">What stands there now, so that it keeps its numbers. Empty: numbered from 1.</param>
    /// <param name="then">The read that the old ones were made from.</param>
    /// <param name="over">What other windows hide.</param>
    public static IReadOnlyList<NumberMark> Marks(ScreenState seen, IReadOnlyList<Display> screens, IReadOnlyList<NumberMark>? old = null, ScreenState? then = null, IReadOnlyList<Box>? over = null)
    {
        var chosen = NumberChoice.Of(seen, b => On(b, screens).Scale, over);
        while (true)
        {
            var numbers = NumberChoice.Numbers(chosen, seen.Bounds, old ?? [], then?.Bounds ?? default);
            var spots = Place([.. chosen.Select((c, i) => (numbers[i], c))], screens);
            // One that has no place must not leave a hole in the numbers. Each round is shorter than the one before.
            if (spots.All(s => s is not null)) return [.. chosen.Select((c, i) => new NumberMark(numbers[i], c, spots[i]!.Value))];
            chosen = [.. chosen.Where((_, i) => spots[i] is not null)];
        }
    }
}
