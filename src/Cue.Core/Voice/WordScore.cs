using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>
/// How many words of a sentence the recogniser got wrong. Both sides are tidied as <see cref="HeardText"/> does it, and what is
/// only written another way is no error: capitals, signs, "25" for "twenty-five", "5:30" for "five thirty", "Out look" for "Outlook".
/// </summary>
public static partial class WordScore
{
    /// <summary>The words as they are compared: small letters, no signs, numbers as words.</summary>
    public static IReadOnlyList<string> Words(string text)
    {
        var s = HeardText.Clean(text.Replace('\u2019', '\'').Replace('\u2018', '\'')).ToLowerInvariant();
        s = DottedLetters().Replace(s, m => m.Value.Replace(".", ""));
        s = Money().Replace(s, m => m.Groups["n"].Value + (m.Value[0] switch { '$' => " dollars ", '€' => " euros ", _ => " pounds " }));
        s = Glued().Replace(s, " $1");
        s = s.Replace("%", " percent ").Replace("&", " and ");
        s = Clock().Replace(s, m => " " + NumberWords.Say(m.Groups["h"].Value) + (m.Groups["m"].Value is var min && min == "00" ? " " : min[0] == '0' ? " oh " + NumberWords.Say(min[1..]) + " " : " " + NumberWords.Say(min) + " "));
        s = Ordinal().Replace(s, m => " " + NumberWords.Ordinal(long.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture)) + " ");
        s = Number().Replace(s, m => " " + NumberWords.Say(m.Value) + " ");
        var words = Word().Matches(s).Select(m => m.Value).ToList();
        // "A hundred and five" and 105 are one number, however the recogniser writes it.
        for (var i = words.Count - 2; i > 0; i--)
            if (words[i] == "and" && words[i - 1] is ("hundred" or "thousand") && Counts.Contains(words[i + 1])) words.RemoveAt(i);
        return words;
    }

    /// <summary>Words left out, put in or taken for others. A name written in two parts, or two words in one, is no error.</summary>
    public static int Errors(IReadOnlyList<string> want, IReadOnlyList<string> heard)
    {
        var d = new int[want.Count + 1, heard.Count + 1];
        for (var i = 0; i <= want.Count; i++)
            for (var j = 0; j <= heard.Count; j++)
            {
                if (i == 0 || j == 0) { d[i, j] = i + j; continue; }
                var best = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (want[i - 1] == heard[j - 1] ? 0 : 1));
                if (j > 1 && heard[j - 2] + heard[j - 1] == want[i - 1]) best = Math.Min(best, d[i - 1, j - 2]);
                if (i > 1 && want[i - 2] + want[i - 1] == heard[j - 1]) best = Math.Min(best, d[i - 2, j - 1]);
                d[i, j] = best;
            }
        return d[want.Count, heard.Count];
    }

    private static readonly HashSet<string> Counts =
    [
        "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen",
        "eighteen", "nineteen", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety",
    ];

    // "p.m.", "U.S."
    [GeneratedRegex(@"\b(?:\p{L}\.){2,}|\b[ap]\.m\b")] private static partial Regex DottedLetters();
    [GeneratedRegex(@"[$€£]\s?(?<n>\d[\d,]*(?:\.\d+)?)")] private static partial Regex Money();
    // "7pm", but not "3rd"
    [GeneratedRegex(@"(?<=\d)(am|pm)\b")] private static partial Regex Glued();
    [GeneratedRegex(@"(?<![\d:])(?<h>\d{1,2}):(?<m>[0-5]\d)(?![\d:])")] private static partial Regex Clock();
    [GeneratedRegex(@"(?<![\d.,])(?<n>\d{1,9})(?:st|nd|rd|th)\b")] private static partial Regex Ordinal();
    [GeneratedRegex(@"\d+(?:,\d{3})*(?:\.\d+)?")] private static partial Regex Number();
    [GeneratedRegex(@"[\p{L}\p{Nd}]+(?:'\p{L}+)*")] private static partial Regex Word();
}
