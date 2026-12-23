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
            yield return (q with { Place = null, From = null, To = null, Period = null }, $"Nothing like that from \"{q.When}\". From other times:", false);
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
        return q.Words.Concat(q.KindWords).Any(w => InName(w, words) > 0 || Akin(w, words)) || (q.Endings.Count > 0 && q.Endings.Contains(Ending(name)));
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
                if (s == 0 && Akin(w, name)) s = 0.5;
                // A year or month among the words may be when the file is from: "tax pdf march".
                if (s == 0 && IsFrom(w, f, now)) s = 0.4;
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
        if (Carries(q, f.Name)) score += 0.3;
        return Math.Max(score, 0.01);
    }

    /// <summary>The file has just this name, as typed ("report.docx") or as spoken ("my thesis"), not one with further words.</summary>
    public static bool IsCalled(FileHit f, string name, FindQuery query) =>
        f.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)
        || (query.Endings.Count == 0 && query.KindWords.Count == 0 && query.From is null && query.Words.Count > 0 && Words.Squash(query.Words) == Words.Squash(f.IsFolder ? f.Name : Stem(f.Name)));

    private static bool InTime(FindQuery q, FileHit f)
    {
        if (q.From is null && q.To is null) return true;
        bool In(DateTime t) => (q.From is not { } a || t >= a) && (q.To is not { } b || t < b);
        // "Before march" with a file made in april and an older date inside would be odd: both times must fit then.
        if (q.From is null) return In(f.Latest);
        if (Carries(q, f.Name)) return true;
        return q.Arrived ? In(f.Created) : In(f.Modified) || In(f.Created);
    }

    private static readonly string[] Months = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    /// <summary>A year or a month by its full name.</summary>
    public static bool IsDate(string word) => Array.IndexOf(Months, word) >= 0 || (word.Length == 4 && word.All(char.IsAsciiDigit) && word[..2] is "19" or "20");

    private static bool IsFrom(string word, FileHit f, DateTime now)
    {
        if (!IsDate(word)) return false;
        if (int.TryParse(word, out var year)) return f.Modified.Year == year || f.Created.Year == year;
        var month = Array.IndexOf(Months, word) + 1;
        bool Fits(DateTime t) => t.Month == month && (now - t).TotalDays < 366;
        return Fits(f.Modified) || Fits(f.Created);
    }

    /// <summary>The name has the month or year that was asked for in it: "Statement March.pdf", "2026-03 payslip.pdf", "Scan_20260314.pdf".</summary>
    private static bool Carries(FindQuery q, string fileName)
    {
        // "Downloaded in March" is about the file, whatever its name says.
        if (q.Arrived || q.Period is not var (year, month)) return false;
        var words = Words.Split(Stem(fileName));
        string y = year.ToString(CultureInfo.InvariantCulture), m = month.ToString("00", CultureInfo.InvariantCulture);
        if (month == 0) return words.Contains(y);
        if (words.Any(w => w.Length is 6 or 8 && w.All(char.IsAsciiDigit) && w.StartsWith(y + m, StringComparison.Ordinal))) return true;
        var years = words.Where(w => w.Length == 4 && w.All(char.IsAsciiDigit) && (w.StartsWith("19", StringComparison.Ordinal) || w.StartsWith("20", StringComparison.Ordinal))).ToList();
        if (years.Count > 0 && !years.Contains(y)) return false;
        var full = Months[month - 1];
        // "March of the Penguins.pdf" is no answer to "the pdf from March": without another word to go by, the year must be there too.
        if ((years.Count > 0 || q.Words.Count > 0) && words.Any(w => w == full || w == full[..3] || w == "sept" && month == 9)) return true;
        // "2026-03", "03-2026" and "03-14-2026".
        var at = words.IndexOf(y);
        return at >= 0 && (words.ElementAtOrDefault(at + 1) == m || words.ElementAtOrDefault(at - 1) == m || words.ElementAtOrDefault(at - 2) == m && words[at - 1].Length <= 2);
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

    /// <summary>What people say, and what the same thing is called in file names. Only what nearly everyone has on their PC.</summary>
    private static readonly Dictionary<string, string[]> Others = new()
    {
        ["resume"] = ["cv", "curriculum vitae"], ["cv"] = ["resume", "curriculum vitae"],
        ["tax"] = ["1040", "w2", "w 2", "1099", "1098"], ["taxes"] = ["tax", "1040", "w2", "w 2", "1099", "1098"],
        ["invoice"] = ["bill", "receipt"], ["bill"] = ["invoice", "statement"], ["receipt"] = ["invoice", "order"],
        ["contract"] = ["agreement"], ["agreement"] = ["contract"], ["lease"] = ["rental agreement", "tenancy"],
        ["payslip"] = ["pay stub", "paystub", "payroll"], ["paystub"] = ["payslip", "payroll"], ["essay"] = ["paper"], ["paper"] = ["essay"],
    };

    /// <summary>Other names for a word that was asked for.</summary>
    public static IReadOnlyList<string> OtherNames(string word) => Others.GetValueOrDefault(word) ?? [];

    private static bool Akin(string word, List<string> name) => OtherNames(word).Any(other =>
    {
        var parts = other.Split(' ');
        for (int i = 0; i + parts.Length <= name.Count; i++) if (parts.Select((p, n) => name[i + n] == p).All(same => same)) return true;
        return false;
    });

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
        name.StartsWith('.') || name.StartsWith('$') || name.ToLowerInvariant() is "appdata" or "locallow" or "application data" or "node_modules" or "__pycache__" or "site-packages" or "venv";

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
