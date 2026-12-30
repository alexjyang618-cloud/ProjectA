using System.Text;

namespace Cue.Core.Language;

/// <summary>Compares what a field says with what was written there. Programs tell line breaks and spaces in ways of their own.</summary>
public static class FieldText
{
    /// <summary>The field still holds what Cue wrote: the words themselves, or what the field made of them right away (a phone number with dashes).</summary>
    /// <param name="after">What the field said right after Cue wrote, or null.</param>
    public static bool Holds(string now, string wrote, string? after = null) => Same(now, wrote) || after is not null && Same(now, after);

    public static bool Same(string a, string b) => a == b || Plain(a) == Plain(b);

    /// <summary>One kind of line break and of space, and no empty lines at the end: many editors keep one there. Everything else counts, a single letter too.</summary>
    public static string Plain(string text) => Even(text).TrimEnd('\n', ' ');

    /// <summary>
    /// How many characters before the cursor are exactly what was written, as the program counts them: a line break may be one or two for it, an
    /// emoji too. Null: something else stands there. Here a space at the end counts as well, because all of it is going to be deleted.
    /// </summary>
    /// <param name="before">The text of so many characters before the cursor, or of fewer where the text begins. Null: the program does not say.</param>
    public static int? Reach(string wrote, Func<int, string?> before)
    {
        var want = Even(wrote);
        if (want.Length == 0) return null;
        var tried = new HashSet<int>();
        for (var count = want.Length; count > 0 && tried.Count < 12 && tried.Add(count);)
        {
            if (before(count) is not { } text) return null;
            var now = Even(text);
            if (now == want) return count;
            if (now.Length == want.Length) return null;
            count += want.Length - now.Length;
        }
        return null;
    }

    private static string Even(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
            switch (text[i])
            {
                case '\r': sb.Append('\n'); if (i + 1 < text.Length && text[i + 1] == '\n') i++; break;
                case '\v' or '\u2028' or '\u2029': sb.Append('\n'); break;
                case '\u00a0' or '\u202f': sb.Append(' '); break;
                case '\u200b' or '\ufeff': break;
                default: sb.Append(text[i]); break;
            }
        return sb.ToString();
    }

    /// <summary>
    /// The first and the last piece of a longer text, for programs that find only short ones and none over a line break. What lies between is
    /// compared afterwards.
    /// </summary>
    public static (string First, string Last) Ends(string text, int most = 100)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return ("", "");
        string first = lines[0], last = lines[^1];
        var head = Math.Min(first.Length, most);
        var tail = Math.Max(0, last.Length - most);
        // Never half of a pair.
        if (head < first.Length && char.IsHighSurrogate(first[head - 1])) head--;
        if (tail > 0 && char.IsLowSurrogate(last[tail])) tail++;
        return (first[..head], last[tail..]);
    }
}
