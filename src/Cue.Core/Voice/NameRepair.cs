using System.Text;
using System.Text.RegularExpressions;
using Cue.Core.Session;

namespace Cue.Core.Voice;

/// <summary>
/// The recogniser writes a name it does not know as the words it sounds like: "open pie charm", "open anky", "open cloud".
/// Where a name has to stand and one app or scene sounds the same and is spelled nearly the same, that one is meant.
/// Everything else stays as it was heard: Claude can still make sense of it.
/// </summary>
public static partial class NameRepair
{
    /// <summary>
    /// Everyday words, which the recogniser writes right by itself. Something near them is another word: "open the story" is
    /// not the Store.
    /// </summary>
    internal static readonly HashSet<string> Everyday =
        ["bear", "calendar", "camera", "clock", "code", "console", "craft", "edge", "files", "help", "linear", "link", "mail", "maps", "movies", "news", "paint", "people", "phone", "photos", "run", "security",
         "services", "settings", "sound", "store", "teams", "terminal", "things", "tips", "todo", "weather", "word"];

    /// <param name="words">What was heard.</param>
    /// <param name="own">The owner's own words, which are put right anywhere: see <see cref="OwnWords"/>.</param>
    public static string Fix(string words, IReadOnlyList<string> apps, IReadOnlyList<string> scenes, IReadOnlyList<string>? own = null)
    {
        if (words.Length == 0) return words;
        own ??= [];
        words = OwnWords.Fix(words, own);
        if (scenes.Count > 0) words = SceneName().Replace(words, m => Counted().IsMatch(m.Groups["x"].Value) ? m.Value : Swap(m, [.. scenes.Select(s => (s, Spoken.Compact(s)))], 0.5));
        if (apps.Count == 0) return words;
        (string, string)[]? names = null;
        return AppName().Replace(words, m =>
        {
            var heard = m.Groups["x"].Value;
            if (Never().IsMatch(heard) || OwnWords.Has(heard, own) || AppMatch.Find(heard, apps) is not null || scenes.Any(s => Spoken.Compact(s) == Spoken.Compact(heard))) return m.Value;
            return Swap(m, names ??= [.. apps.SelectMany(Forms).Distinct()], 0.4);
        });
    }

    /// <summary>"Zotero 7" is Zotero to everybody, and "Microsoft Word" is Word.</summary>
    private static IEnumerable<(string Name, string Compact)> Forms(string app)
    {
        yield return (app, Spoken.Compact(app));
        var bare = Extra().Replace(app, "").Trim();
        if (bare.Length > 0 && bare != app) yield return (bare, Spoken.Compact(bare));
    }

    private static string Swap(Match m, IReadOnlyList<(string Name, string Compact)> names, double loose)
    {
        var x = m.Groups["x"];
        var heard = Spoken.Compact(x.Value);
        if (heard.Length < 3 || names.Any(n => n.Compact == heard)) return m.Value;
        var key = Sound(heard);
        var near = names.Where(n => n.Compact.Length >= 4 && !Everyday.Contains(n.Compact) && Sound(n.Compact) == key)
            .Select(n => (n.Name, Edits: Edits(heard, n.Compact), Most: Math.Max(1, (int)(Math.Max(heard.Length, n.Compact.Length) * (n.Compact.Length < 6 ? Math.Min(loose, 0.25) : loose)))))
            .Where(n => n.Edits <= n.Most).OrderBy(n => n.Edits).Take(2).ToList();
        if (near.Count == 0 || near.Count == 2 && near[0].Edits == near[1].Edits) return m.Value;
        var at = x.Index - m.Index;
        return m.Value[..at] + near[0].Name + m.Value[(at + x.Length)..];
    }

    /// <summary>
    /// How a word sounds, roughly: its consonants, with those that a recogniser mixes up as one, and whether it begins with
    /// a vowel. "pycharm" and "piecharm" are both PXRM.
    /// </summary>
    internal static string Sound(string compact)
    {
        var s = Silent().Replace(compact, m => m.Value[1..]);
        s = s.Replace("tch", "j").Replace("ch", "j").Replace("sh", "j").Replace("dg", "j").Replace("ph", "f").Replace("gh", "").Replace("th", "0").Replace("x", "ks").Replace("q", "k");
        s = SoftC().Replace(s, "s");
        var key = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i] switch
            {
                'a' or 'e' or 'i' or 'o' or 'u' or 'y' => i == 0 ? 'A' : ' ',
                'h' or 'w' => i == 0 ? s[i] : ' ',
                'b' => 'p', 'd' => 't', 'v' => 'f', 'z' => 's', 'g' or 'c' => 'k', var other => other,
            };
            if (c != ' ' && (key.Length == 0 || key[^1] != c)) key.Append(c);
        }
        return key.ToString().ToUpperInvariant();
    }

    internal static int Edits(string a, string b)
    {
        var row = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) row[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[b.Length];
    }

    private const string Begin = @"(?:^|[,.;] |\b(?:and|then|please|you|just) )";

    // A point inside a word belongs to an address or a file: "cloud.google.com" is not Claude's.
    [GeneratedRegex(Begin + @"(?:open|launch|start|run|switch to|go to|close|quit|exit|minimi[sz]e|maximi[sz]e)(?: up)? (?<x>[\w'+#-]+(?: [\w'+#-]+){0,3}?)(?=$|[,;?!]|\.(?!\w)| (?:and|then|on|to|in|for|with|please|now|again)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex AppName();
    [GeneratedRegex(@"\b(?:open|start|load|launch|set|resume|show|switch to|go to|bring up|bring back|save (?:this|it) as)(?: up)? (?:the |my |a )?(?<x>[\w'+#-]+(?: [\w'+#-]+){0,3}?)(?= scene\b)", RegexOptions.IgnoreCase)]
    private static partial Regex SceneName();
    [GeneratedRegex(@"^(?:a|an|the|my|your|this|that|these|those|it|them|some|all|every|everything|another|new)\b", RegexOptions.IgnoreCase)] private static partial Regex Never();
    // "Open the last scene" is not about a scene called Lost.
    [GeneratedRegex("^(?:first|last|latest|next)$", RegexOptions.IgnoreCase)] private static partial Regex Counted();
    [GeneratedRegex(@"^(?:Microsoft|Google|Adobe|Mozilla|Windows) |(?: v?\d[\d.]*)+$| \([^)]*\)$", RegexOptions.IgnoreCase)] private static partial Regex Extra();
    [GeneratedRegex("^(?:kn|gn|wr|ps|wh)")] private static partial Regex Silent();
    [GeneratedRegex("c(?=[eiy])")] private static partial Regex SoftC();
}
