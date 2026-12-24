using System.Text.RegularExpressions;
using Cue.Core;

namespace Cue.App.Screen;

/// <summary>One part of a window that scrolls up and down: where it is, how far it is scrolled, and how much of it shows at once (both in percent).</summary>
internal sealed record Part(Box Box, double At, double View);

/// <summary>Whether what was read goes on beyond the edge. At: percent, null when only the edges are known.</summary>
internal sealed record Edges(Box Box, bool Below, bool Above, double? At);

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
            else if (uia.ScrollsAround(node) is { } part && !parts.Contains(part)) parts.Add(part);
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
        return new(p.Box, (100 - p.At) / 100 * rest > 0.05, p.At / 100 * rest > 0.05, p.At);
    }

    [GeneratedRegex(@"^[A-Z]{1,3}([1-9]\d{0,6})$")] private static partial Regex CellName();

    /// <summary>
    /// A sheet can always be scrolled further, so its scroll bar says nothing about the list on it. The list goes on when it reaches
    /// the last rows on screen: at its end there are empty ones. Null: this is no sheet.
    /// </summary>
    public static Edges? Sheet(IReadOnlyList<Node> nodes, Box frame, double scale)
    {
        var cells = nodes.Where(n => n is { Type: Kind.DataItem, Web: false, Values: true, Popup: false }).Select(n => (Node: n, Name: CellName().Match(n.Name)))
            .Where(c => c.Name.Success).Select(c => (c.Node, Row: int.Parse(c.Name.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))).ToList();
        if (cells.Count < 4) return null;
        var rows = cells.Select(c => c.Row).Distinct().OrderDescending().ToList();
        var filled = cells.Where(c => c.Node.Value.Length > 0).ToList();
        // An app that leaves out empty cells has a filled one last, wherever that is. Below the grid are the tabs, the scroll bar and the status bar.
        var below = filled.Any(c => c.Row >= rows[Math.Min(1, rows.Count - 1)] && c.Node.Box.Bottom > frame.Bottom - 130 * scale);
        // With the first rows frozen, row 1 stays: then nothing is said about what is above.
        return new(frame, below, filled.Count > 0 && rows[^1] > 1, null);
    }

    /// <summary>The text that was read holds everything of the part that scrolls, so there is nothing to scroll for.</summary>
    public static bool Covers(PageText.Reach? text, Edges? edges) => text is not null && edges is not null
        && Choose.Overlap(text.Of, edges.Box) > 0.8 * Math.Max(Choose.Area(text.Of), Choose.Area(edges.Box)) && (!edges.Below || text.Below) && (!edges.Above || text.Above);
}
