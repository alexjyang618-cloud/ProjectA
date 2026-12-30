using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>How a backslash reads: in Text it escapes, in Path and Command it is mostly just a backslash.</summary>
internal enum QuoteMode { Text, Path, Command }

/// <summary>Reads the arguments of a step. A small model forgets a quote now and then; what it meant is still clear.</summary>
internal static partial class Quoted
{
    public static bool IsDouble(char c) => c is '"' or '“' or '”' or '„' or '‟' or '«' or '»' or '＂';
    private static bool IsSingle(char c) => c is '\'' or '‘' or '’' or '`';

    /// <summary>The last argument of a line: everything between the outer quotes, or the bare rest. Null when text follows the closing quote.</summary>
    public static string? Last(string raw, QuoteMode mode, out bool quoted)
    {
        var s = raw.Trim();
        quoted = false;
        if (s.Length == 0) return null;
        if (IsDouble(s[0]))
        {
            quoted = true;
            var body = TailAfterQuote().Replace(s, m => m.Groups[1].Value);
            if (body.Length > 1 && IsDouble(body[^1]) && !(mode == QuoteMode.Text && Escaped(body, body.Length - 1) && body.Count(c => c == '"') > 2))
                return Unescape(body[1..^1], mode);
            var close = Close(s, 1);
            return close < 0 ? Unescape(s[1..], mode) : null; // no closing quote at all: the line was cut or the quote forgotten
        }
        if (IsSingle(s[0]) && s.Length > 2)
        {
            var body = s.TrimEnd('.', ' ');
            if (IsSingle(body[^1]) && body.Length > 2) { quoted = true; return Unescape(body[1..^1], mode); }
        }
        if (IsDouble(s[^1]) && s.Count(IsDouble) % 2 == 1) s = s[..^1].TrimEnd();
        return s.Length == 0 ? null : Unescape(s, mode);
    }

    public static string? Last(string raw, QuoteMode mode = QuoteMode.Text) => Last(raw, mode, out _);

    /// <summary>The first argument, quoted or one bare word, and what is left after it.</summary>
    public static string? First(string raw, QuoteMode mode, out string rest)
    {
        var s = raw.TrimStart();
        rest = "";
        if (s.Length == 0) return null;
        if (IsDouble(s[0]))
        {
            for (var i = Close(s, 1); i >= 0; i = Close(s, i + 1))
            {
                if (i + 1 < s.Length && !char.IsWhiteSpace(s[i + 1])) continue;
                rest = s[(i + 1)..].TrimStart();
                return Unescape(s[1..i], mode);
            }
            return Unescape(s[1..], mode);
        }
        var end = 0;
        while (end < s.Length && !char.IsWhiteSpace(s[end])) end++;
        rest = s[end..].TrimStart();
        return s[..end];
    }

    /// <summary>One pair of quotes, and behind it nothing that says anything.</summary>
    public static bool Ends(string s) => TailAfterQuote().Replace(s.Trim(), m => m.Groups[1].Value) is { Length: > 1 } body && IsDouble(body[^1]) && Close(body, 1) == body.Length - 1;

    private static int Close(string s, int from)
    {
        for (var i = from; i < s.Length; i++) if (IsDouble(s[i]) && !Escaped(s, i)) return i;
        return -1;
    }

    private static bool Escaped(string s, int at)
    {
        var n = 0;
        for (var i = at - 1; i >= 0 && s[i] == '\\'; i--) n++;
        return n % 2 == 1;
    }

    public static string Unescape(string s, QuoteMode mode)
    {
        if (!s.Contains('\\')) return s;
        if (mode == QuoteMode.Text && WholePath().IsMatch(s)) mode = QuoteMode.Path;
        var sb = new StringBuilder(s.Length);
        var i = 0;
        if (mode == QuoteMode.Path && s.StartsWith(@"\\", StringComparison.Ordinal))
        {
            sb.Append(@"\\"); // a network path keeps its two leading backslashes, whether or not they were escaped
            while (i < s.Length && s[i] == '\\') i++;
        }
        for (; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 == s.Length) { sb.Append(s[i]); continue; }
            var next = s[i + 1];
            if (IsDouble(next)) { sb.Append(next); i++; continue; }
            if (next == '\\') { sb.Append(mode == QuoteMode.Command ? @"\\" : @"\"); i++; continue; }
            if (mode != QuoteMode.Text || InPath(s, i)) { sb.Append('\\'); continue; }
            switch (next)
            {
                case 'n': sb.Append('\n'); i++; break;
                case 't': sb.Append('\t'); i++; break;
                case 'r': i++; break;
                case '/' or '\'': sb.Append(next); i++; break;
                case 'u' when i + 6 <= s.Length && ushort.TryParse(s.AsSpan(i + 2, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var code):
                    sb.Append((char)code); i += 5; break;
                default: sb.Append('\\'); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>"Look in C:\new" must not turn into a line break: inside a word that starts like C:\x the backslash stays.</summary>
    private static bool InPath(string s, int at)
    {
        var start = at;
        while (start > 0 && !char.IsWhiteSpace(s[start - 1])) start--;
        if (PathWord().IsMatch(s[start..Math.Min(s.Length, at + 2)])) return true;
        // C:\Program Files\nodejs has a space in it. Only names written large are taken for folders then, and only when a small letter goes on:
        // behind "in C:\Reports please" or before "Thanks" it is a line break.
        return at + 2 < s.Length && char.IsAsciiLetterLower(s[at + 2]) && SpacedPath().IsMatch(s[..at]);
    }

    /// <summary>A full stop, comma or a remark in brackets after the closing quote says nothing.</summary>
    [GeneratedRegex(@"([""“”»＂])(?:\s*[.,;]|\s+(?:\([^""]*\)|(?:#|//|--|—)\s[^""]*))\s*$")] private static partial Regex TailAfterQuote();
    [GeneratedRegex(@"^(?:[A-Za-z]:\\(?!\\)|\\\\[^\\\s]+\\)[^\r\n]*$")] private static partial Regex WholePath();
    [GeneratedRegex(@"^[""'(\[]*(?:[A-Za-z]:|~|%\w+%)\\(?:[^\\]|$)")] private static partial Regex PathWord();
    [GeneratedRegex(@"(?:^|[\s""'(\[])(?:[A-Za-z]:|~|%\w+%)(?:\\(?:[^\s\\""<>|]+|[\p{Lu}\d(][^\s\\""<>|.]*(?: [\p{Lu}\d(-][^\s\\""<>|.]*)+))+$")] private static partial Regex SpacedPath();
}
