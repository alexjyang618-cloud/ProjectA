using System.Globalization;
using System.Text;

namespace Cue.Core.Pc;

/// <summary>Names as people say them. Speech recognition writes "power point", "chat gpt" or "seven zip" for one and the same thing.</summary>
public static class Words
{
    private static readonly string[] Digits = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    /// <summary>Lower-case words without accents or signs. "Notepad++" gives notepad, plus, plus. "What's App" gives whats, app.</summary>
    public static List<string> Split(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        void End() { if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); } }
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '\u2019') continue;
            if (char.IsLetterOrDigit(c)) word.Append(char.ToLowerInvariant(c));
            else
            {
                End();
                if (c == '+') words.Add("plus");
                else if (c == '&') words.Add("and");
            }
        }
        End();
        return words;
    }

    /// <summary>All words in one, single digits spelled out: "7-Zip" and "seven zip" are both "sevenzip".</summary>
    public static string Squash(IEnumerable<string> words) => string.Concat(words.Select(Spell));
    public static string Squash(string text) => Squash(Split(text));

    private static string Spell(string word)
    {
        if (word == "10") return Digits[10];
        // "7zip" and "1password": a single digit at the start reads as a word. "2024" stays a number.
        if (word.Length > 0 && char.IsAsciiDigit(word[0]) && (word.Length == 1 || !char.IsAsciiDigit(word[1]))) return Digits[word[0] - '0'] + word[1..];
        return word;
    }

    /// <summary>1 for the same, 0 for nothing in common. Counts typing slips, swapped letters, and letters that sound the same.</summary>
    public static double Alike(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var plain = 1 - (double)Distance(a, b) / Math.Max(a.Length, b.Length);
        string sa = Sound(a), sb = Sound(b);
        var sound = sa.Length < 3 || sb.Length < 3 ? 0 : 0.97 * (1 - (double)Distance(sa, sb) / Math.Max(sa.Length, sb.Length));
        return Math.Max(plain, sound);
    }

    /// <summary>The same letters for the same sounds: "photo" and "foto", "quick" and "kwik".</summary>
    internal static string Sound(string s)
    {
        s = s.Replace("ph", "f").Replace("ck", "k").Replace("qu", "kw").Replace("x", "ks").Replace("ce", "se").Replace("ci", "si").Replace("cy", "sy")
            .Replace('c', 'k').Replace('z', 's').Replace('y', 'i');
        var sb = new StringBuilder();
        foreach (var c in s) if (sb.Length == 0 || sb[^1] != c) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>Edits to turn one into the other: a letter more, less, changed, or two swapped.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                var same = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + same);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    /// <summary>One line, at most this long: for names in results.</summary>
    public static string Short(string text, int most = 60)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= most) return line;
        var cut = char.IsHighSurrogate(line[most - 2]) ? most - 2 : most - 1;
        return line[..cut].TrimEnd() + "…";
    }
}
