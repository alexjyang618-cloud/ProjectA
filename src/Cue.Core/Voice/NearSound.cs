using Cue.Core.Session;

namespace Cue.Core.Voice;

/// <summary>
/// How far a heard word is from the name of an app, by its letters read as sounds. Looser than <see cref="NameRepair"/>, which puts
/// a name right without a word: what is near here is only ever asked about ("Did you mean Dia?").
/// </summary>
internal static class NearSound
{
    /// <summary>
    /// What the recogniser wrote for a name it does not know, seen in the owner's own requests. No rule would call
    /// "theater" near to "Dia", so these are listed.
    /// </summary>
    private static readonly Dictionary<string, string[]> Seen = new() { ["dia"] = ["via", "view", "deal", "data", "dm", "theater", "theatre"] };

    /// <param name="heard">In one piece and lower case, as <see cref="Spoken.Compact"/> gives it. So is the name.</param>
    public static bool Near(string heard, string name)
    {
        if (heard == name || heard.Length < 2 || name.Length < 3) return false;
        if (Seen.TryGetValue(name, out var seen) && seen.Contains(heard)) return true;
        return heard.Length >= 3 && !NameRepair.Everyday.Contains(name) && Far(heard, name) <= Most(name);
    }

    /// <summary>
    /// An app that is called like an ordinary word is mostly heard right, so only one sound may be a little off.
    /// A short name has many neighbours, a long one next to none.
    /// </summary>
    private static double Most(string name) => OwnWords.IsOrdinary(name) ? 0.45 : name.Length switch { 3 => 0.75, 4 => 0.85, 5 => 1.1, _ => Math.Min(2.2, 0.22 * name.Length) };

    /// <summary>Sounds that have to be put in, left out or changed, each by how easily it is misheard.</summary>
    internal static double Far(string a, string b)
    {
        string x = Sounds(a), y = Sounds(b);
        var row = new double[y.Length + 1];
        for (var j = 1; j <= y.Length; j++) row[j] = row[j - 1] + Extra(y[j - 1]);
        for (var i = 1; i <= x.Length; i++)
        {
            var corner = row[0];
            row[0] += Extra(x[i - 1]);
            for (var j = 1; j <= y.Length; j++)
                (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j] + Extra(x[i - 1]), row[j - 1] + Extra(y[j - 1])), corner + Swap(x[i - 1], y[j - 1])));
        }
        return row[y.Length];
    }

    private static string Sounds(string s)
    {
        s = s.Replace("tch", "j").Replace("sch", "sk").Replace("ch", "j").Replace("sh", "j").Replace("dg", "j").Replace("ph", "f").Replace("gh", "").Replace("th", "0").Replace("ck", "k")
            .Replace("ce", "se").Replace("ci", "si").Replace("cy", "si").Replace("x", "ks").Replace("q", "k").Replace('c', 'k').Replace('y', 'i');
        // A double letter is one sound.
        return string.Concat(s.Where((c, i) => i == 0 || s[i - 1] != c));
    }

    private static bool Vowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u';
    private static double Extra(char c) => Vowel(c) || c is 'h' or 'w' ? 0.5 : 1;

    private static double Swap(char a, char b)
    {
        if (a == b) return 0;
        if (Vowel(a) && Vowel(b)) return 0.4;
        if (Vowel(a) || Vowel(b)) return 1.4;
        foreach (var alike in (ReadOnlySpan<string>)["pb", "td", "kg", "fv", "sz", "mn", "jz", "js", "0f", "0t", "0d", "0s", "jg"]) if (alike.Contains(a) && alike.Contains(b)) return 0.4;
        return "bdvg0".Contains(a) && "bdvg0".Contains(b) || "ptk".Contains(a) && "ptk".Contains(b) ? 0.7 : 1.2;
    }
}
