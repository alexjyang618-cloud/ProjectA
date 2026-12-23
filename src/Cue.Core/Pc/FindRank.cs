using System.Globalization;
using System.Text;

namespace Cue.Core.Pc;

/// <summary>A file or folder that may be what was asked for. Times are local.</summary>
/// <param name="Inside">Found by its text, not its name.</param>
public sealed record FileHit(string Path, long Size, DateTime Modified, DateTime Created, bool IsFolder = false, bool Inside = false)
{
    public string Name => AppCatalog.FileName(Path);
    /// <summary>When it last changed or came here. A download keeps its old date sometimes, so the later of the two counts.</summary>
    public DateTime Latest => Modified > Created ? Modified : Created;
}

/// <summary>Chooses and orders files for a FindQuery. When nothing fits, it gives up one condition at a time and says which.</summary>
public static class FindRank
{
    /// <param name="Note">Empty when every condition was met, else what was left out: "Nothing from yesterday. Without the time:".</param>
    public sealed record Outcome(IReadOnlyList<FileHit> Hits, string Note);

    /// <summary>The request, then the same with one condition less each time.</summary>
    public static IEnumerable<(FindQuery Query, string Note, bool AnyWord)> Ladder(FindQuery q)
    {
        yield return (q, "", false);
        if (q.Place is not null && (q.Words.Count > 0 || q.Endings.Count > 0 || q.From is not null || q.To is not null))
            yield return (q with { Place = null }, $"Nothing like that in {q.Place}. Elsewhere:", false);
        if ((q.From is not null || q.To is not null) && (q.Words.Count > 0 || q.Endings.Count > 0 || q.FoldersOnly))
            yield return (q with { Place = null, From = null, To = null }, $"Nothing like that from \"{q.When}\". From other times:", false);
        if (q.Endings.Count > 0 && q.Words.Count + q.KindWords.Count > 0 && (q.Words.Count > 0 || !q.Screenshots))
        {
            var words = q.Words.Concat(q.KindWords.Where(w => w.Length > 3)).Distinct().ToList();
            if (words.Count > 0) yield return (q with { Place = null, From = null, To = null, Endings = [], Screenshots = false, Words = words }, "No file of that type has that name. Other types:", false);
            if (q.Words.Count > 0) yield return (q with { Place = null, From = null, To = null, Endings = [], Screenshots = false }, "No file of that type has that name. Other types:", false);
        }
        if (q.Words.Count > 1) yield return (q with { Place = null, From = null, To = null, Endings = [], Screenshots = false }, "No name has all of these words. Names with some of them:", true);
    }

    /// <param name="inPlace">Tells whether a path lies in a known place.</param>
    public static Outcome Choose(FindQuery query, IReadOnlyCollection<FileHit> all, DateTime now, Func<string, string, bool> inPlace, int most = 12)
    {
        var usable = all.Where(f => !IsNoise(f.Path)).GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(f => f.Inside).First()).ToList();
        foreach (var (q, note, any) in Ladder(query))
        {
            var fits = usable.Select(f => (File: f, Score: Score(q, f, now, inPlace, any))).Where(p => p.Score > 0).ToList();
            if (fits.Count == 0) continue;
            var ordered = q.Order switch
            {
                FindOrder.Newest => fits.OrderByDescending(p => q.Arrived ? p.File.Created : p.File.Latest),
                FindOrder.Oldest => fits.OrderBy(p => p.File.Modified < p.File.Created ? p.File.Modified : p.File.Created),
                FindOrder.Largest => fits.OrderByDescending(p => p.File.Size),
                _ => fits.OrderByDescending(p => p.Score),
            };
            return new(ordered.ThenByDescending(p => p.Score).Take(most).Select(p => p.File).ToList(), note);
        }
        return new([], "");
    }

    /// <summary>A quick look while walking folders: could this name matter at any step of the ladder?</summary>
    public static bool Loose(FindQuery q, string name, bool isFolder)
    {
        if (q.Words.Count == 0) return q.FoldersOnly == isFolder && (q.Endings.Count == 0 || q.Endings.Contains(Ending(name)));
        var words = Words.Split(Stem(name));
        return q.Words.Concat(q.KindWords).Any(w => InName(w, words) > 0) || (q.Endings.Count > 0 && q.Endings.Contains(Ending(name)));
    }

    /// <summary>0 when a condition is not met, else higher for a better fit.</summary>
    internal static double Score(FindQuery q, FileHit f, DateTime now, Func<string, string, bool> inPlace, bool anyWord)
    {
        if (q.FoldersOnly && !f.IsFolder) return 0;
        if (f.IsFolder && (q.Endings.Count > 0 || q.Screenshots || (q.Words.Count == 0 && !q.FoldersOnly))) return 0;
        var ending = Ending(f.Name);
        if (q.Endings.Count > 0 && !q.Endings.Contains(ending)) return 0;
        if (q.Screenshots && !IsScreenshot(f)) return 0;
        if (q.Place is not null && !inPlace(q.Place, f.Path)) return 0;
        if (!InTime(q, f)) return 0;

        var name = Words.Split(Stem(f.Name));
        double fit = 1;
        if (q.Words.Count > 0)
        {
            var parent = Words.Split(Folder(f.Path));
            double sum = 0; int hit = 0;
            foreach (var w in q.Words)
            {
                var s = w == ending ? 0.9 : InName(w, name);
                if (s == 0) s = 0.5 * InName(w, parent);
                // A year in the request may be the year of the file.
                if (s == 0 && w.Length == 4 && int.TryParse(w, out var y) && (f.Modified.Year == y || f.Created.Year == y)) s = 0.4;
                if (s == 0 && f.Inside) s = 0.3;
                if (s > 0) hit++;
                sum += s;
            }
            if (hit == 0 || (!anyWord && hit < q.Words.Count)) return 0;
            fit = sum / q.Words.Count;
            string asked = Words.Squash(q.Words), whole = Words.Squash(name);
            if (asked == whole) fit += 0.5;
            // Words that are most of the name fit better than the same words in a long one.
            else if (whole.Length > 0) fit += 0.2 * Math.Min(1, (double)asked.Length / whole.Length);
        }
        var days = Math.Max(0, (now - f.Latest).TotalDays);
        var score = fit + 0.25 * Math.Exp(-days / 45);
        if (inPlace("desktop", f.Path) || inPlace("documents", f.Path) || inPlace("downloads", f.Path)) score += 0.05;
        if (f.IsFolder && !q.FoldersOnly) score -= 0.03;
        if (Words.Split(f.Name).Any(w => q.KindWords.Contains(w))) score += 0.05;
        return Math.Max(score, 0.01);
    }

    private static bool InTime(FindQuery q, FileHit f)
    {
        if (q.From is null && q.To is null) return true;
        bool In(DateTime t) => (q.From is not { } a || t >= a) && (q.To is not { } b || t < b);
        // "Before march" with a file made in april and an older date inside would be odd: both times must fit then.
        if (q.From is null) return In(f.Latest);
        return q.Arrived ? In(f.Created) : In(f.Modified) || In(f.Created);
    }

    /// <summary>1 for the word itself, less for a part of a word, 0 when it is not there.</summary>
    private static double InName(string word, List<string> name)
    {
        double best = 0;
        var single = word.Length > 3 && word.EndsWith('s') ? word[..^1] : word;
        foreach (var n in name)
        {
            if (n == word) return 1;
            if (n == single || n == word + "s") best = Math.Max(best, 0.95);
            else if (n.StartsWith(single, StringComparison.Ordinal)) best = Math.Max(best, 0.8);
            else if (single.Length >= 3 && n.Contains(single, StringComparison.Ordinal)) best = Math.Max(best, 0.6);
            else if (word.Length >= 5 && Math.Abs(n.Length - word.Length) <= 2 && Words.Alike(word, n) >= 0.8) best = Math.Max(best, 0.55);
        }
        // "book list" for "booklist", and the other way round.
        if (best == 0 && word.Length >= 5 && Words.Squash(name).Contains(word, StringComparison.Ordinal)) best = 0.7;
        return best;
    }

    private static bool IsScreenshot(FileHit f)
    {
        var name = f.Name.ToLowerInvariant();
        return name.Contains("screenshot") || name.Contains("screen shot") || name.Contains("screen_shot") || name.StartsWith("snip", StringComparison.Ordinal) || name.StartsWith("capture", StringComparison.Ordinal)
            || f.Path.Contains("\\Screenshots\\", StringComparison.OrdinalIgnoreCase);
    }

    public static string Ending(string name) => name.LastIndexOf('.') is > 0 and var dot ? name[(dot + 1)..].ToLowerInvariant() : "";
    private static string Stem(string name) => name.LastIndexOf('.') is > 0 and var dot && name.Length - dot <= 9 ? name[..dot] : name;
    private static string Folder(string path)
    {
        var cut = path.LastIndexOf('\\');
        return cut <= 0 ? "" : AppCatalog.FileName(path[..cut]);
    }

    /// <summary>Half-finished downloads, lock files and things only programs care about.</summary>
    public static bool IsNoise(string path)
    {
        var name = AppCatalog.FileName(path);
        return name.StartsWith("~$", StringComparison.Ordinal) || name.StartsWith('.') || Ending(name) is "tmp" or "crdownload" or "part" or "partial" or "download" or "lnk" or "url" or "lock"
            || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)
            || path.Split('\\').SkipLast(1).Any(SkipFolder);
    }

    /// <summary>Folders not worth walking into: programs' own data and code dependencies.</summary>
    public static bool SkipFolder(string name) =>
        name.StartsWith('.') || name.StartsWith('$') || name.ToLowerInvariant() is "appdata" or "node_modules" or "__pycache__" or "site-packages" or "venv" or "programdata" or "windows" or "program files"
            or "program files (x86)" or "obj" or "winsxs" or "system volume information" or "locallow" or "application data";

    // ---- text ----

    /// <summary>One line per file: path, size and age, for Claude to read.</summary>
    public static string Text(Outcome outcome, DateTime now)
    {
        var sb = new StringBuilder();
        if (outcome.Note.Length > 0) sb.Append(outcome.Note).Append('\n');
        int n = 0;
        foreach (var f in outcome.Hits)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{++n}. {f.Path} | ");
            sb.Append(f.IsFolder ? "folder" : Size(f.Size)).Append(" | ").Append(Age(f.Latest, now));
            if (f.Inside) sb.Append(" | the words are in its text");
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1048576.0:0.#} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1073741824.0:0.#} GB"),
    };

    public static string Age(DateTime at, DateTime now)
    {
        var days = (now.Date - at.Date).Days;
        var time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        return days switch
        {
            0 => (now - at).TotalMinutes is >= 0 and < 2 ? "just now" : "today " + time,
            1 => "yesterday " + time,
            > 1 and < 7 => $"{days} days ago ({at.ToString("ddd HH:mm", CultureInfo.InvariantCulture)})",
            _ => at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }
}
