using System.Text;

namespace Cue.Core.Language;

internal enum ShellTok { Word, Text, Pipe, Next, Comma }

/// <summary>
/// Reads the harmless part of PowerShell's grammar and nothing else: plain words, quoted text, pipes, commas and statement
/// ends. Anything that could compute, assign, redirect, call or hide something makes the whole line unreadable, and an
/// unreadable line is never called read-only.
/// </summary>
internal static class ShellTokens
{
    private static readonly HashSet<string> Variables = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "false", "null", "home", "pwd", "env:userprofile", "env:homepath", "env:homedrive", "env:username", "env:computername", "env:temp", "env:tmp", "env:appdata", "env:localappdata",
        "env:programfiles", "env:programdata", "env:systemroot", "env:windir", "env:systemdrive", "env:onedrive", "env:public", "env:path", "env:number_of_processors", "env:processor_identifier", "env:os",
    };

    /// <summary>Null when the line holds anything beyond that grammar.</summary>
    public static List<(ShellTok Kind, string Text)>? Read(string line)
    {
        var all = new List<(ShellTok, string)>();
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            switch (c)
            {
                case ' ' or '\t': i++; continue;
                case '\n' or '\r' or ';': all.Add((ShellTok.Next, ";")); i++; continue;
                case ',': all.Add((ShellTok.Comma, ",")); i++; continue;
                case '|':
                    if (i + 1 < line.Length && line[i + 1] == '|') return null;
                    all.Add((ShellTok.Pipe, "|")); i++; continue;
            }
            // One word, which may have quoted parts in it: C:\Users\"Alex Yang"\x
            var sb = new StringBuilder();
            var quoted = false;
            var start = i;
            for (; i < line.Length; i++)
            {
                c = line[i];
                if (c is ' ' or '\t' or '\n' or '\r' or ';' or ',' or '|') break;
                if (c is '\'' or '"')
                {
                    quoted = true;
                    var end = i + 1;
                    for (; ; end++)
                    {
                        if (end >= line.Length) return null;
                        if (line[end] == c) { if (end + 1 < line.Length && line[end + 1] == c) { end++; sb.Append(c); continue; } break; }
                        if (Odd(line[end]) || line[end] is '`' or '\n' or '\r' && c == '"') return null;
                        sb.Append(line[end]);
                        if (c == '"' && line[end] == '$' && Variable(line, end) is null) return null;
                    }
                    i = end;
                    continue;
                }
                if (c == '$')
                {
                    if (Variable(line, i) is not { } name) return null;
                    sb.Append('$').Append(name);
                    i += name.Length;
                    continue;
                }
                if (c is '`' or '(' or ')' or '{' or '}' or '<' or '>' or '&' || Odd(c) || c > 127 && !char.IsLetterOrDigit(c)) return null;
                if (i == start && c is '@' or '#') return null;
                sb.Append(c);
            }
            var word = sb.ToString();
            if (!quoted && (word is "--%" or "=" or "." || word.StartsWith("--%", StringComparison.Ordinal))) return null;
            all.Add((quoted ? ShellTok.Text : ShellTok.Word, word));
        }
        return all;
    }

    /// <summary>The name after a dollar sign, when it is one of the few that hold nothing secret and call nothing.</summary>
    private static string? Variable(string s, int at)
    {
        var end = at + 1;
        while (end < s.Length && (char.IsAsciiLetterOrDigit(s[end]) || s[end] is '_' or ':')) end++;
        var name = s[(at + 1)..end];
        // "$env:TEMP:" or $env:TEMP[0] or $home.Delete are not a plain variable any more.
        if (end < s.Length && s[end] is '[' or '.' or '(' or '?') return null;
        return Variables.Contains(name) ? name : null;
    }

    /// <summary>Quotes and dashes that PowerShell reads as the plain ones, and characters nobody sees.</summary>
    private static bool Odd(char c) => c is '“' or '”' or '„' or '‘' or '’' or '‚' or '‛' or '–' or '—' or '―' || c < ' ' && c != '\t' || c == 127
        || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.PrivateUse;
}
