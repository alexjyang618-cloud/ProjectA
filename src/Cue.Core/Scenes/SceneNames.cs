using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Scenes;

/// <summary>What a spoken scene name matched. Scene is null when nothing or more than one fits; Close then has the likely names.</summary>
public sealed record SceneMatch(Scene? Scene, IReadOnlyList<string> Close);

/// <summary>Finds a scene by a spoken name ("tax", "my thesis scene", "taxis") and makes good names for new ones.</summary>
public static partial class SceneNames
{
    private const double Enough = 0.7, Sure = 0.95, Apart = 0.06;

    private static readonly Dictionary<string, string> Digits = new()
    {
        ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9", ["ten"] = "10",
    };
    private static readonly HashSet<string> Before = ["my", "the", "a", "an", "our", "some", "to", "with", "on"];
    private static readonly HashSet<string> After = ["scene", "scenes", "desktop", "workspace", "setup", "please", "again", "now", "stuff"];

    /// <summary>Lower case, no accents or punctuation, number words as digits, without "my" and "scene" around the name.</summary>
    public static string Norm(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’') continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Digits.GetValueOrDefault(w, w)).ToList();
        int from = 0, to = words.Count;
        while (from < to - 1 && Before.Contains(words[from])) from++;
        while (to > from + 1 && After.Contains(words[to - 1])) to--;
        return string.Join(' ', words.Skip(from).Take(to - from));
    }

    public static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase) || Norm(a) is { Length: > 0 } n && n == Norm(b);

    /// <summary>How well a spoken name fits a scene's name, 0 to 1.</summary>
    public static double Score(string spoken, string name)
    {
        string a = Norm(spoken), b = Norm(name);
        if (a.Length == 0 || b.Length == 0) return spoken.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (a == b) return 1;
        string sa = a.Replace(" ", ""), sb = b.Replace(" ", "");
        if (sa == sb) return 0.98;
        var wa = a.Split(' ').Select(Stem).ToHashSet();
        var wb = b.Split(' ').Select(Stem).ToHashSet();
        if (wa.SetEquals(wb)) return 0.96;
        // "shopping" for "Laptop shopping". Numbers must agree: "thesis 2" is not "thesis 3".
        if (Numbers(wa) is { Length: > 0 } na && Numbers(wb) is { Length: > 0 } nb && na != nb) return 0;
        var shared = wa.Intersect(wb).Where(w => w.Length > 1).ToList();
        double score = 0;
        if (shared.Count > 0 && (shared.Count == wa.Count || shared.Count == wb.Count)) score = 0.78 + 0.12 * shared.Count / Math.Max(wa.Count, wb.Count);
        var longest = Math.Max(sa.Length, sb.Length);
        if (longest >= 4) score = Math.Max(score, 1 - Distance(sa, sb) / (double)longest);
        // Misheard: "wine down" for "Wind down", "tacks us" for "Taxes".
        if (Sound(sa) is { Length: >= 3 } x && x == Sound(sb)) score = Math.Max(score, 0.8);
        return Math.Min(score, 0.94);
    }

    public static SceneMatch Find(string spoken, IEnumerable<Scene> scenes)
    {
        var ranked = scenes.Select(s => (Scene: s, Score: Score(spoken, s.Name))).Where(x => x.Score > 0.45).OrderByDescending(x => x.Score).ToList();
        if (ranked.Count == 0 || ranked[0].Score < Enough) return new(null, [.. ranked.Take(3).Select(r => r.Scene.Name)]);
        var rivals = ranked.Where(r => ranked[0].Score - r.Score < Apart).ToList();
        if (ranked[0].Score >= Sure || rivals.Count == 1) return new(ranked[0].Scene, [ranked[0].Scene.Name]);
        return new(null, [.. rivals.Take(3).Select(r => r.Scene.Name)]);
    }

    /// <summary>The one scene that these words mean, by names alone. Null when none or more than one fits.</summary>
    public static string? Pick(string spoken, IEnumerable<string> names) => Find(spoken, names.Select(n => new Scene { Name = n })).Scene?.Name;

    /// <summary>A name to save under: "my thesis scene." becomes "Thesis".</summary>
    public static string Nice(string spoken)
    {
        var s = Titles.Plain(spoken).Trim(' ', '.', ',', '!', '?', '"', '\'', '“', '”');
        s = Lead().Replace(s, "");
        var cut = Tail().Replace(s, "");
        if (cut.Trim().Length > 0) s = cut;
        s = Titles.Short(s.Trim(), 40).TrimEnd('…').Trim();
        if (s.Length == 0) return "Scene";
        return s.Any(char.IsUpper) ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];
    }

    /// <summary>A name from what is open, when the owner gave none: the main document, else the main page or app.</summary>
    public static string FromItems(IReadOnlyList<SceneItem> items)
    {
        var main = items.FirstOrDefault(i => i.Kind == PutKind.File) ?? items.FirstOrDefault(i => i.Kind != PutKind.App) ?? items.FirstOrDefault();
        if (main is null) return "Scene";
        return Nice(Titles.Short(main.Kind == PutKind.File ? Titles.Bare(SceneItems.Name(main)) : SceneItems.Name(main), 30).TrimEnd('…'));
    }

    private static string Stem(string w) => w.Length > 4 && w.EndsWith("es", StringComparison.Ordinal) && w[^3] is 'x' or 's' or 'h' or 'z' ? w[..^2] : w.Length > 3 && w.EndsWith('s') && w[^2] is not ('s' or 'i' or 'u') ? w[..^1] : w;

    private static string Numbers(IEnumerable<string> words) => string.Join(' ', words.Where(w => w.All(char.IsAsciiDigit)).Order());

    /// <summary>Consonants only, those that sound alike as one letter: enough to join words that speech recognition mixes up.</summary>
    private static string Sound(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.Replace("ph", "f").Replace("ck", "k").Replace("x", "ks"))
        {
            var k = c switch
            {
                'b' or 'p' => 'p', 'c' or 'k' or 'q' or 'g' => 'k', 'd' or 't' => 't', 'f' or 'v' => 'f', 's' or 'z' or 'j' => 's', 'm' or 'n' => 'n', 'l' => 'l', 'r' => 'r',
                >= '0' and <= '9' => c, _ => '\0',
            };
            if (k != '\0' && (sb.Length == 0 || sb[^1] != k)) sb.Append(k);
        }
        return sb.ToString();
    }

    internal static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                var up = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = up;
            }
        }
        return row[^1];
    }

    [GeneratedRegex(@"^((this|it|that) (as|is) |(as|called|named) )?((my|the|a|an|our) )?", RegexOptions.IgnoreCase)] private static partial Regex Lead();
    [GeneratedRegex(@" (scene|desktop|workspace|please)\.?$", RegexOptions.IgnoreCase)] private static partial Regex Tail();
}
