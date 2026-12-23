using System.Globalization;
using System.Net;
using System.Text;

namespace Cue.App.Ui;

// The Markdown Claude writes in a card, read into a small tree. No WPF here, so it can be tested anywhere.
// It covers what answers use: headings, paragraphs, lists (nested, numbered, with boxes), bold, italic, struck, code,
// links, quotes, tables and rules. Anything else stays as the text it is. Raw HTML is never interpreted.

internal abstract record Span
{
    public sealed record Text(string Value) : Span;
    public sealed record Code(string Value) : Span;
    public sealed record Bold(IReadOnlyList<Span> Inside) : Span;
    public sealed record Italic(IReadOnlyList<Span> Inside) : Span;
    public sealed record Struck(IReadOnlyList<Span> Inside) : Span;
    public sealed record Link(IReadOnlyList<Span> Inside, string Url) : Span;
    public sealed record Break : Span;
}

internal enum Side { Left, Middle, Right }

internal abstract record Block
{
    public sealed record Heading(int Level, IReadOnlyList<Span> Words) : Block;
    public sealed record Paragraph(IReadOnlyList<Span> Words) : Block;
    /// <summary>Start is null for bullets.</summary>
    public sealed record List(int? Start, IReadOnlyList<ListItem> Items) : Block;
    public sealed record Code(string Language, string Text) : Block;
    public sealed record Quote(IReadOnlyList<Block> Inside) : Block;
    public sealed record Table(IReadOnlyList<Side> Sides, IReadOnlyList<IReadOnlyList<Span>> Head, IReadOnlyList<IReadOnlyList<IReadOnlyList<Span>>> Rows) : Block;
    public sealed record Rule : Block;
}

/// <summary>Box is null for a normal item, else whether a task is ticked.</summary>
internal sealed record ListItem(bool? Box, IReadOnlyList<Block> Inside);

internal static class Markdown
{
    private const int Most = 60_000, Deepest = 8;

    public static IReadOnlyList<Block> Read(string text)
    {
        if (text.Length > Most) text = text[..Most] + "\n\n(The rest was left out: the answer is too long to show.)";
        return Blocks(text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n'), 0);
    }

    // ---- blocks ----

    private static List<Block> Blocks(IReadOnlyList<string> lines, int depth)
    {
        var found = new List<Block>();
        var words = new List<string>();
        void EndParagraph()
        {
            if (words.Count > 0) found.Add(new Block.Paragraph(Spans(string.Join('\n', words))));
            words.Clear();
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var bare = line.Trim();
            if (bare.Length == 0) { EndParagraph(); continue; }
            if (Fence(line) is { } fence)
            {
                EndParagraph();
                var code = new List<string>();
                for (i++; i < lines.Count && !IsFenceEnd(lines[i], fence); i++) code.Add(Unindent(lines[i], fence.Indent));
                found.Add(new Block.Code(fence.Language, string.Join('\n', code)));
                continue;
            }
            if (Heading(bare) is { } heading) { EndParagraph(); found.Add(heading); continue; }
            if (IsRule(bare)) { EndParagraph(); found.Add(new Block.Rule()); continue; }
            if (bare[0] == '>' && depth < Deepest)
            {
                EndParagraph();
                var quote = new List<string>();
                for (; i < lines.Count && lines[i].TrimStart().StartsWith('>'); i++)
                {
                    var q = lines[i].TrimStart()[1..];
                    quote.Add(q.StartsWith(' ') ? q[1..] : q);
                }
                i--;
                found.Add(new Block.Quote(Blocks(quote, depth + 1)));
                continue;
            }
            if (i + 1 < lines.Count && line.Contains('|') && TableSides(lines[i + 1]) is { } sides && Cells(line).Count == sides.Count)
            {
                EndParagraph();
                var head = Cells(line);
                var rows = new List<IReadOnlyList<IReadOnlyList<Span>>>();
                for (i += 2; i < lines.Count && lines[i].Trim().Length > 0 && lines[i].Contains('|'); i++)
                {
                    var cells = Cells(lines[i]);
                    while (cells.Count < sides.Count) cells.Add("");
                    rows.Add([.. cells.Take(sides.Count).Select(c => Spans(c))]);
                }
                i--;
                found.Add(new Block.Table(sides, [.. head.Select(c => Spans(c))], rows));
                continue;
            }
            // A list may interrupt a paragraph; a number only when it is 1, so "2025. " at a line's start stays text.
            if (Marker(line) is { } mark && depth < Deepest && (words.Count == 0 || mark.Number is null or 1))
            {
                EndParagraph();
                found.Add(ReadList(lines, ref i, mark, depth));
                continue;
            }
            words.Add(line.TrimStart());
        }
        EndParagraph();
        return found;
    }

    private readonly record struct Mark(int Indent, int Body, int? Number, char Sign);

    private static Mark? Marker(string line)
    {
        var at = 0;
        while (at < line.Length && line[at] == ' ') at++;
        var from = at;
        if (at >= line.Length) return null;
        int? number = null;
        char sign;
        if (line[at] is '-' or '*' or '+' or '•') sign = line[at++];
        else
        {
            while (at < line.Length && at - from < 9 && char.IsAsciiDigit(line[at])) at++;
            if (at == from || at >= line.Length || line[at] is not ('.' or ')')) return null;
            number = int.Parse(line.AsSpan(from, at - from), CultureInfo.InvariantCulture);
            sign = line[at++];
        }
        if (at < line.Length && line[at] != ' ') return null;
        var body = at;
        while (body < line.Length && line[body] == ' ' && body - at < 4) body++;
        return new(from, Math.Max(body, at + 1), number, sign);
    }

    private static Block.List ReadList(IReadOnlyList<string> lines, ref int i, Mark first, int depth)
    {
        var items = new List<ListItem>();
        while (i < lines.Count && Marker(lines[i]) is { } mark && mark.Indent < first.Body && mark.Number is null == (first.Number is null))
        {
            var body = new List<string> { lines[i].Length > mark.Body ? lines[i][mark.Body..] : "" };
            var open = Fence(body[0]);
            for (i++; i < lines.Count; i++)
            {
                var line = lines[i];
                if (open is { } f) { if (IsFenceEnd(line, f)) open = null; body.Add(Unindent(line, mark.Body)); continue; }
                if (line.Trim().Length == 0)
                {
                    // A gap belongs to the item only when what follows is still indented under it or is the next item.
                    if (i + 1 < lines.Count && (Indent(lines[i + 1]) >= 2 && lines[i + 1].Trim().Length > 0 || Marker(lines[i + 1]) is not null)) { body.Add(""); continue; }
                    break;
                }
                if (Marker(line) is { } next && next.Indent < mark.Body && next.Indent <= mark.Indent + 1) break;
                if (Indent(line) == 0 && body[^1].Length == 0) break;
                if (Indent(line) == 0 && (Heading(line.Trim()) is not null || Fence(line) is not null || IsRule(line.Trim()))) break;
                body.Add(Unindent(line, mark.Body));
                open = Fence(body[^1]);
            }
            while (body.Count > 1 && body[^1].Length == 0) body.RemoveAt(body.Count - 1);
            bool? box = null;
            if (body[0].StartsWith("[ ] ", StringComparison.Ordinal)) box = false;
            else if (body[0].StartsWith("[x] ", StringComparison.OrdinalIgnoreCase)) box = true;
            if (box is not null) body[0] = body[0][4..];
            items.Add(new(box, Blocks(body, depth + 1)));
        }
        i--;
        return new(first.Number, items);
    }

    private static int Indent(string s) => s.Length - s.TrimStart(' ').Length;
    private static string Unindent(string s, int by) => s[Math.Min(by, Indent(s))..];

    private static (char Sign, int Length, int Indent, string Language)? Fence(string line)
    {
        var indent = Indent(line);
        var s = line[indent..];
        if (s.Length < 3 || s[0] is not ('`' or '~')) return null;
        var n = 0;
        while (n < s.Length && s[n] == s[0]) n++;
        if (n < 3 || (s[0] == '`' && s[n..].Contains('`'))) return null;
        return (s[0], n, indent, s[n..].Trim().Split(' ')[0]);
    }

    private static bool IsFenceEnd(string line, (char Sign, int Length, int Indent, string Language) f)
    {
        var s = line.Trim();
        return s.Length >= f.Length && s.All(c => c == f.Sign);
    }

    private static Block.Heading? Heading(string bare)
    {
        var n = 0;
        while (n < bare.Length && bare[n] == '#') n++;
        if (n is 0 or > 6 || (n < bare.Length && bare[n] != ' ')) return null;
        return new(n, Spans(bare[n..].Trim().TrimEnd('#').TrimEnd()));
    }

    private static bool IsRule(string bare)
    {
        var s = bare.Replace(" ", "");
        return s.Length >= 3 && s[0] is '-' or '*' or '_' && s.All(c => c == s[0]) && s.Length >= 3;
    }

    private static List<Side>? TableSides(string line)
    {
        if (!line.Contains('-')) return null;
        var sides = new List<Side>();
        foreach (var raw in Cells(line))
        {
            var c = raw.Trim();
            if (c.Length == 0 || c.Trim(':').Length == 0 || c.Trim(':').Any(x => x != '-')) return null;
            sides.Add((c[0] == ':', c[^1] == ':') switch { (true, true) => Side.Middle, (false, true) => Side.Right, _ => Side.Left });
        }
        return sides.Count == 0 || (sides.Count == 1 && !line.Contains('|')) ? null : sides;
    }

    /// <summary>The cells of a table row. A bar inside code or after a backslash is text.</summary>
    private static List<string> Cells(string line)
    {
        var s = line.Trim();
        if (s.StartsWith('|')) s = s[1..];
        var cells = new List<string>();
        var cell = new StringBuilder();
        var code = false;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '|') { cell.Append('|'); i++; continue; }
            if (s[i] == '`') code = !code;
            if (s[i] == '|' && !code) { cells.Add(cell.ToString().Trim()); cell.Clear(); continue; }
            cell.Append(s[i]);
        }
        if (cell.ToString().Trim().Length > 0 || !s.EndsWith('|')) cells.Add(cell.ToString().Trim());
        return cells;
    }

    // ---- words ----

    public static List<Span> Spans(string s, int depth = 0)
    {
        var found = new List<Span>();
        var text = new StringBuilder();
        void Flush()
        {
            if (text.Length == 0) return;
            found.Add(new Span.Text(WebUtility.HtmlDecode(text.ToString())));
            text.Clear();
        }
        for (var i = 0; i < s.Length;)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length && s[i + 1] != '\n' && (char.IsPunctuation(s[i + 1]) || char.IsSymbol(s[i + 1]))) { text.Append(s[i + 1]); i += 2; continue; }
            if (c == '\n' || (c == '\\' && i + 1 < s.Length && s[i + 1] == '\n'))
            {
                while (text.Length > 0 && text[^1] == ' ') text.Length--;
                Flush(); found.Add(new Span.Break()); i += c == '\n' ? 1 : 2; continue;
            }
            if (c == '<' && Tag(s, i, "<br>", "<br/>", "<br />") is var tag && tag > 0) { Flush(); found.Add(new Span.Break()); i += tag; continue; }
            if (c == '`')
            {
                var n = Run(s, i);
                var end = CodeEnd(s, i + n, n);
                if (end > 0)
                {
                    Flush();
                    var code = s[(i + n)..end].Replace('\n', ' ');
                    if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0) code = code[1..^1];
                    found.Add(new Span.Code(code)); i = end + n; continue;
                }
                text.Append(s, i, n); i += n; continue;
            }
            if (depth < Deepest)
            {
                var image = c == '!' && i + 1 < s.Length && s[i + 1] == '[';
                if ((c == '[' || image) && LinkAt(s, image ? i + 1 : i) is { } link)
                {
                    Flush();
                    var inside = Spans(link.Label, depth + 1);
                    if (inside.Count == 0) inside.Add(new Span.Text(link.Url));
                    found.Add(new Span.Link(inside, link.Url)); i = link.End; continue;
                }
                if (c is '*' or '_' or '~' && Emphasis(s, i, depth) is { } e) { Flush(); found.Add(e.Span); i = e.End; continue; }
            }
            if (c == '<' && s.IndexOf('>', i) is var close && close > 0 && IsUrl(s[(i + 1)..close])) { Flush(); found.Add(Plain(s[(i + 1)..close])); i = close + 1; continue; }
            if (c is 'h' && (i == 0 || !char.IsLetterOrDigit(s[i - 1])) && BareUrl(s, i) is { Length: > 0 } url) { Flush(); found.Add(Plain(url)); i += url.Length; continue; }
            text.Append(c); i++;
        }
        Flush();
        return found;
    }

    private static Span.Link Plain(string url) => new([new Span.Text(Shorter(url))], url);

    /// <summary>An address as a person would say it: without the scheme, and cut in the middle of a very long path.</summary>
    private static string Shorter(string url)
    {
        var s = url.Replace("https://", "").Replace("http://", "").Replace("mailto:", "").TrimEnd('/');
        if (s.StartsWith("www.", StringComparison.Ordinal)) s = s[4..];
        return s.Length <= 60 ? s : s[..40] + "..." + s[^14..];
    }

    private static int Tag(string s, int i, params string[] forms) =>
        forms.FirstOrDefault(f => string.Compare(s, i, f, 0, f.Length, StringComparison.OrdinalIgnoreCase) == 0)?.Length ?? 0;

    private static int Run(string s, int i) { var n = i; while (n < s.Length && s[n] == s[i]) n++; return n - i; }

    private static int CodeEnd(string s, int from, int ticks)
    {
        for (var i = from; i < s.Length;)
        {
            if (s[i] != '`') { i++; continue; }
            var n = Run(s, i);
            if (n == ticks) return i;
            i += n;
        }
        return -1;
    }

    private static (string Label, string Url, int End)? LinkAt(string s, int i)
    {
        var level = 0;
        var close = -1;
        for (var k = i; k < s.Length && k - i < 1000; k++)
        {
            if (s[k] == '\\') { k++; continue; }
            if (s[k] == '[') level++;
            else if (s[k] == ']' && --level == 0) { close = k; break; }
        }
        if (close < 0 || close + 1 >= s.Length || s[close + 1] != '(') return null;
        level = 0;
        for (var k = close + 1; k < s.Length && k - close < 4000; k++)
        {
            if (s[k] == '\n') return null;
            if (s[k] == '(') level++;
            else if (s[k] == ')' && --level == 0)
            {
                var url = s[(close + 2)..k].Trim();
                var title = url.IndexOf(" \"", StringComparison.Ordinal);
                if (title > 0) url = url[..title];
                url = url.Trim('<', '>', ' ');
                return url.Length == 0 ? null : (s[(i + 1)..close], url, k + 1);
            }
        }
        return null;
    }

    private static (Span Span, int End)? Emphasis(string s, int i, int depth)
    {
        var c = s[i];
        var run = Run(s, i);
        var n = c == '~' ? 2 : Math.Min(run, 2);
        if (c == '~' && run < 2) return null;
        var from = i + n;
        if (from >= s.Length || char.IsWhiteSpace(s[from])) return null;
        // An underscore or star inside a word is text: snake_case, 3*4.
        if (c != '~' && i > 0 && char.IsLetterOrDigit(s[i - 1]) && (c == '_' || char.IsLetterOrDigit(s[from]))) return null;
        var last = Math.Min(s.Length, from + 4000);
        for (var k = from + 1; k <= last - n; k++)
        {
            if (s[k] == '\\') { k++; continue; }
            if (s[k] == '`') { var t = Run(s, k); var end = CodeEnd(s, k + t, t); k = end > 0 ? end + t - 1 : k + t - 1; continue; }
            if (s[k] != c || char.IsWhiteSpace(s[k - 1])) continue;
            var closing = Run(s, k);
            if (closing < n || (n == 1 && closing == 2)) { k += closing - 1; continue; }
            var end2 = closing > n && n == 2 ? k + closing - n : k;       // "***both***": the inner star closes first
            if (c == '_' && end2 + n < s.Length && char.IsLetterOrDigit(s[end2 + n])) { k += closing - 1; continue; }
            var inside = Spans(s[from..end2], depth + 1);
            return (c == '~' ? new Span.Struck(inside) : n == 2 ? new Span.Bold(inside) : new Span.Italic(inside), end2 + n);
        }
        return null;
    }

    private static bool IsUrl(string s) => s.Length < 4000 && !s.Contains(' ') && (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase));

    private static string BareUrl(string s, int i)
    {
        if (string.CompareOrdinal(s, i, "http://", 0, 7) != 0 && string.CompareOrdinal(s, i, "https://", 0, 8) != 0) return "";
        var end = i;
        while (end < s.Length && !char.IsWhiteSpace(s[end]) && s[end] is not ('<' or '>' or '"' or '`' or '|')) end++;
        while (end > i && (s[end - 1] is '.' or ',' or ';' or ':' or '!' or '?' or '\'' or '*' or '_' || (s[end - 1] == ')' && s[i..end].Count(x => x == '(') < s[i..end].Count(x => x == ')')))) end--;
        var url = s[i..end];
        return url.Length > "https://".Length ? url : "";
    }

    // ---- out again: plain words and HTML for the clipboard ----

    /// <summary>The words without any signs, for counting reading time and for screen readers.</summary>
    public static string Words(IEnumerable<Span> spans) => string.Concat(spans.Select(s => s switch
    {
        Span.Text t => t.Value, Span.Code c => c.Value, Span.Break => " ",
        Span.Bold b => Words(b.Inside), Span.Italic b => Words(b.Inside), Span.Struck b => Words(b.Inside), Span.Link l => Words(l.Inside),
        _ => "",
    }));

    /// <summary>HTML for the clipboard, so a paste into Word or an email keeps headings, lists and tables.</summary>
    public static string Html(IReadOnlyList<Block> blocks)
    {
        var sb = new StringBuilder();
        foreach (var b in blocks) Html(sb, b);
        return sb.ToString();
    }

    private static void Html(StringBuilder sb, Block block)
    {
        switch (block)
        {
            case Block.Heading h: sb.Append($"<h{h.Level}>").Append(Html(h.Words)).Append($"</h{h.Level}>"); break;
            case Block.Paragraph p: sb.Append("<p>").Append(Html(p.Words)).Append("</p>"); break;
            case Block.Code c: sb.Append("<pre><code>").Append(WebUtility.HtmlEncode(c.Text)).Append("</code></pre>"); break;
            case Block.Quote q: sb.Append("<blockquote>").Append(Html(q.Inside)).Append("</blockquote>"); break;
            case Block.Rule: sb.Append("<hr>"); break;
            case Block.List l:
                sb.Append(l.Start is null ? "<ul>" : l.Start == 1 ? "<ol>" : $"<ol start=\"{l.Start}\">");
                foreach (var item in l.Items)
                {
                    sb.Append("<li>").Append(item.Box is null ? "" : item.Box.Value ? "&#9745; " : "&#9744; ");
                    // One paragraph in an item goes in bare, or Word puts a gap between all items.
                    foreach (var (r, n) in item.Inside.Select((r, n) => (r, n)))
                    {
                        if (n == 0 && r is Block.Paragraph only) sb.Append(Html(only.Words));
                        else Html(sb, r);
                    }
                    sb.Append("</li>");
                }
                sb.Append(l.Start is null ? "</ul>" : "</ol>");
                break;
            case Block.Table t:
                sb.Append("<table border=\"1\" cellspacing=\"0\" cellpadding=\"4\"><tr>");
                foreach (var h in t.Head) sb.Append("<th>").Append(Html(h)).Append("</th>");
                sb.Append("</tr>");
                foreach (var row in t.Rows)
                {
                    sb.Append("<tr>");
                    for (var i = 0; i < row.Count; i++) sb.Append(t.Sides[i] is Side.Right ? "<td align=\"right\">" : "<td>").Append(Html(row[i])).Append("</td>");
                    sb.Append("</tr>");
                }
                sb.Append("</table>");
                break;
        }
    }

    private static string Html(IEnumerable<Span> spans) => string.Concat(spans.Select(s => s switch
    {
        Span.Text t => WebUtility.HtmlEncode(t.Value),
        Span.Code c => "<code>" + WebUtility.HtmlEncode(c.Value) + "</code>",
        Span.Break => "<br>",
        Span.Bold b => "<b>" + Html(b.Inside) + "</b>",
        Span.Italic b => "<i>" + Html(b.Inside) + "</i>",
        Span.Struck b => "<s>" + Html(b.Inside) + "</s>",
        Span.Link l => Links.Safe(l.Url) is { } u ? $"<a href=\"{WebUtility.HtmlEncode(u)}\">{Html(l.Inside)}</a>" : Html(l.Inside),
        _ => "",
    }));
}

/// <summary>Which addresses a card may open. Card text can come from a web page, so only the web and mail pass.</summary>
internal static class Links
{
    /// <summary>The full address, or null for anything that is not http, https or mailto.</summary>
    public static string? Safe(string url)
    {
        if (!url.Contains(':') && url.Contains('.') && !url.StartsWith('/') && !url.StartsWith('\\')) url = "https://" + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto" ? u!.AbsoluteUri : null;
    }
}
