using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>Makes text from the screen safe and short enough to show to Claude or to the owner.</summary>
internal static partial class Clean
{
    /// <summary>Characters nobody can see: controls, text-direction and zero-width marks, and the private icons apps use as button names.</summary>
    public static bool Hidden(Rune r) => Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse
        or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    /// <summary>Half a character (a lone surrogate) makes Normalize throw, so it becomes the replacement mark.</summary>
    public static string Valid(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (!char.IsSurrogate(s[i])) continue;
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            return string.Concat(s.EnumerateRunes());
        }
        return s;
    }

    /// <summary>One line, single spaces, nothing hidden, at most max characters.</summary>
    public static string Line(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(Math.Min(s.Length, max + 8));
        var space = false;
        foreach (var r in s.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(r) || r.Value is '\n' or '\r' or 0x2028 or 0x2029) { space = sb.Length > 0; continue; }
            if (Hidden(r)) continue;
            if (space) { sb.Append(' '); space = false; }
            sb.Append(r.ToString());
            if (sb.Length > max + 4) break;
        }
        return Cut(sb.ToString(), max);
    }

    /// <summary>Never cuts a character in half.</summary>
    public static string Cut(string s, int max)
    {
        if (s.Length <= max) return s;
        var end = Math.Max(1, max - 1);
        if (char.IsLowSurrogate(s[end]) && char.IsHighSurrogate(s[end - 1])) end--;
        return s[..end].TrimEnd() + "…";
    }

    /// <summary>
    /// Several lines inside one of our tags. Our own closing tags cannot appear in it, so text from a page cannot end the block early.
    /// A text that is too long keeps its beginning and, when tail is set, its end.
    /// </summary>
    public static string Block(string? s, int max, int tail = 0)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(Math.Min(s.Length, max * 2));
        var blank = 0;
        foreach (var raw in s.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            blank = line.Length == 0 ? blank + 1 : 0;
            if (blank > 1) continue;
            foreach (var r in line.EnumerateRunes()) if (r.Value == '\t' || !Hidden(r)) sb.Append(r.ToString());
            sb.Append('\n');
        }
        var text = Tags().Replace(sb.ToString().Trim('\n'), m => "<\u200A" + m.Value[1..]);
        if (text.Length <= max) return text;
        return tail > 0 ? $"{Cut(text, max - tail)}\n[... {text.Length - max} characters left out ...]\n{text[^tail..]}" : Cut(text, max);
    }

    /// <summary>For questions to the owner: hidden characters show up as a dot, so nothing can hide in what is approved.</summary>
    public static string Shown(string s, int max = 2000)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var r in s.EnumerateRunes()) sb.Append(r.Value is '\n' or '\t' ? r.ToString() : r.Value == '\r' ? "" : Hidden(r) ? "·" : r.ToString());
        return Cut(sb.ToString(), max);
    }

    [GeneratedRegex(@"</?\s*(?=(?:selected|text|result|request|owner)\b)", RegexOptions.IgnoreCase)] private static partial Regex Tags();
}
