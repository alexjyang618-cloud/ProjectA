using System.Text;
using Cue.Core;
using Interop.UIAutomationClient;

namespace Cue.App.Screen;

/// <summary>
/// What a window says: first what is on screen, then what follows further down, so "summarize this" works without
/// scrolling. The marks tell Claude which is which.
/// </summary>
internal static class PageText
{
    public const int Most = 12_000, SelectionMost = 12_000;
    public const string OnlyDrawn = "[This page is drawn as a picture, so its words are missing here. Selected words can be read: after key ctrl+a, read gives all of them.]\n";
    public const string Recognised = "[This page is drawn as a picture. The words that show now were recognised and are listed with the controls. After key ctrl+a, read gives the whole text.]\n";
    public const string Below = "\n\n[Further down, not on screen now:]\n", Above = "\n\n[Further up, not on screen now:]\n";

    /// <summary>Whose text was read, and whether it holds everything below and above what is on screen, too.</summary>
    /// <param name="End">Where the document's own text ends in what was read. 0 for web pages.</param>
    public sealed record Reach(Box Of, bool Below, bool Above, int End = 0);

    /// <summary>The selected text, or null. Never from a password field.</summary>
    public static string? Selection(Node? node)
    {
        if (node is null || node.Password || Uia.Pattern<IUIAutomationTextPattern>(node.Element, UIA_PatternIds.UIA_TextPatternId) is not { } text) return null;
        try
        {
            var ranges = text.GetSelection();
            var sb = new StringBuilder();
            for (int i = 0; i < Math.Min(ranges?.Length ?? 0, 20) && sb.Length <= SelectionMost; i++)
            {
                var part = ranges!.GetElement(i).GetText(SelectionMost + 1);
                if (string.IsNullOrEmpty(part)) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(part);
            }
            if (sb.Length == 0) return null;
            var all = Choose.Tidy(sb.ToString(), SelectionMost);
            return all.Length == 0 ? null : sb.Length > SelectionMost ? all + "\n[The selection goes on.]" : all;
        }
        catch (Exception e) when (Uia.Known(e)) { return null; }
    }

    /// <param name="written">Everything that is written in the window, when it came with the controls.</param>
    /// <param name="parts">The parts of the page that show, when it was read in parts.</param>
    public static string Read(Uia uia, IUIAutomationElement? root, IReadOnlyList<IUIAutomationElement> popups, IReadOnlyList<Node> nodes, Node? page, Node? focus, Box frame, Func<bool> stop, out Reach? reach, IReadOnlyList<(string Text, Box Box, object Element)>? written = null, IReadOnlyList<object>? parts = null)
    {
        reach = null;
        var sb = new StringBuilder();
        foreach (var popup in popups)
        {
            if (stop()) break;
            Add(sb, Choose.Join(uia.Pieces(popup, false, 300).Select(p => (p.Text, p.Box)), 3000));
        }
        if (page is not null && !stop() && Page(uia, page, parts, Most - sb.Length, stop) is { Text.Length: >= 40 } found) { reach = found.Reach; return Add(sb, found.Text); }

        // An editor, a document, a terminal: the part that knows its own text.
        var own = nodes.Where(n => n is { Texts: true, Password: false, Page: false } && n.Type is Kind.Document or Kind.Edit or Kind.Text or Kind.Custom or Kind.Pane
                && Choose.Overlap(n.Box, frame) > 0.12 * Choose.Area(frame))
            .OrderByDescending(n => Choose.Overlap(n.Box, frame)).Take(2).ToList();
        if (focus is { Texts: true, Password: false, Page: false } && own.Count == 0) own.Add(focus);
        foreach (var n in own)
        {
            if (stop()) break;
            var (text, whole) = Own(n, Most - sb.Length);
            reach ??= whole;
            Add(sb, text);
        }
        if (reach is not null) reach = reach with { End = Math.Min(sb.Length, Most) };
        // Then everything else that is written in the window.
        if (sb.Length < Most - 500 && root is not null && !stop())
            Add(sb, Choose.Join((written?.Take(1200) ?? uia.Pieces(root, false, 1200)).Select(p => (p.Text, p.Box)), Math.Min(Most - sb.Length, own.Count > 0 && sb.Length > 200 ? 1500 : Most)));
        return Choose.Cut(sb.ToString(), Most);
    }

    private static string Add(StringBuilder sb, string text)
    {
        if (text.Length > 0) { if (sb.Length > 0) sb.Append("\n\n"); sb.Append(text); }
        return Choose.Cut(sb.ToString(), Most);
    }

    /// <summary>A web page: its visible pieces of text, then the text after the last of them, then the text before the first.</summary>
    private static (string Text, Reach? Reach) Page(Uia uia, Node page, IReadOnlyList<object>? parts, int most, Func<bool> stop)
    {
        var pieces = parts is null ? uia.Pieces(page.Element!, true, 1500) : uia.Pieces(parts, 1500);
        var text = Choose.Join(pieces.Select(p => (p.Text, p.Box)), most);
        if (pieces.Count == 0 || stop() || Uia.Pattern<IUIAutomationTextPattern>(page.Element, UIA_PatternIds.UIA_TextPatternId) is not { } pattern) return (text, null);
        // The last visible piece in the page's own order may be a cookie banner at the very end. The article before it goes on.
        (text, var below) = Beyond(text, most, Below, room => Longest(Enumerable.Range(1, Math.Min(10, pieces.Count)).Select(i => pieces[^i].Element), 0, piece =>
        {
            var range = pattern.DocumentRange;
            var last = pattern.RangeFromChild((IUIAutomationElement)piece);
            range.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, last, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
            return range.GetText(room);
        }, stop));
        if (stop()) return (text, null);
        // The first may be a header that stays in place while the page scrolls under it.
        (text, var above) = Beyond(text, most, Above, room => Longest(pieces.Take(8).Select(p => p.Element), 200, piece =>
        {
            var range = pattern.DocumentRange;
            var first = pattern.RangeFromChild((IUIAutomationElement)piece);
            range.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, first, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
            return range.GetText(room);
        }, stop));
        return (text, new(page.Box, below, above));
    }

    /// <summary>The first answer longer than a line or two, or nothing. A piece inside a frame has no place in the outer page and is passed over.</summary>
    private static string Longest(IEnumerable<object> pieces, int least, Func<object, string?> ask, Func<bool> stop)
    {
        var best = "";
        foreach (var piece in pieces)
        {
            if (stop()) break;
            string found;
            try { found = ask(piece) ?? ""; } catch (Exception e) when (Uia.Known(e)) { if (Uia.TimedOut(e)) break; continue; }
            if (found.Length > best.Length) best = found;
            if (best.Length > 200) return best;
        }
        return best.Length >= least ? best : "";
    }

    /// <returns>All: something was there, and it was added to its end.</returns>
    private static (string Text, bool All) Beyond(string text, int most, string mark, Func<int, string?> ask)
    {
        var room = most - text.Length - mark.Length;
        if (room < 300) return (text, false);
        try
        {
            var found = ask(room) ?? "";
            var more = Choose.Tidy(found, room).Trim('\n', ' ');
            return more.Length < 3 ? (text, false) : (text + mark + more, found.Length < room);
        }
        catch (Exception e) when (Uia.Known(e)) { return (text, false); }
    }

    /// <summary>The start of what a field holds, asked in the other way: as text and not as a value.</summary>
    public static string InField(Node field) => field.Password || !field.Texts ? "" : Own(field, 2000).Text;

    /// <summary>
    /// The few characters right before the cursor, or before what is selected. "" when the text begins there, null when the app does not say.
    /// </summary>
    public static string? BeforeCursor(Node field, int most)
    {
        if (field.Password || Uia.Pattern<IUIAutomationTextPattern>(field.Element, UIA_PatternIds.UIA_TextPatternId) is not { } text) return null;
        try
        {
            if (text.GetSelection() is not { Length: 1 } ranges) return null;
            var range = ranges.GetElement(0).Clone();
            range.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, range, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
            var moved = range.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, TextUnit.TextUnit_Character, -most);
            if (moved == 0) return "";
            var before = range.GetText(2 * most);
            // It went back over something that has no letters, such as a picture: that says nothing.
            return string.IsNullOrEmpty(before) ? null : before;
        }
        catch (Exception e) when (Uia.Known(e)) { return null; }
    }

    /// <summary>A document's own text: all of it when it is short, else what is on screen and then what follows.</summary>
    private static (string Text, Reach? Reach) Own(Node node, int most)
    {
        if (most < 100) return ("", null);
        if (Uia.Pattern<IUIAutomationTextPattern>(node.Element, UIA_PatternIds.UIA_TextPatternId) is not { } pattern) return (Choose.Tidy(node.Value, most), null);
        try
        {
            var all = pattern.DocumentRange.GetText(most + 1) ?? "";
            if (all.Length <= most) return (Choose.Tidy(all, most), new(node.Box, true, true));
            var ranges = pattern.GetVisibleRanges();
            var sb = new StringBuilder();
            IUIAutomationTextRange? last = null;
            for (int i = 0; i < Math.Min(ranges?.Length ?? 0, 200) && sb.Length < most; i++)
            {
                last = ranges!.GetElement(i);
                sb.Append(last.GetText(most - sb.Length));
                if (sb.Length > 0 && sb[^1] is not ('\n' or '\r')) sb.Append('\n');
            }
            if (sb.Length == 0 || last is null) return (Choose.Tidy(all, most), null);
            var (text, below) = Beyond(Choose.Tidy(sb.ToString(), most), most, Below, room =>
            {
                var range = pattern.DocumentRange;
                range.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, last, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
                return range.GetText(room);
            });
            return (text, new(node.Box, below, false));
        }
        catch (Exception e) when (Uia.Known(e)) { return ("", null); }
    }
}
