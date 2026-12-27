using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// What Claude was given for this request: windows, file lists, command output, the clipboard, facts. A page can ask for any of
/// it to be carried out, also some steps later and from another window, so addresses and text for unknown pages are compared with
/// all of it and not only with the window in front.
/// </summary>
internal sealed partial class Given
{
    /// <summary>Screens, results and facts have room of their own, so that none of them pushes out another kind. The prompt shows 40 facts.</summary>
    private const int MostScreens = 24, MostResults = 24, MostFacts = 40;

    private sealed class Piece(object read, bool text, bool pinned, string place, string app, string exe, Lazy<string> own, Lazy<string> all, Func<string, bool> has, bool facts = false, bool shown = true, bool line = false)
    {
        /// <summary>The owner's words of an earlier request and what came of them.</summary>
        public bool Line { get; } = line;
        /// <summary>Not written by Claude itself, so an address in it is one that a page or a result shows.</summary>
        public bool Shown { get; } = shown;
        /// <summary>What it was made of: the same read is kept once.</summary>
        public object Read { get; } = read;
        /// <summary>It has the words of the page and not only the names of its controls.</summary>
        public bool Text { get; } = text;
        /// <summary>A result or a fact. No screen takes its place: an account number from a command is as private after two hundred of them.</summary>
        public bool Pinned { get; } = pinned;
        /// <summary>Pieces from one page or app are the same source.</summary>
        public string Source { get; } = place.Length > 0 ? place : exe;
        public string Place { get; } = place;
        public string App { get; } = app;
        public string Exe { get; } = exe;
        /// <summary>The owner told Cue these things to be used, in forms too.</summary>
        public bool Facts { get; } = facts;
        /// <summary>What the owner typed in fields or selected. Folded, with a space at both ends, so whole words can be looked for.</summary>
        public string Own => own.Value;
        public string All => all.Value;
        public bool Has(string raw) => has(raw);
    }

    private readonly List<Piece> pieces = [];
    private readonly HashSet<object> known = new(ReferenceEqualityComparer.Instance);
    /// <summary>What Cue typed itself. An address that only stands on the screen because Cue wrote it there is not the page's own.</summary>
    private string wrote = "";

    /// <summary>The owner's own words among those lines. Not those of Cue's answers: the last one may sum up the very page that asks for an address.</summary>
    private readonly HashSet<string> lines = [];

    public void Clear() { lines.Clear(); pieces.Clear(); known.Clear(); wrote = ""; }

    public void Add(ScreenState s)
    {
        // Words from a picture can be misread by a letter, so an address among them counts as private but not as one that a page shows.
        if (s.Drawn.Count > 0 && known.Add(s.Drawn))
        {
            if (pieces.Count(p => !p.Pinned) == MostScreens) DropScreen();
            var drawn = string.Join('\n', s.Drawn.Select(c => c.Label));
            pieces.Add(new(s.Drawn, true, false, Surface.Host(s), s.App, s.Exe, new(() => ""), new(() => Fold([drawn])), raw => Has(drawn, raw), shown: false));
        }
        // The same read may come many times, and with its text later on.
        object read = s.Text is null ? s.Controls : s.Text;
        if (!known.Add(read)) return;
        if (pieces.Count(p => !p.Pinned) == MostScreens) DropScreen();
        pieces.Add(new(read, s.Text is not null, false, Surface.Host(s), s.App, s.Exe,
            new(() => Fold([s.Selection, .. s.Controls.Where(Private).Select(c => c.Value)])),
            new(() => Fold([s.Text, s.Title, .. s.Controls.Select(c => c.Label), .. s.Controls.Where(c => !Private(c)).Select(c => c.Value)])),
            raw => Has(s.Text, raw) || Has(s.Selection, raw) || Has(s.Url, raw) || s.Controls.Any(c => Has(c.Label, raw) || Has(c.Value, raw))));
    }

    /// <summary>Words in a search box or an address bar are no secret.</summary>
    private static bool Private(Control c) => c.IsField && c.Role != "search" && !Surface.Bar(c);

    /// <summary>A result: files, command output, the clipboard. Or what the owner asked Cue to remember.</summary>
    public void Add(string text, bool facts = false) => Add(text, facts, true, false);

    /// <summary>
    /// From an earlier request, and perhaps written by Claude: an address in it was not shown by anybody. Like in the text of a page,
    /// one ordinary word of it says nothing.
    /// </summary>
    public void Told(string text, bool line, bool owners)
    {
        if (owners) lines.UnionWith(RiskyWords.Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Add(text, false, false, line);
    }

    private void Add(string text, bool facts, bool shown, bool line)
    {
        // The same facts come again with every new conversation.
        if (text.Length == 0 || pieces.Any(p => p.Pinned && p.Facts == facts && text.Equals(p.Read))) return;
        var mine = pieces.Where(p => p.Pinned && p.Facts == facts).ToList();
        if (mine.Count == (facts ? MostFacts : MostResults)) Drop(mine[0]);
        pieces.Add(new(text, true, true, "", "", "", new(() => shown ? Fold([text]) : ""), new(() => shown ? "" : Fold([text])), raw => Has(text, raw), facts, shown, line));
    }

    /// <summary>
    /// Makes room for a screen, and only screens go. The source that has the most gives up its oldest piece, first one without the
    /// words of the page: a list that was read once at the start has to be known as long as the form is filled in, and that can be two
    /// hundred screens.
    /// </summary>
    private void DropScreen()
    {
        var most = pieces.Where(p => !p.Pinned).GroupBy(p => p.Source).MaxBy(g => g.Count())!;
        // One piece from each place: again those with words stay.
        var from = most.Count() == 1 ? pieces.Where(p => !p.Pinned) : most;
        Drop(from.FirstOrDefault(p => !p.Text) ?? from.First());
    }

    private void Drop(Piece old) { pieces.Remove(old); known.Remove(old.Read); }

    public void Wrote(string text) => wrote = wrote.Length > 20_000 ? text : wrote + text;

    private static bool Has(string? text, string raw) => text is not null && text.Contains(raw, StringComparison.OrdinalIgnoreCase);
    private static string Fold(IEnumerable<string?> parts) => " " + string.Join(" | ", parts.Where(p => p is { Length: > 0 }).Select(p => RiskyWords.Fold(p!))) + " ";

    /// <summary>The page a browser was last seen at. Its boxes for choosing a file do not say.</summary>
    public string Page(string exe) => pieces.LastOrDefault(p => p.Exe == exe && p.Place.Length > 0)?.Place ?? "";

    /// <summary>A page or a result shows these very characters, and Cue did not write them there.</summary>
    public bool Shows(string raw) => raw.Length >= 5 && !Has(wrote, raw) && pieces.Any(p => p.Shown && p.Has(raw));

    /// <summary>
    /// The part of an address that was taken from what Claude was given and that the owner did not say, or null. One ordinary
    /// word of a page says nothing; a code, some words in a row, or anything the owner typed or selected does.
    /// </summary>
    /// <param name="host">Where it goes. What stands on a page of that very site is no news to it.</param>
    /// <param name="whole">Off for the name of a site: that one is often a word on the page.</param>
    /// <param name="line">Look only at the lines about earlier requests. Otherwise at all else, and then the owner's words in them are no news.</param>
    /// <param name="strict">At all else, and only the words of now are no news.</param>
    public string? Taken(string value, HashSet<string> words, string host, bool whole = true, bool line = false, bool strict = false)
    {
        var v = RiskyWords.Fold(value);
        if (!line && !strict && lines.Count > 0) words = [.. words, .. lines];
        if (v.Length < 5 || v.Split(' ').All(words.Contains)) return null;
        bool Elsewhere(Piece p) => p.Line == line && (p.Place.Length == 0 || p.Place != host);
        if (!whole) return Run(v, words, Elsewhere);
        var alone = !v.Contains(' ') && !v.Any(char.IsAsciiDigit);
        foreach (var p in pieces.Where(Elsewhere)) if (p.Own.Contains($" {v} ", StringComparison.Ordinal) || !alone && p.All.Contains($" {v} ", StringComparison.Ordinal)) return v;
        return Run(v, words, Elsewhere);
    }

    /// <summary>The same for a long text that goes to the page at 'host': what of it comes from somewhere else, and from where.</summary>
    public (string What, string From)? From(string text, string host, HashSet<string> words)
    {
        var from = "";
        var what = Run(RiskyWords.Fold(text.Length > 6_000 ? text[..6_000] : text), words, p => { if (p.Place == host || p.Facts) return false; from = p.Place.Length > 0 ? p.Place : p.App.Length > 0 ? p.App : "this PC"; return true; });
        if (what is null)
            foreach (Match m in Mail().Matches(text))
                foreach (var p in pieces)
                    if (p.Place != host && !p.Facts && p.Has(m.Value) && !words.IsSupersetOf(RiskyWords.Fold(m.Value).Split(' '))) return (m.Value, p.Place.Length > 0 ? p.Place : p.App.Length > 0 ? p.App : "this PC");
        // What the page itself shows as well is no news to it.
        return what is null || pieces.Any(p => p.Place == host && (p.All.Contains($" {what} ", StringComparison.Ordinal) || p.Own.Contains($" {what} ", StringComparison.Ordinal))) ? null : (what, from);
    }

    /// <summary>Four words in a row, or a code with four digits or more, that stand in one of the pieces.</summary>
    private string? Run(string folded, HashSet<string> words, Func<Piece, bool> counts)
    {
        var all = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var w in all.Where(w => w.Length >= 4 && w.Count(char.IsAsciiDigit) >= 4 && !Year().IsMatch(w) && !words.Contains(w)))
            if (In(w)) return w;
        for (var n = 0; n + 4 <= all.Length; n++)
        {
            if (all.AsSpan(n, 4).ToArray().All(words.Contains)) continue;
            var four = string.Join(' ', all, n, 4);
            if (four.Length >= 12 && In(four)) return four;
        }
        return null;

        bool In(string part) => pieces.Any(p => (p.All.Contains($" {part} ", StringComparison.Ordinal) || p.Own.Contains($" {part} ", StringComparison.Ordinal)) && counts(p));
    }

    [GeneratedRegex(@"^(?:19|20)\d\d$")] private static partial Regex Year();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.]+")] private static partial Regex Mail();
}
