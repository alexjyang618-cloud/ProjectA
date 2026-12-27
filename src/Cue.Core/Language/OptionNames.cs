using System.Globalization;
using System.Text;

namespace Cue.Core.Language;

/// <summary>
/// Which entry of a list is meant by a name: the one that is called just that. Nothing is guessed. "MO" is no beginning of Montana and
/// "1-5" is not "1.5", and a name that is not there brings the names that are, which costs one turn and no wrong form. It also means
/// that the name the rules have judged is the name that is taken. No Windows in here: the hands and the pretend desktop choose alike.
/// </summary>
public static class OptionNames
{
    public const int Most = 40;
    /// <summary>So much of a name is shown to Claude. It has to write all of it.</summary>
    private const int Longest = 300;

    /// <summary>At: the place in the list, or -1. Several: entries with different names are written alike, such as "Resume" and "Résumé".</summary>
    public readonly record struct Fit(int At, bool Several = false);

    /// <summary>The same name. Capitals, accents, runs of spaces and the kind of quote make no difference; every other sign does.</summary>
    public static bool Same(string a, string b) => Key(a) == Key(b);

    /// <summary>A control whose name goes on with what it shows: "Department Finance".</summary>
    public static bool EndsWith(string whole, string part) => Key(whole) is var w && Key(part) is { Length: > 0 } p && (w == p || w.EndsWith(" " + p, StringComparison.Ordinal));

    /// <summary>Two entries with one name are the same to everybody, so the first is taken: many lists of countries repeat the usual ones at the top.</summary>
    public static Fit Find(IReadOnlyList<string> names, string wanted)
    {
        var (plain, key) = (Plain(wanted), Key(wanted));
        if (key.Length == 0) return new(-1);
        var at = -1;
        var several = false;
        for (var i = 0; i < names.Count; i++)
        {
            if (Plain(names[i]) == plain) return new(i);
            if (Key(names[i]) != key) continue;
            if (at < 0) at = i;
            else several |= Plain(names[i]) != Plain(names[at]);
        }
        return several ? new(-1, true) : new(at);
    }

    /// <summary>The names for Claude, one on a line. Of a long list those that look like the wanted one.</summary>
    public static string List(IReadOnlyList<string> names, string wanted)
    {
        var all = names.Select(n => Clean.Line(n, Longest)).Where(n => n.Length > 0).Distinct().ToList();
        if (all.Count <= Most) return string.Join('\n', all);
        var words = RiskyWords.Fold(wanted).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Near(string n) => RiskyWords.Fold(n) is { Length: > 0 } f && words.Length > 0 && (f[0] == words[0][0] || f.Split(' ').Intersect(words).Any());
        var near = all.Where(Near).Concat(all.Where(n => !Near(n))).Take(Most).ToHashSet();
        return string.Join('\n', all.Where(near.Contains)) + $"\n(and {all.Count - Most} more)";
    }

    private static string Plain(string s) => Clean.Line(s, 4_000).Normalize();

    private static string Key(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in Clean.Line(s, 4_000).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c switch { '’' or '‘' or '‛' or '`' or '´' or 'ʼ' => '\'', '“' or '”' or '„' or '‟' or '«' or '»' => '"', _ => char.ToLowerInvariant(c) });
        }
        return sb.ToString().Normalize();
    }
}
