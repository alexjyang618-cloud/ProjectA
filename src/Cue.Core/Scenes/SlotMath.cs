namespace Cue.Core.Scenes;

/// <summary>
/// Turns slots and fractions into places. All boxes here are fractions of a monitor's work area (0 to 1) unless a name
/// says pixels. Monitor 0 is the main one.
/// </summary>
public static class SlotMath
{
    private const double Third = 1.0 / 3;
    /// <summary>More windows than this on one screen are too small to work in.</summary>
    public const int MostPerScreen = 6;

    public static Box Of(Slot slot) => slot switch
    {
        Slot.Left => new(0, 0, 0.5, 1),
        Slot.Right => new(0.5, 0, 0.5, 1),
        Slot.Top => new(0, 0, 1, 0.5),
        Slot.Bottom => new(0, 0.5, 1, 0.5),
        Slot.TopLeft => new(0, 0, 0.5, 0.5),
        Slot.TopRight => new(0.5, 0, 0.5, 0.5),
        Slot.BottomLeft => new(0, 0.5, 0.5, 0.5),
        Slot.BottomRight => new(0.5, 0.5, 0.5, 0.5),
        Slot.LeftThird => new(0, 0, Third, 1),
        Slot.MiddleThird => new(Third, 0, Third, 1),
        Slot.RightThird => new(2 * Third, 0, Third, 1),
        Slot.LeftWide => new(0, 0, 2 * Third, 1),
        Slot.RightWide => new(Third, 0, 2 * Third, 1),
        Slot.Center => new(0.15, 0.07, 0.7, 0.86),
        _ => new(0, 0, 1, 1),
    };

    /// <summary>A layout that looks good when nobody said where things go. The first box is the main one.</summary>
    public static IReadOnlyList<Box> Layout(int count) => count switch
    {
        <= 0 => [],
        1 => [Of(Slot.Full)],
        2 => [Of(Slot.Left), Of(Slot.Right)],
        3 => [Of(Slot.Left), Of(Slot.TopRight), Of(Slot.BottomRight)],
        4 => [Of(Slot.TopLeft), Of(Slot.TopRight), Of(Slot.BottomLeft), Of(Slot.BottomRight)],
        5 => [Of(Slot.TopLeft), Of(Slot.TopRight), new(0, 0.5, Third, 0.5), new(Third, 0.5, Third, 0.5), new(2 * Third, 0.5, Third, 0.5)],
        _ => [.. Enumerable.Range(0, count).Select(i => new Box(i % 3 * Third, i % MostPerScreen / 3 * 0.5, Third, 0.5))],
    };

    /// <summary>Layout over several monitors: up to four windows stay on the main one, more spread out evenly.</summary>
    public static IReadOnlyList<(int Monitor, Box Place)> Spread(int count, int monitors)
    {
        if (count <= 0) return [];
        var screens = count <= 4 ? 1 : Math.Clamp(monitors, 1, (count + 2) / 3);
        var all = new List<(int, Box)>(count);
        for (int m = 0, left = count; m < screens; m++)
        {
            var here = (left + screens - m - 1) / (screens - m);
            all.AddRange(Layout(here).Select(b => (m, b)));
            left -= here;
        }
        return all;
    }

    public static double Overlap(Box a, Box b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    /// <summary>Two windows would cover each other in a way that looks like a mistake. Touching edges are fine.</summary>
    public static bool Clash(Box a, Box b)
    {
        var smaller = Math.Min(a.W * a.H, b.W * b.H);
        return smaller > 0 && Overlap(a, b) > 0.05 * smaller;
    }

    /// <summary>
    /// Places for the wanted slots. Slots that do not clash are kept. A later clashing one moves to the best free space;
    /// when there is none, everything is laid out again, each window as near as possible to where it was wanted.
    /// </summary>
    public static IReadOnlyList<Box> Arrange(IReadOnlyList<Slot?> wanted)
    {
        var places = new Box?[wanted.Count];
        var taken = new List<Box>();
        for (int i = 0; i < wanted.Count; i++)
        {
            if (wanted[i] is not { } slot) continue;
            var box = Of(slot);
            if (taken.Any(t => Clash(t, box))) continue;
            places[i] = box;
            taken.Add(box);
        }
        var open = Enumerable.Range(0, wanted.Count).Where(i => places[i] is null).ToList();
        if (open.Count == 0) return [.. places.Select(p => p!.Value)];
        if (Fill(taken, open.Count) is { } free)
        {
            var order = Assign([.. open.Select(i => wanted[i])], free);
            for (int k = 0; k < open.Count; k++) places[open[k]] = free[order[k]];
            return [.. places.Select(p => p!.Value)];
        }
        var fresh = Layout(wanted.Count);
        var at = Assign(wanted, fresh);
        return [.. at.Select(i => fresh[i])];
    }

    /// <summary>
    /// Gives every item a Place. Items that have one keep it; the others get their slot, or a good free one on their
    /// monitor. Minimised items need none and never push others aside.
    /// </summary>
    public static IReadOnlyList<SceneItem> Arrange(IReadOnlyList<SceneItem> items, int monitors = 1)
    {
        var result = items.ToArray();
        var loose = Enumerable.Range(0, items.Count).Where(i => items[i].Place is null && !items[i].Minimized).ToList();
        if (loose.Count == 0) return result;
        // Nothing says where anything goes: use every screen.
        if (items.All(i => i.Place is null && i.Slot is null && i.Monitor == 0))
        {
            var spread = Spread(loose.Count, monitors);
            for (int k = 0; k < loose.Count; k++) result[loose[k]] = items[loose[k]] with { Monitor = spread[k].Monitor, Place = spread[k].Place };
            return result;
        }
        foreach (var screen in loose.GroupBy(i => items[i].Monitor))
        {
            var here = screen.ToList();
            var fixedOnes = items.Where(i => i.Monitor == screen.Key && !i.Minimized && i.Place is not null).Select(i => i.Place!.Value).ToList();
            IReadOnlyList<Box> boxes = fixedOnes.Count == 0
                ? Arrange([.. here.Select(i => items[i].Slot)])
                : here.All(i => items[i].Slot is not null) ? [.. here.Select(i => Of(items[i].Slot!.Value))] : Fill(fixedOnes, here.Count) ?? Layout(here.Count);
            for (int k = 0; k < here.Count; k++) result[here[k]] = items[here[k]] with { Place = boxes[k] };
        }
        return result;
    }

    /// <summary>The best 'count' places that clash with nothing taken and not with each other, biggest smallest window first; null when they do not fit.</summary>
    internal static IReadOnlyList<Box>? Fill(IReadOnlyList<Box> taken, int count)
    {
        if (taken.Count == 0) return Layout(count);
        if (count > MostPerScreen) return null;
        var free = Candidates.Where(c => !taken.Any(t => Clash(t, c))).ToList();
        IReadOnlyList<Box>? best = null;
        double bestScore = 0;
        var picked = new List<Box>();
        void Try(int from)
        {
            if (picked.Count == count)
            {
                // A wide and flat window is worth less than a tall one of the same size.
                var score = picked.Min(Worth) * 10 + picked.Sum(Worth);
                if (score > bestScore + 1e-9) { bestScore = score; best = [.. picked]; }
                return;
            }
            for (int i = from; i < free.Count; i++)
            {
                if (picked.Any(p => Clash(p, free[i]))) continue;
                picked.Add(free[i]);
                Try(i + 1);
                picked.RemoveAt(picked.Count - 1);
            }
        }
        Try(0);
        return best is null ? null : [.. best.OrderBy(b => Math.Round(b.X, 3)).ThenBy(b => b.Y)];
    }

    private static double Worth(Box b) => b.W * b.H * (b.W > 1.5 * b.H ? 0.9 : 1);

    private static readonly Box[] Candidates =
    [
        .. new[] { Slot.LeftWide, Slot.RightWide, Slot.Left, Slot.Right, Slot.Top, Slot.Bottom, Slot.LeftThird, Slot.MiddleThird, Slot.RightThird, Slot.TopLeft, Slot.TopRight, Slot.BottomLeft, Slot.BottomRight }.Select(Of),
        .. new[] { 0, Third, 2 * Third }.SelectMany(x => new[] { new Box(x, 0, Third, 0.5), new Box(x, 0.5, Third, 0.5) }),
    ];

    /// <summary>Which box each wanted slot gets, so that windows land as near as possible to where they were wanted.</summary>
    private static int[] Assign(IReadOnlyList<Slot?> wanted, IReadOnlyList<Box> boxes)
    {
        var n = Math.Min(wanted.Count, MostPerScreen);
        var best = Enumerable.Range(0, wanted.Count).ToArray();
        var bestCost = double.MaxValue;
        var now = new int[n];
        var used = new bool[n];
        double Cost(int item, int box)
        {
            // The order decides between equals, so the first window gets the main place.
            var order = 0.001 * Math.Abs(item - box);
            if (wanted[item] is not { } slot) return order;
            var w = Of(slot);
            return order + Math.Abs(w.MidX - boxes[box].MidX) + Math.Abs(w.MidY - boxes[box].MidY);
        }
        void Try(int item, double cost)
        {
            if (cost >= bestCost) return;
            if (item == n) { bestCost = cost; now.CopyTo(best, 0); return; }
            for (int b = 0; b < n; b++)
            {
                if (used[b]) continue;
                used[b] = true; now[item] = b;
                Try(item + 1, cost + Cost(item, b));
                used[b] = false;
            }
        }
        Try(0, 0);
        return best;
    }

    // ---- pixels ------------------------------------------------------------------------------------------------------

    /// <summary>A place on a monitor's work area in pixels, whole numbers, at least a usable size and never off the screen.</summary>
    public static Box ToPixels(Box place, Box work)
    {
        double x = Math.Round(work.X + place.X * work.W), y = Math.Round(work.Y + place.Y * work.H);
        double right = Math.Round(work.X + place.Right * work.W), bottom = Math.Round(work.Y + place.Bottom * work.H);
        return Inside(new Box(x, y, Math.Max(right - x, Math.Min(320, work.W)), Math.Max(bottom - y, Math.Min(240, work.H))), work);
    }

    /// <summary>Moves, and only if it must shrinks, a pixel box so that all of it is on the work area.</summary>
    public static Box Inside(Box b, Box work)
    {
        double w = Math.Min(b.W, work.W), h = Math.Min(b.H, work.H);
        return new(Math.Clamp(b.X, work.X, work.Right - w), Math.Clamp(b.Y, work.Y, work.Bottom - h), w, h);
    }

    /// <summary>A window frame in pixels as fractions of the work area, to four places so files stay readable.</summary>
    public static Box ToFraction(Box frame, Box work)
    {
        if (work.Empty) return Of(Slot.Full);
        double F(double v) => Math.Round(Math.Clamp(v, -1, 2), 4);
        double x = F((frame.X - work.X) / work.W), y = F((frame.Y - work.Y) / work.H);
        return new(x, y, Math.Round(F((frame.Right - work.X) / work.W) - x, 4), Math.Round(F((frame.Bottom - work.Y) / work.H) - y, 4));
    }

    /// <summary>The whole work area, as good as maximised.</summary>
    public static bool IsFull(Box place) => place is { X: <= 0.005, Y: <= 0.005, Right: >= 0.995, Bottom: >= 0.995 };

    /// <summary>The monitor to use for a saved index, and whether it is the one that was meant. A missing monitor falls back to the main one.</summary>
    public static (int Index, bool Meant) Monitor(int wanted, int connected) => wanted >= 0 && wanted < connected ? (wanted, true) : (0, false);
}
