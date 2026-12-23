namespace Cue.Core.Pc;

/// <summary>How well a spoken name fits an item, 0 to 1.</summary>
public readonly record struct Fit<T>(T Item, string Name, double Score);

/// <summary>
/// Finds the one thing a spoken name means. It forgives what speech recognition does to names, and refuses to choose
/// between two that fit about equally well.
/// </summary>
public static class NameMatch
{
    /// <summary>Below this a name is only a suggestion.</summary>
    public const double Good = 0.72;
    /// <summary>The name itself, or a well-known word of it.</summary>
    public const double Sure = 0.88;
    /// <summary>Two items closer together than this are a tie.</summary>
    private const double Tie = 0.025;

    /// <summary>Words that say nothing about which item is meant.</summary>
    private static readonly HashSet<string> Articles = ["the", "my", "a", "an", "up", "please"];
    private static readonly HashSet<string> Kinds = ["app", "application", "program", "browser", "window", "software", "desktop"];
    private static readonly HashSet<string> Makers = ["microsoft", "google", "adobe", "windows", "apple", "autodesk", "jetbrains", "mozilla"];
    /// <summary>In a name, these make it no less of a fit: "Python 3.12 (64-bit)" is still "python".</summary>
    private static readonly HashSet<string> Light = ["app", "desktop", "x64", "x86", "bit", "for", "windows", "edition", "community", "workplace", "player", "media", "the", "and", "version"];

    /// <summary>All items with a score over 'least', the best first. An item may have several names.</summary>
    public static List<Fit<T>> Rank<T>(string spoken, IEnumerable<T> items, Func<T, IEnumerable<string>> names, double least = 0.5)
    {
        var wanted = Readings(spoken);
        var found = new List<Fit<T>>();
        if (wanted.Count == 0) return found;
        foreach (var item in items)
        {
            var best = new Fit<T>(item, "", 0);
            foreach (var name in names(item))
            {
                var words = Words.Split(name);
                foreach (var (said, cost) in wanted)
                {
                    var score = Score(said, words) - cost;
                    if (score > best.Score) best = new(item, name, score);
                }
            }
            if (best.Score >= least) found.Add(best);
        }
        return found.OrderByDescending(f => f.Score).ToList();
    }

    /// <summary>The single best fit, or null when nothing fits or two fit alike.</summary>
    public static Fit<T>? Pick<T>(IReadOnlyList<Fit<T>> ranked, double least = Good)
    {
        if (ranked.Count == 0 || ranked[0].Score < least) return null;
        return Tied(ranked) ? null : ranked[0];
    }

    /// <summary>True when the best two fit about equally well.</summary>
    public static bool Tied<T>(IReadOnlyList<Fit<T>> ranked) => ranked.Count > 1 && ranked[0].Score - ranked[1].Score < Tie && ranked[0].Score < 1;

    /// <summary>All that fit about as well as the best one, or none when nothing fits.</summary>
    public static List<Fit<T>> Best<T>(IReadOnlyList<Fit<T>> ranked, double least = Good) => [.. ranked.Where(r => ranked[0].Score >= least && ranked[0].Score - r.Score < Tie)];

    /// <summary>The spoken name as it is, then without "the ... app", then without the maker's name.</summary>
    private static List<(List<string> Words, double Cost)> Readings(string spoken)
    {
        var all = Words.Split(spoken);
        var list = new List<(List<string>, double)>();
        void Add(List<string> words, double cost)
        {
            if (words.Count > 0 && !list.Any(l => l.Item1.SequenceEqual(words))) list.Add((words, cost));
        }
        Add(all, 0);
        var core = all.ToList();
        while (core.Count > 1 && Articles.Contains(core[0])) core.RemoveAt(0);
        Add(core, 0);
        while (core.Count > 1 && (Kinds.Contains(core[^1]) || Articles.Contains(core[^1]))) core = core[..^1];
        Add(core, 0.01);
        if (core.Count > 1 && Makers.Contains(core[0])) Add(core[1..], 0.02);
        return list;
    }

    internal static double Score(List<string> said, List<string> name)
    {
        if (said.Count == 0 || name.Count == 0) return 0;
        if (said.SequenceEqual(name)) return 1;
        string s = Words.Squash(said), n = Words.Squash(name);
        if (s == n) return 0.985;
        if (s.Length < 2) return 0;

        double best = 0;
        for (int from = 0; from < name.Count; from++)
        {
            var run = "";
            for (int to = from; to < name.Count; to++)
            {
                run = Words.Squash(name.GetRange(from, to - from + 1));
                var rest = Rest(name, from, to);
                if (run == s) { best = Math.Max(best, 0.93 - rest); continue; }
                // "photo" for "Photos". The less of the word was said, the less sure.
                if (s.Length >= 3 && run.Length > s.Length && run.StartsWith(s, StringComparison.Ordinal) && (to == from || run.Length - s.Length < 4))
                    best = Math.Max(best, 0.66 + 0.2 * s.Length / run.Length - rest);
                if (s.Length >= 4 && run.Length >= 4 && Math.Abs(run.Length - s.Length) <= 3 && (s[0] == run[0] || Same(s[0], run[0]) || Words.Sound(s)[0] == Words.Sound(run)[0]))
                {
                    var alike = Words.Alike(s, run);
                    if (alike >= 0.77) best = Math.Max(best, 0.5 + 0.38 * alike - rest);
                }
                if (run.Length > s.Length + 8) break;
            }
        }
        // "code visual studio": every word is there, in another order.
        if (said.Count > 1 && said.All(name.Contains)) best = Math.Max(best, 0.84 - 0.02 * Math.Max(0, name.Count - said.Count));
        // "vs code" for "Visual Studio Code".
        if (Initials(said, name)) best = Math.Max(best, 0.9);
        return best;
    }

    /// <summary>Letters that speech recognition swaps at the start of a name.</summary>
    private static bool Same(char a, char b) => (a, b) is ('j', 'g') or ('g', 'j') or ('s', 'c') or ('c', 's') or ('b', 'p') or ('p', 'b');

    /// <summary>What the words outside the matched part cost. Version numbers and makers cost almost nothing.</summary>
    private static double Rest(List<string> name, int from, int to)
    {
        double cost = 0;
        for (int i = 0; i < name.Count; i++)
        {
            if (i >= from && i <= to) continue;
            cost += Light.Contains(name[i]) || Makers.Contains(name[i]) || name[i].All(char.IsAsciiDigit) ? 0.008 : 0.04;
        }
        return Math.Min(cost, 0.25);
    }

    private static bool Initials(List<string> said, List<string> name)
    {
        if (said.Count == 0 || said.All(w => w.Length == 1)) return false;
        int at = 0; var used = false;
        foreach (var word in said)
        {
            if (at < name.Count && name[at] == word) { at++; continue; }
            if (word.Length is < 2 or > 4 || at + word.Length > name.Count) return false;
            for (int i = 0; i < word.Length; i++) if (name[at + i][0] != word[i]) return false;
            at += word.Length; used = true;
        }
        return used && at == name.Count;
    }
}
