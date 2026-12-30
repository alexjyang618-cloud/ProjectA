using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cue.Core.Session;

namespace Cue.Core.Voice;

/// <summary>
/// The owner's own words (<see cref="Settings.Words"/>): keeps the list in order, and puts a word of it right wherever it
/// stands in a sentence: "tell Prea", "search for pre a", "the east gate file".
/// A sentence that was heard right must stay as it is, so this is strict: an ordinary English word alone is never changed,
/// and several of them only when together they sound exactly like the owner's word.
/// </summary>
public static partial class OwnWords
{
    public const int Most = 200, Longest = 40;
    /// <summary>Shorter words sound like too many others: "me a" is Mia, and "an" is Ann.</summary>
    private const int Shortest = 4;
    private const int LongestRun = 4;

    private sealed record Name(string Text, string Compact, string Sound, string Vowels, int Parts);
    private sealed record Known(IReadOnlyList<string> From, Name[] Names);

    private static readonly Lazy<HashSet<string>> Ordinary = new(Read);
    private static Known known = new([], []);

    /// <summary>One of the 40,000 most common English words. In lower case.</summary>
    internal static bool IsOrdinary(string word) => Ordinary.Value.Contains(word);

    /// <summary>The list with what was typed added to it, several with commas between them, and what could not be added.</summary>
    public static (IReadOnlyList<string> Words, string? Problem) Add(IReadOnlyList<string> words, string typed)
    {
        foreach (var piece in typed.Split([',', ';', '\n']))
        {
            var word = Space().Replace(piece, " ").Trim(' ', '.', '"', '“', '”');
            if (word.Length == 0) continue;
            if (!word.Any(char.IsLetter)) return (words, "A word needs letters.");
            if (word.Length > Longest) return (words, $"That is too long. A word or a name has at most {Longest} letters.");
            // The same word written another way replaces the old one.
            var left = words.Where(w => !w.Equals(word, StringComparison.OrdinalIgnoreCase)).ToList();
            if (left.Count >= Most) return (words, $"The list is full: {Most} words. Remove one first.");
            words = [.. left, word];
        }
        return (words, null);
    }

    /// <summary>What was heard, with the owner's words spelled as the owner spells them.</summary>
    internal static string Fix(string heard, IReadOnlyList<string> own)
    {
        if (own.Count == 0 || heard.Length == 0) return heard;
        var names = Names(own);
        var words = Word().Matches(heard);
        if (names.Length == 0 || words.Count == 0) return heard;
        var parts = words.Select(w => Compact(w.Groups["w"].Value)).ToArray();

        var found = new List<(int First, int Count, Name Name, int Edits)>();
        for (var i = 0; i < words.Count; i++)
        {
            var run = "";
            for (var n = 1; n <= LongestRun && i + n <= words.Count; n++)
            {
                // Words belong together only with nothing but a space or a hyphen between them.
                if (n > 1 && (heard[End(words[i + n - 2])..words[i + n - 1].Index] is not (" " or "-") || words[i + n - 2].Groups["s"].Length > 0)) break;
                run += parts[i + n - 1];
                if (Match(run, parts.AsSpan(i, n), names) is var (name, edits)) found.Add((i, n, name, edits));
            }
        }

        // The nearest first, so that "Priya a message" is Priya and not "Priya a". A full name goes before the first name in it.
        var taken = new bool[words.Count];
        var swaps = new List<(int From, int To, string Text)>();
        foreach (var f in found.OrderBy(f => f.Edits - 2 * (f.Name.Parts - 1)).ThenBy(f => f.Count).ThenBy(f => f.First))
        {
            if (taken.AsSpan(f.First, f.Count).Contains(true)) continue;
            taken.AsSpan(f.First, f.Count).Fill(true);
            var last = words[f.First + f.Count - 1].Groups["w"];
            swaps.Add((words[f.First].Index, last.Index + last.Length, f.Name.Text));
        }
        foreach (var (from, to, text) in swaps.OrderByDescending(s => s.From)) heard = heard[..from] + text + heard[to..];
        return heard;
    }

    /// <summary>Whether this is one of the owner's words already, however it is written.</summary>
    internal static bool Has(string heard, IReadOnlyList<string> own) => own.Count > 0 && Compact(heard) is { Length: > 0 } c && own.Any(w => Compact(w) == c);

    private static (Name, int)? Match(string run, ReadOnlySpan<string> parts, Name[] names)
    {
        if (run.Length < 3) return null;
        var ordinary = 0;
        foreach (var p in parts) if (p.Length < 2 || Ordinary.Value.Contains(p) || p is "san" or "los" or "las") ordinary++;     // San Francisco is not Sean's
        var all = ordinary == parts.Length;
        if (all && parts.Length == 1) return null;
        // "Mark us as done" is not Marcus, "to bias" is not Tobias, and "any NA" is not Anna.
        var small = false;
        foreach (var p in parts) small |= Small.Contains(p);

        string? sound = null, vowels = null;
        (Name Name, int Edits)? best = null;
        var tie = false;
        foreach (var n in names)
        {
            int edits;
            if (n.Compact == run) { if (n.Parts != parts.Length && small && (all || run.Length <= Shortest)) continue; edits = 0; }
            else
            {
                if (n.Compact.Length < (small ? Shortest + 1 : Shortest) || all && small || n.Sound != (sound ??= NameRepair.Sound(run))) continue;
                var same = n.Vowels == (vowels ??= Vowels(run));
                if (all && !same) continue;
                edits = NameRepair.Edits(run, n.Compact);
                var length = Math.Max(run.Length, n.Compact.Length);
                if (edits > Math.Max(1, (int)(length * (same ? 0.4 : 0.25)))) continue;
            }
            if (best is null || edits < best.Value.Edits) (best, tie) = ((n, edits), false);
            else if (edits == best.Value.Edits && n.Compact != best.Value.Name.Compact) tie = true;
        }
        return tie ? null : best;
    }

    private static Name[] Names(IReadOnlyList<string> own)
    {
        var k = known;
        if (ReferenceEquals(k.From, own)) return k.Names;
        var names = own.Take(Most).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => (Text: w.Trim(), Compact: Compact(w))).Where(w => w.Compact.Length > 0)
            .Select(w => new Name(w.Text, w.Compact, NameRepair.Sound(w.Compact), Vowels(w.Compact), Spoken.Tokens(w.Text).Length)).ToArray();
        known = new(own, names);
        return names;
    }

    /// <summary>Like <see cref="NameRepair.Sound"/>, but with the vowels: "piecharm" and "pycharm" are the same, "pacharm" is not.</summary>
    private static string Vowels(string compact)
    {
        var key = new StringBuilder(compact.Length);
        var group = "";
        void Close() { if (group.Length > 0) { key.Append(NameRepair.Sound(group)); group = ""; } }
        foreach (var c in compact)
        {
            var v = c switch { 'e' or 'i' or 'y' => 'i', 'o' or 'u' or 'w' => 'u', 'a' => 'a', _ => ' ' };
            if (v == ' ') { group += c; continue; }
            Close();
            if (key.Length == 0 || key[^1] != v) key.Append(v);
        }
        Close();
        return key.ToString();
    }

    /// <summary>Letters and digits only, small, without accents: the recogniser writes José as Jose.</summary>
    private static string Compact(string s)
    {
        if (!Ascii.IsValid(s)) s = string.Concat(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        return Spoken.Compact(s);
    }

    private static int End(Match m) => m.Index + m.Length;

    private static readonly HashSet<string> Small =
        ["a", "an", "any", "the", "i", "me", "my", "we", "us", "our", "you", "your", "he", "him", "his", "she", "her", "it", "its", "they", "them", "this", "that", "is", "are", "was", "be", "am", "to", "of", "in", "on",
         "at", "for", "from", "by", "with", "and", "or", "but", "if", "as", "so", "no", "not", "do", "did", "up", "off", "out", "all", "one", "can", "will", "see", "go", "get", "what", "who", "how", "when"];

    /// <summary>The 40,000 most common English words, from SCOWL (see NOTICES.md). Read when the owner's first word needs it.</summary>
    private static HashSet<string> Read()
    {
        using var file = typeof(OwnWords).Assembly.GetManifestResourceStream("Cue.ordinary.txt")!;
        using var reader = new StreamReader(file);
        var words = new HashSet<string>(42_000);
        while (reader.ReadLine() is { } line) words.Add(line);
        return words;
    }

    [GeneratedRegex(@"(?<w>[\p{L}\p{M}\p{N}]+(?:['’](?!s\b)\p{L}+)*)(?<s>['’]s\b)?")] private static partial Regex Word();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
}
