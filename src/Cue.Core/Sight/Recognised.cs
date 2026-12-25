using System.Text;
using Cue.Core.Language;

namespace Cue.Core.Sight;

/// <summary>One word that text recognition found, with its place on the screen.</summary>
public readonly record struct Word(string Text, Box Box);

/// <summary>
/// What becomes of the lines that text recognition found in a picture of a window: which of them Claude is shown, and whether one of them is
/// still there when it is to be clicked. No Windows calls in here.
/// </summary>
public static class Recognised
{
    /// <summary>A page of a document has about 45 lines and 3,500 letters.</summary>
    public const int MostLines = 120, MostLetters = 5_000, MostLine = 200;

    /// <param name="Cut">There were more lines than Claude is shown.</param>
    public sealed record Kept(IReadOnlyList<(string Text, Box Box)> Lines, bool Cut) { public static readonly Kept Nothing = new([], false); }

    /// <summary>The lines worth showing, in reading order: not what the app has told already, and nothing beside the word "Password".</summary>
    /// <param name="secret">Places whose content is private. They are painted over in the picture too.</param>
    public static Kept Keep(IReadOnlyList<IReadOnlyList<Word>> lines, IReadOnlyList<Told> told, IReadOnlyList<Box> secret, Box window)
    {
        var known = told.Where(t => Thin.Speaks(t, window)).Select(t => t.Box).ToList();
        var pieces = new List<(string Text, Box Box)>();
        foreach (var line in lines)
            foreach (var words in Apart([.. line.Where(w => !w.Box.Empty && w.Text.Length > 0 && !secret.Any(s => s.Hits(w.Box)))]))
            {
                var box = Around(words);
                var text = Clean.Line(string.Join(' ', words.Select(w => w.Text)), MostLine);
                if (Says(text) && !known.Any(k => Holds(k, box))) pieces.Add((text, box));
            }
        var kept = new List<(string Text, Box Box)>();
        var letters = 0;
        var open = WithoutSecrets(InOrder(pieces));
        foreach (var piece in open)
        {
            if (kept.Count == MostLines || (letters += piece.Text.Length) > MostLetters) return new(kept, true);
            kept.Add(piece);
        }
        return new(kept, false);
    }

    /// <summary>Two buttons side by side come as one line. A gap as wide as the line is high is no space between words.</summary>
    private static IEnumerable<IReadOnlyList<Word>> Apart(IReadOnlyList<Word> line)
    {
        if (line.Count == 0) yield break;
        var high = line.Max(w => w.Box.H);
        var part = new List<Word>();
        foreach (var w in line.OrderBy(w => w.Box.X))
        {
            if (part.Count > 0 && w.Box.X - part[^1].Box.Right > high) { yield return part; part = []; }
            part.Add(w);
        }
        yield return part;
    }

    private static Box Around(IReadOnlyList<Word> words)
    {
        double x = words.Min(w => w.Box.X), y = words.Min(w => w.Box.Y);
        return new(x, y, words.Max(w => w.Box.Right) - x, words.Max(w => w.Box.Bottom) - y);
    }

    private static bool Holds(Box a, Box b) => b.MidX >= a.X && b.MidX <= a.Right && b.MidY >= a.Y && b.MidY <= a.Bottom;

    /// <summary>Icons come out as single letters, and the dots of a hidden password as "oooooo".</summary>
    private static bool Says(string text)
    {
        var all = text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToList();
        return all.Count == 1 ? text.Length == 1 && char.IsAsciiDigit(text[0]) : all.Count > 1 && !(all.Count >= 4 && all.Distinct().Count() == 1 && char.IsLetter(all[0]));
    }

    /// <summary>Top to bottom, and left to right where two stand on one height.</summary>
    private static List<(string Text, Box Box)> InOrder(List<(string Text, Box Box)> pieces)
    {
        var output = new List<(string Text, Box Box)>(pieces.Count);
        var row = new List<(string Text, Box Box)>();
        foreach (var p in pieces.OrderBy(p => p.Box.MidY))
        {
            if (row.Count > 0 && p.Box.MidY - row[0].Box.MidY > 0.5 * Math.Min(p.Box.H, row[0].Box.H)) { output.AddRange(row.OrderBy(r => r.Box.X)); row.Clear(); }
            row.Add(p);
        }
        output.AddRange(row.OrderBy(r => r.Box.X));
        return output;
    }

    /// <summary>
    /// An app that draws its own fields does not say which one is for the password. So what stands behind, right of or right below a short
    /// "Password", "PIN" or "Card number" is left out: it may be shown in the clear.
    /// </summary>
    private static IEnumerable<(string Text, Box Box)> WithoutSecrets(IReadOnlyList<(string Text, Box Box)> lines)
    {
        var names = lines.Where(l => NamesSecret(l.Text)).Select(l => l.Box).ToList();
        foreach (var (text, box) in lines)
        {
            if (NamesSecret(text)) { yield return (text, box); continue; }
            // "Password: hunter2", "PIN 4711"
            if (NameBefore(text) is var end and > 0) { yield return (text[..end], box with { W = box.W * end / text.Length }); continue; }
            if (names.Any(n => Beside(n, box) || Below(n, box))) continue;
            yield return (text, box);
        }

        static bool Beside(Box name, Box b) => b.X >= name.Right && b.X - name.Right < 20 * name.H && Math.Abs(b.MidY - name.MidY) < 0.8 * Math.Max(name.H, b.H);
        static bool Below(Box name, Box b) => b.Y >= name.MidY && b.MidY - name.MidY < 3.5 * name.H && b.X < name.X + 6 * name.H && b.Right > name.X;
    }

    /// <summary>How much of the line is the name of such a field, when its content seems to stand right behind it. 0: it is none.</summary>
    private static int NameBefore(string text)
    {
        for (var end = text.IndexOf(' '); end is > 0 and < 40; end = text.IndexOf(' ', end + 1))
            if (NamesSecret(text[..end])) return text[end - 1] == ':' || text[end..].Any(c => !char.IsLetter(c) && c is not (' ' or '.' or ',' or '?' or '!' or '\'' or '’')) ? end : 0;
        return 0;
    }

    /// <summary>The name of a field that holds something private: "New password", and not "Pin to taskbar" or "Forgot password?".</summary>
    internal static bool NamesSecret(string text)
    {
        var words = RiskyWords.Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count > 1 && words[^1] is "required" or "optional") words.RemoveAt(words.Count - 1);
        if (words.Count is 0 or > 4 || words[0] is "forgot" or "forgotten" or "reset" or "change" or "show" or "hide" or "save" or "remember" or "manage") return false;
        return Private(words) && (words.Count == 1 || !Private(words[..^1]));

        static bool Private(List<string> name) => new Control(0, "field", string.Join(' ', name), default) is var field && (Surface.Password(field) || Surface.Sensitive(field));
    }

    // ---- is it still there -----------------------------------------------------------------------------------------

    /// <summary>
    /// The place of a line that was shown before, in a new picture of the spot around it. Null: it is not there, so nothing may be clicked.
    /// Nearest first, when the same words stand there twice.
    /// </summary>
    public static Box? Still(string text, Box was, IReadOnlyList<IReadOnlyList<Word>> now)
    {
        Box? best = null;
        var near = double.MaxValue;
        foreach (var line in now)
        {
            var words = line.OrderBy(w => w.Box.X).ToList();
            // The new picture may cut the line at other gaps, so any run of its words can be it.
            for (var from = 0; from < words.Count; from++)
                for (var to = from; to < words.Count && to - from < 60; to++)
                {
                    var run = words.GetRange(from, to - from + 1);
                    if (!Same(text, string.Join(' ', run.Select(w => w.Text)))) continue;
                    var box = Around(run);
                    // Further away is another line, or the page has scrolled.
                    if (Math.Abs(box.MidY - was.MidY) > 1.2 * was.H || Math.Abs(box.MidX - was.MidX) > Math.Max(3 * was.H, 0.1 * was.W)) continue;
                    var far = Math.Abs(box.MidX - was.MidX) + Math.Abs(box.MidY - was.MidY);
                    if (far < near) (near, best) = (far, box);
                }
        }
        return best;
    }

    /// <summary>
    /// The same words, as two readings of one line can differ: "Insert" and "lnsert". Rather too strict: a line that is not found is asked for
    /// again, and a wrong one is clicked. So a number has to be the same number, and beyond letters that look alike only "c" for "e" or "o"
    /// passes, once in a long word and once for twelve letters: "Joe" and "Jon", "now" and "not", vendor A and B are not one line.
    /// </summary>
    public static bool Same(string a, string b)
    {
        string x = Key(a), y = Key(b);
        if (!Numbers(a).SequenceEqual(Numbers(b))) return false;
        if (x == y) return x.Length > 0;
        if (x.Length != y.Length) return false;
        string[] one = Alike(a).Split(' '), two = Alike(b).Split(' ');
        if (one.Length != two.Length) return false;
        var slips = 0;
        for (var i = 0; i < one.Length; i++)
        {
            string v = Key(one[i]), w = Key(two[i]);
            if (v == w) continue;
            if (v.Length < 5 || v.Length != w.Length || v.Zip(w).Where(p => p.First != p.Second).ToList() is not [var slip] || slip is not (('c', 'e') or ('e', 'c') or ('c', 'o') or ('o', 'c'))) return false;
            slips++;
        }
        return slips <= x.Length / 12;
    }

    /// <summary>"1001" and "B12", to the digit. A digit in a word, as in "De1ete", is a letter that was misread.</summary>
    private static IEnumerable<string> Numbers(string text) => RiskyWords.Fold(text).Split(' ').Where(w => w.Count(char.IsAsciiDigit) is > 0 and var digits && w.Length - digits <= digits);

    /// <summary>A capital I looks like an l, and a small one does not: "Mail" is not "Mall".</summary>
    private static string Alike(string text) => RiskyWords.Fold(text.Replace('|', 'l').Replace('I', 'l'));

    /// <summary>Letters that recognition takes for one another become one.</summary>
    internal static string Key(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in Alike(text)) if (c != ' ') sb.Append(c switch { '0' => 'o', '1' => 'l', _ => c });
        return sb.Replace("rn", "m").ToString();
    }
}
