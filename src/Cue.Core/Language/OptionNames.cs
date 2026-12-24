namespace Cue.Core.Language;

/// <summary>
/// Which entry of a list is meant by a name. A wrong entry in a form is worse than one more turn, so a name that is not there as it
/// stands only counts when a single entry can be meant by it. No Windows in here: the hands and the pretend desktop choose alike.
/// </summary>
public static class OptionNames
{
    public const int Most = 40;

    /// <summary>At: the place in the list, or -1. Exact: it is called just that. Several: more than one entry fits.</summary>
    public readonly record struct Fit(int At, bool Exact = false, bool Several = false);

    private static readonly HashSet<string> Against = ["not", "no", "non", "never", "without", "except", "nicht", "kein", "keine", "ohne", "sans", "pas", "sin", "senza", "niet", "geen"];

    /// <summary>The same words, whatever the capitals, accents, spaces and marks.</summary>
    public static bool Same(string a, string b) => Plain(a).Equals(Plain(b), StringComparison.OrdinalIgnoreCase) || RiskyWords.Fold(a) is { Length: > 0 } x && x == RiskyWords.Fold(b) && Marks(a) == Marks(b);

    /// <summary>The words of one inside the other: a closed list may show "Canada (CA)" for Canada.</summary>
    public static bool Within(string whole, string part) => RiskyWords.Fold(part) is { Length: > 0 } p && $" {RiskyWords.Fold(whole)} ".Contains($" {p} ", StringComparison.Ordinal);

    public static Fit Find(IReadOnlyList<string> names, string wanted)
    {
        var plain = Plain(wanted);
        var folded = RiskyWords.Fold(wanted);
        if (One(n => Plain(n) == plain) is { } same) return same;
        if (One(n => Plain(n).Equals(plain, StringComparison.OrdinalIgnoreCase)) is { } alike) return alike;
        // "C++" and "C#" have the same letters.
        if (One(n => Same(n, wanted)) is { } spelt) return spelt;
        if (folded.Length < 2) return new(-1);

        var several = false;
        foreach (var fits in (Func<string, bool>[])[n => n.StartsWith(folded, StringComparison.Ordinal) && !(char.IsDigit(folded[^1]) && n.Length > folded.Length && char.IsDigit(n[folded.Length])), n => $" {n} ".Contains($" {folded} ", StringComparison.Ordinal)])
        {
            var found = Enumerable.Range(0, names.Count).Where(i => fits(RiskyWords.Fold(names[i]))).ToList();
            several |= found.Count > 1;
            // "Married" is not meant by "Not married", and what the longer name would do was not judged.
            if (found.Count == 1 && Means(names[found[0]])) return new(found[0]);
        }
        return new(-1, false, several);

        Fit? One(Func<string, bool> is_)
        {
            var found = Enumerable.Range(0, names.Count).Where(i => is_(names[i])).Take(2).ToList();
            return found.Count == 0 ? null : found.Count == 1 ? new Fit(found[0], true) : new Fit(-1, false, true);
        }

        bool Means(string name) => !RiskyWords.Fold(name).Split(' ').Except(folded.Split(' ')).Any(Against.Contains) && !Safety.MoreThan(wanted, name);
    }

    /// <summary>The names for Claude, one on a line. Of a long list those that look like the wanted one.</summary>
    public static string List(IReadOnlyList<string> names, string wanted)
    {
        var all = names.Select(n => Clean.Line(n, 80)).Where(n => n.Length > 0).Distinct().ToList();
        if (all.Count <= Most) return string.Join('\n', all);
        var words = RiskyWords.Fold(wanted).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Near(string n) => RiskyWords.Fold(n) is { Length: > 0 } f && words.Length > 0 && (f[0] == words[0][0] || f.Split(' ').Intersect(words).Any());
        var near = all.Where(Near).Concat(all.Where(n => !Near(n))).Take(Most).ToHashSet();
        return string.Join('\n', all.Where(near.Contains)) + $"\n(and {all.Count - Most} more)";
    }

    private static string Plain(string s) => string.Join(' ', Clean.Line(s, 400).Normalize().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    private static string Marks(string s) => string.Concat(s.Where(c => c is '+' or '#' or '<' or '>' or '=' or '%' or '$' or '€' or '£' || c is '-' or '−' && s.TrimStart().StartsWith(c)).Distinct());
}
