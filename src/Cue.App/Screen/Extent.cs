using System.Text.RegularExpressions;
using Cue.Core;

namespace Cue.App.Screen;

/// <summary>One part of a window that scrolls up and down: where it is, how far it is scrolled, and how much of it shows at once (both in percent).</summary>
/// <param name="Element">The live UI Automation element.</param>
internal sealed record Part(Box Box, double At, double View, object? Element = null);

/// <summary>Whether what was read goes on beyond the edge. At: percent, null when only the edges are known.</summary>
/// <param name="Element">The part that scrolls. Null for a sheet.</param>
/// <param name="Sheet">The cells of a spreadsheet: its rows are counted, its scroll bar means nothing.</param>
internal sealed record Edges(Box Box, bool Below, bool Above, double? At, object? Element = null, bool Sheet = false);

/// <summary>Whether a table has columns beyond the right and the left edge. Null: not sure.</summary>
internal sealed record Sides(bool? Right, bool? Left);

/// <summary>
/// Notices that a list or page goes on where the window ends. A list of thirty with fourteen of them on screen looks complete to
/// Claude, and then the job is reported as done with half of it missing. The rules are plain and need no Windows; the questions to the
/// app are few, because every read pays for them.
/// </summary>
internal static partial class Extent
{
    /// <summary>The read waits this long for the answer after everything else is done. Without it nothing is said.</summary>
    public const int WaitMs = 40;
    /// <summary>Smaller parts are a box on the page, not the page.</summary>
    private const double Least = 0.1;

    public static Edges? Read(Uia uia, IReadOnlyList<Node> nodes, Node? page, Box frame, double scale, Func<bool> stop)
    {
        if (page is null && Sheet(nodes, frame, scale) is { } sheet) return sheet;
        var parts = new List<Part>();
        foreach (var node in Samples(nodes, page, frame))
            if (stop()) return null;
            else if (uia.ScrollsAround(node) is { } part && !parts.Any(p => p.Box == part.Box && p.At == part.At && p.View == part.View)) parts.Add(part);
        return Main(parts, nodes, frame) is { } main ? Of(main) : null;
    }

    /// <summary>
    /// The controls whose surroundings are looked at, four at most: the page, a large text, the middle one of the rows, and what stands
    /// nearest to the middle of the window. Looking for everything that scrolls would go through the whole page once more.
    /// </summary>
    public static IReadOnlyList<Node> Samples(IReadOnlyList<Node> nodes, Node? page, Box frame)
    {
        var area = page is null ? frame : Choose.Meet(page.Box, frame);
        bool In(Node n) => !n.Popup && !n.Page && !n.Box.Empty && n.Box.MidX > area.X && n.Box.MidX < area.Right && n.Box.MidY > area.Y && n.Box.MidY < area.Bottom;
        var inside = nodes.Where(In).ToList();
        var rows = inside.Where(n => n.Type is Kind.ListItem or Kind.DataItem).ToList();
        // A tree is most often the way to the list and not the list.
        if (rows.Count == 0) rows = [.. inside.Where(n => n.Type == Kind.TreeItem)];
        var found = new List<Node?>
        {
            page,
            inside.Where(n => n is { Texts: true, Type: Kind.Document or Kind.Edit } && Choose.Overlap(n.Box, frame) > Least * Choose.Area(frame)).MaxBy(n => Choose.Area(n.Box)),
            rows.ElementAtOrDefault(rows.Count / 2),
            inside.MinBy(n => Math.Abs(n.Box.MidX - area.MidX) + Math.Abs(n.Box.MidY - area.MidY)),
        };
        return [.. found.OfType<Node>().Distinct()];
    }

    /// <summary>
    /// The part that holds most of what was read, the larger one when two hold the same. A list of mails beside an open mail is the
    /// list; a small box on a page that scrolls is the page.
    /// </summary>
    public static Part? Main(IEnumerable<Part> parts, IReadOnlyList<Node> nodes, Box frame)
    {
        int Holds(Part p) => nodes.Count(n => !n.Popup && !n.Page && n.Box.MidX >= p.Box.X && n.Box.MidX <= p.Box.Right && n.Box.MidY >= p.Box.Y && n.Box.MidY <= p.Box.Bottom);
        return parts.Where(p => Choose.Overlap(p.Box, frame) > Least * Choose.Area(frame)).OrderByDescending(Holds).ThenByDescending(p => Choose.Area(p.Box)).FirstOrDefault();
    }

    /// <summary>One percent of a very long page is several screens, and of a short one a line. So it is counted in screens; a twentieth of one is only an edge.</summary>
    public static Edges? Of(Part p)
    {
        if (!(p.At is >= 0 and <= 100) || !(p.View is > 0 and <= 100)) return null;
        var rest = (100 - p.View) / p.View;
        return new(p.Box, (100 - p.At) / 100 * rest > 0.05, p.At / 100 * rest > 0.05, p.At, p.Element);
    }

    /// <summary>Where a window has to stand so that none of it hangs over the top or the bottom of its screen: moved, and only made lower when it is higher than the screen. Null: it stands well.</summary>
    public static Box? OnScreen(Box window, Box work)
    {
        if (window.Y >= work.Y - 2 && window.Bottom <= work.Bottom + 2) return null;
        var h = Math.Min(window.H, work.H);
        return new Box(window.X, Math.Clamp(window.Y, work.Y, work.Bottom - h), window.W, h);
    }

    // ---- scrolling by one page -------------------------------------------------------------------------------------

    /// <summary>
    /// How much of a page is shown twice. An eighth, and in a small window at least the height of a row and of the headings that some
    /// pages keep over their lists.
    /// </summary>
    /// <param name="cutFrom">Where the list of controls ended early: what is below that was not shown, so it does not count as seen.</param>
    public static double Overlap(Box part, double scale, double? cutFrom = null)
    {
        if (part.H <= 0) return 0.5;
        var twice = Math.Clamp(60 * scale / part.H, 0.125, 0.5);
        return cutFrom is { } y && y < part.Bottom ? Math.Min(twice + (part.Bottom - y) / part.H, 0.8) : twice;
    }

    private static double Screens(Part p) => p.At / 100 * (100 - p.View) / p.View;

    /// <summary>How many of its own heights the part has moved, also when it got longer meanwhile.</summary>
    public static double Moved(Part was, Part now) => Math.Abs(Screens(now) - Screens(was));

    /// <summary>The place, in percent, one page on from where it was. Now has the length to reckon with: some pages grow while they scroll.</summary>
    public static double Next(Part was, Part now, bool down, double overlap) =>
        now.View >= 100 ? 0 : Math.Clamp((Screens(was) + (down ? 1 : -1) * (1 - overlap)) * now.View / (100 - now.View) * 100, 0, 100);

    /// <summary>
    /// Turns the wheel over a sheet until the last row that was shown is the first one, or as near to that as notches allow.
    /// </summary>
    /// <param name="was">The rows that were shown; all: every row on screen before.</param>
    /// <param name="turn">Turns so many notches, positive is down, and says which rows are on screen then.</param>
    /// <returns>The rows at the end; the same as all when nothing moved, empty when they could not be read.</returns>
    public static List<int> PageSheet(List<int> was, List<int> all, bool down, int lines, Func<int, List<int>> turn, Func<bool> late)
    {
        var next = lines < 0 ? 1 : Math.Max(1, (Unfrozen(was).Count - 1) / Math.Max(1, lines));
        var (sent, now, back) = (0, all, false);
        while (next != 0)
        {
            var before = now;
            now = turn(down ? next : -next);
            sent += next;
            // It stands at its first or last row.
            if (now.Count == 0 || now.SequenceEqual(before) || late()) break;
            next = Correct(was, Shown(was, all, now, down), down, sent);
            // Once back is enough: ahead again would only go to and fro.
            if (back && next > 0 || sent + next <= 0) break;
            back |= next < 0;
        }
        return now;
    }

    /// <summary>When the list ended early before, it will on the next screen too. Going up, that is where the seam is.</summary>
    public static List<int> Shown(List<int> was, List<int> all, List<int> now, bool down) => !down && was.Count < all.Count ? [.. now.Take(was.Count)] : now;

    /// <summary>
    /// What is still to scroll in a sheet, in notches: ahead when most of what is on screen was there before, back (negative) when rows
    /// were passed over. 0: it is right as it is.
    /// </summary>
    /// <param name="sent">The notches turned so far.</param>
    public static int Correct(IReadOnlyList<int> was, IReadOnlyList<int> now, bool down, int sent)
    {
        // Going up is going down with the rows counted from the other end.
        static List<int> Up(IEnumerable<int> rows) => [.. rows.Select(r => -r).Reverse()];
        var (old, seen) = down ? (Unfrozen(was), Unfrozen(now)) : (Up(Unfrozen(was)), Up(Unfrozen(now)));
        if (old.Count == 0 || seen.Count == 0 || sent <= 0 || seen[^1] <= old[^1]) return 0;
        var each = Math.Max(1.0, (seen[^1] - old[^1]) / (double)sent);
        var last = seen.IndexOf(old[^1]);
        if (last < 0) return seen[0] <= old[^1] + 1 ? 0 : -(int)Math.Ceiling((seen[0] - old[^1]) / each);
        return last > seen.Count / 2 ? (int)(last / each) : 0;
    }

    /// <summary>Rows that were on neither screen, as far as their numbers tell: a filter hides some too.</summary>
    public static bool Skipped(IReadOnlyList<int> was, IReadOnlyList<int> now, bool down) => Correct(was, now, down, 1) < 0;

    /// <summary>The rows that move: not the headings that are frozen at the top.</summary>
    public static List<int> Unfrozen(IReadOnlyList<int> rows)
    {
        if (rows.Count < 2 || rows[0] != 1) return [.. rows];
        for (var i = 1; i < rows.Count; i++) if (rows[i] != rows[i - 1] + 1) return [.. rows.Skip(i)];
        return [.. rows];
    }

    private static List<(Node Node, int Row)> Cells(IReadOnlyList<Node> nodes) =>
        [.. nodes.Where(n => n is { Type: Kind.DataItem, Web: false, Values: true, Popup: false }).Select(n => (Node: n, Name: CellName().Match(n.Name)))
            .Where(c => c.Name.Success).Select(c => (c.Node, int.Parse(c.Name.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)))];

    /// <summary>The numbers of the rows of a sheet that are on screen, the first one first; only those above a height, when one is given.</summary>
    public static List<int> Rows(IReadOnlyList<Node> nodes, double? above = null) =>
        [.. Cells(nodes).GroupBy(c => c.Row).Where(r => above is not { } y || r.All(c => c.Node.Box.Y < y - 1)).Select(r => r.Key).Order()];

    [GeneratedRegex(@"^[A-Z]{1,3}([1-9]\d{0,6})$")] private static partial Regex CellName();

    /// <summary>
    /// A sheet can always be scrolled further, so its scroll bar says nothing about the list on it. The list goes on when it reaches
    /// the last rows on screen: at its end there are empty ones. Null: this is no sheet.
    /// </summary>
    public static Edges? Sheet(IReadOnlyList<Node> nodes, Box frame, double scale)
    {
        var cells = Cells(nodes);
        if (cells.Count < 4) return null;
        var rows = cells.Select(c => c.Row).Distinct().OrderDescending().ToList();
        var filled = cells.Where(c => c.Node.Value.Length > 0).ToList();
        // An app that leaves out empty cells has a filled one last, wherever that is. Below the grid are the tabs, the scroll bar and the status bar.
        var below = filled.Any(c => c.Row >= rows[Math.Min(1, rows.Count - 1)] && c.Node.Box.Bottom > frame.Bottom - 130 * scale);
        // With the first rows frozen, row 1 stays: then nothing is said about what is above.
        // Where it is scrolled to, of all the rows a sheet can have: tells one part of the list from the next. Frozen rows do not count.
        Box first = cells[0].Node.Box, last = cells[^1].Node.Box;
        var grid = new Box(first.X, first.Y, Math.Max(1, last.Right - first.X), Math.Max(1, last.Bottom - first.Y));
        return new(grid, below, filled.Count > 0 && rows[^1] > 1, 100.0 * (rows[0] - rows.Count) / 1_048_576, Sheet: true);
    }

    // ---- to the side -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Columns that are out of sight. Only for sheets and tables: a page that is a little too wide, or a row of pictures that can be
    /// pushed aside, is no list with something missing. Anything else is null, and then nothing is said.
    /// </summary>
    public static Sides? Across(Uia uia, IReadOnlyList<Node> nodes, Node? page, Box frame, double scale, Func<bool> stop)
    {
        if (page is null && Cells(nodes).Count >= 4) return Columns(nodes, frame, scale);
        var rows = TableRows(nodes, frame);
        return rows.Count == 0 || stop() || uia.SideOf(rows[rows.Count / 2]) is not { } part ? null : Across(part, rows, frame);
    }

    /// <summary>The rows of a table, or none when there are too few to be one.</summary>
    public static IReadOnlyList<Node> TableRows(IReadOnlyList<Node> nodes, Box frame)
    {
        var rows = nodes.Where(n => n is { Type: Kind.DataItem, Popup: false } && !n.Box.Empty && n.Box.Hits(frame)).ToList();
        return rows.Count < 4 ? [] : rows;
    }

    public static Sides? Across(Part part, IReadOnlyList<Node> rows, Box frame)
    {
        if (Choose.Overlap(part.Box, frame) <= Least * Choose.Area(frame) || rows.Count(n => n.Box.Hits(part.Box)) < 4) return null;
        // Below is right here: the same percents, only in the other direction.
        return Of(part) is { } ends ? new(ends.Below, ends.Above) : null;
    }

    /// <summary>
    /// A sheet can always be scrolled further to the side too. Its table goes on when the last column on screen holds something: where the
    /// table ends, there is an empty one beside it. One that ends exactly at the edge is copied once for nothing.
    /// </summary>
    public static Sides? Columns(IReadOnlyList<Node> nodes, Box frame, double scale)
    {
        static int Column(string name) => name.TakeWhile(char.IsAsciiLetterUpper).Aggregate(0, (n, c) => n * 26 + (c - 'A' + 1));
        var cells = Cells(nodes).Select(c => (c.Node, Column: Column(c.Node.Name))).ToList();
        var columns = cells.Select(c => c.Column).Distinct().Order().ToList();
        if (cells.Count < 4 || columns.Count < 2) return null;
        var last = cells.Where(c => c.Column == columns[^1] && c.Node.Value.Length > 0).ToList();
        bool? right = last.Count == 0 ? false
            // An app that leaves out empty cells always has a full one last. Then it only counts at the edge of the window, beside the scroll bar.
            : cells.Any(c => c.Node.Value.Length == 0) || last.Max(c => c.Node.Box.Right) > frame.Right - 60 * scale ? true : null;
        // With the first columns frozen, or some hidden, there is a gap, and it does not say which.
        bool? left = columns[0] > 1 ? true : columns[1] == 2 ? false : null;
        return new(right, left);
    }

    /// <summary>The first control with a name from this height on, in the part that scrolls.</summary>
    public static Node? First(IReadOnlyList<Node> nodes, Box part, double from) =>
        nodes.Where(n => !n.Popup && !n.Page && n.Name.Length > 0 && n.Box.Y >= from && n.Box.MidX > part.X && n.Box.MidX < part.Right).MinBy(n => (n.Box.Y, n.Box.X));

    public static bool StillThere(IEnumerable<Node> nodes, Node first) => nodes.Any(n => n.Type == first.Type && n.Name == first.Name && Math.Abs(n.Box.Y - first.Box.Y) < 4 && Math.Abs(n.Box.X - first.Box.X) < 4);

    /// <summary>The text that was read holds everything of the part that scrolls, so there is nothing to scroll for.</summary>
    public static bool Covers(PageText.Reach? text, Edges? edges) => text is not null && edges is not null
        && Choose.Overlap(text.Of, edges.Box) > 0.8 * Math.Max(Choose.Area(text.Of), Choose.Area(edges.Box)) && (!edges.Below || text.Below) && (!edges.Above || text.Above);
}
