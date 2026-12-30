using Cue.Core.Language;

namespace Cue.Core.Look;

/// <summary>Which controls get a number, and whether a control is still the one that a number was put on. Only places and names, no Windows calls.</summary>
public static class NumberChoice
{
    /// <summary>More than this many nobody can read, and there would be no room for them.</summary>
    public const int Most = 150;
    /// <summary>No number is longer than three figures, and a list that has come to here is numbered anew.</summary>
    public const int Highest = 199;
    /// <summary>What is thinner than this is a splitter or a line, in units.</summary>
    private const double Least = 8;
    /// <summary>A control that has moved further than this is not taken for the same one, in pixels.</summary>
    private const double Far = 24;

    /// <summary>
    /// What can be pressed or typed into, in reading order: open menus first, then the window from top to bottom. Nameless ones too, because they
    /// are the ones that cannot be asked for in words.
    /// </summary>
    /// <param name="over">What other windows hide.</param>
    public static IReadOnlyList<Control> Of(ScreenState seen, Func<Box, double> scale, IReadOnlyList<Box>? over = null)
    {
        var menu = Menu(seen.Controls);
        var kept = new List<Control>();
        foreach (var c in seen.Controls)
        {
            // A click in the middle of a slider would move it there, and nobody means that.
            if (c.Role is Control.Words or "slider" || Math.Min(c.Box.W, c.Box.H) < Least * scale(c.Box)) continue;
            // The middle is what gets pressed, so it has to be in the window. Only a menu hangs over the edge.
            var inside = seen.Bounds.Empty || Holds(seen.Bounds, c.Box.MidX, c.Box.MidY);
            if (!inside && c.Role != "menuitem" && c.Box.Hits(seen.Bounds)) continue;
            // An open menu lies over the page.
            if (menu is { } open && c.Role != "menuitem" && Holds(open, c.Box.MidX, c.Box.MidY)) continue;
            // So can another window. A menu is on top of that one, too.
            if (over is not null && c.Role != "menuitem" && over.Any(o => Holds(o, c.Box.MidX, c.Box.MidY))) continue;
            var twin = kept.FindIndex(k => OneSpot(k, c) || c.Label.Length > 0 && Within(k.Box, c.Box) && Prompt.Same(k, k.Label, c, c.Label));
            if (twin < 0) kept.Add(c);
            else if (Better(c, kept[twin])) kept[twin] = c;
        }
        if (kept.Count <= Most) return kept;
        // A long list gives way before the buttons around it do, and its end before its beginning.
        return [.. kept.Select((c, i) => (c, i)).OrderBy(x => x.c.Role switch { "row" or "listitem" or "treeitem" => 2, "link" => 1, _ => 0 }).ThenBy(x => x.i).Take(Most).OrderBy(x => x.i).Select(x => x.c)];
    }

    /// <summary>The items of an open menu stand first on the list. Null: none is open.</summary>
    private static Box? Menu(IReadOnlyList<Control> controls)
    {
        var items = controls.TakeWhile(c => c.Role == "menuitem").Select(c => c.Box).ToList();
        if (items.Count < 2) return null;
        double x = items.Min(b => b.X), y = items.Min(b => b.Y);
        return new(x, y, items.Max(b => b.Right) - x, items.Max(b => b.Bottom) - y);
    }

    /// <summary>The smaller of the two lies in the other, for the most part. Two buttons of one name that only touch are two buttons.</summary>
    private static bool Within(Box a, Box b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y)) >= 0.6 * Math.Min(a.W * a.H, b.W * b.H);

    /// <summary>A click in the middle of either lands on the same place.</summary>
    private static bool OneSpot(Control a, Control b) =>
        Math.Abs(a.Box.MidX - b.Box.MidX) <= 4 && Math.Abs(a.Box.MidY - b.Box.MidY) <= 4 && Math.Min(a.Box.W, b.Box.W) >= 0.7 * Math.Max(a.Box.W, b.Box.W) && Math.Min(a.Box.H, b.Box.H) >= 0.7 * Math.Max(a.Box.H, b.Box.H);

    /// <summary>Of two on one place the field tells best what a press does, and then the one with a name.</summary>
    private static bool Better(Control a, Control b) => a.IsField != b.IsField ? a.IsField : a.Label.Length > 0 && b.Label.Length == 0;

    private static bool Holds(Box a, double x, double y) => x >= a.X && x < a.Right && y >= a.Y && y < a.Bottom;

    /// <summary>The same role, the same name, and about the same place in the window.</summary>
    public static bool Is(Control was, Box then, Control c, Box now) =>
        was.Role == c.Role && was.Label == c.Label
        && Math.Abs(c.Box.MidX - now.X - (was.Box.MidX - then.X)) < Math.Min(Far, Math.Max(3, Math.Min(was.Box.W, c.Box.W) / 2))
        && Math.Abs(c.Box.MidY - now.Y - (was.Box.MidY - then.Y)) < Math.Min(Far, Math.Max(3, Math.Min(was.Box.H, c.Box.H) / 2));

    /// <summary>The control that a number stands on, in a newer read. Null: it is not there any more, and nothing else may be pressed for it.</summary>
    /// <param name="then">The read that the number was put up from.</param>
    public static Control? Find(Control was, ScreenState then, ScreenState now)
    {
        if (now.Handle != then.Handle || now.Blocked) return null;
        double Off(Control c) => Math.Abs(c.Box.MidX - now.Bounds.X - (was.Box.MidX - then.Bounds.X)) + Math.Abs(c.Box.MidY - now.Bounds.Y - (was.Box.MidY - then.Bounds.Y));
        return now.Controls.Where(c => Is(was, then.Bounds, c, now.Bounds)).MinBy(Off);
    }

    /// <summary>
    /// The numbers for a newer read. What stands where it stood keeps its number: the owner may be about to say it. What is new gets the next
    /// ones. When most of the old ones are gone it is another page, and all are numbered from 1.
    /// </summary>
    public static IReadOnlyList<int> Numbers(IReadOnlyList<Control> chosen, Box now, IReadOnlyList<NumberMark> old, Box then)
    {
        IReadOnlyList<int> anew = [.. Enumerable.Range(1, chosen.Count)];
        if (old.Count == 0) return anew;
        var left = old.ToList();
        var kept = new int[chosen.Count];
        for (var i = 0; i < chosen.Count; i++)
        {
            var at = left.FindIndex(m => Is(m.Control, then, chosen[i], now));
            if (at < 0) continue;
            kept[i] = left[at].N;
            left.RemoveAt(at);
        }
        if (left.Count * 2 > old.Count) return anew;
        var next = old.Max(m => m.N);
        for (var i = 0; i < kept.Length; i++) if (kept[i] == 0) kept[i] = ++next;
        return next > Highest ? anew : kept;
    }
}
