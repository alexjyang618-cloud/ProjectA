using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

internal enum ShellTok
{
    /// <summary>A bare word, a switch or a number.</summary>
    Word,
    Text, Comma,
    /// <summary>Something worked out when it runs: a bracket, a variable, a table.</summary>
    Value,
    Block,
}

/// <summary>One command with what is written behind it. Piped: it gets what the command before it gave.</summary>
internal sealed record ShellCall(string Name, List<(ShellTok Kind, string Text)> Args, bool Piped);

/// <summary>
/// Reads the part of PowerShell that people use to look something up: commands, pipes, brackets, sums, comparisons, calculated
/// columns and plain variables. What it does not know makes the whole line unreadable, and an unreadable line is never called
/// read-only. Whether the commands it finds are harmless is decided in ShellRules.
/// </summary>
internal sealed partial class ShellReader
{
    private const int Deepest = 12;
    private readonly string s;
    private readonly HashSet<string> own = new(StringComparer.OrdinalIgnoreCase);
    private int i, depth;
    /// <summary>The word that is being read has a worked-out part.</summary>
    private bool made;

    private ShellReader(string line) => s = line;

    public List<ShellCall> Calls { get; } = [];
    /// <summary>Every piece of plain text in it, also inside sums and tables.</summary>
    public List<string> Texts { get; } = [];
    /// <summary>It puts text together while it runs, so a path or an address could be hidden in the pieces.</summary>
    public bool Builds { get; private set; }

    /// <summary>Null when the line holds anything beyond that grammar.</summary>
    public static ShellReader? Read(string line)
    {
        var r = new ShellReader(line);
        r.Lines();
        return r.i < line.Length && r.Script('\0') ? r : null;
    }

    // ---- statements ----

    private bool End => i >= s.Length;
    private char At(int ahead = 0) => i + ahead < s.Length ? s[i + ahead] : '\0';
    private void Blank() { while (At() is ' ' or '\t') i++; }
    private void Lines() { while (At() is ' ' or '\t' or '\n' or '\r' or ';') i++; }

    /// <summary>Statements up to the closing mark, which stays unread. '\0' stands for the end of the line.</summary>
    private bool Script(char close)
    {
        if (++depth > Deepest) return false;
        while (true)
        {
            Lines();
            if (End || At() == close) break;
            if (!Statement()) return false;
            Blank();
            if (!End && At() != close && At() is not (';' or '\n' or '\r')) return false;
        }
        depth--;
        return close == '\0' ? End : !End;
    }

    private bool Statement()
    {
        var back = i;
        if (At() == '$' && Name() is { } name)
        {
            Blank();
            if (At() == '=' && At(1) != '=')
            {
                // $env:Path, $PSDefaultParameterValues and the like change how everything after them behaves.
                if (!Plain().IsMatch(name) || Special().IsMatch(name)) return false;
                i++;
                if (!Pipeline()) return false;
                own.Add(name);
                return true;
            }
            i = back;
        }
        return Pipeline();
    }

    private bool Pipeline()
    {
        for (var piped = false; ; piped = true)
        {
            Blank();
            if (End) return false;
            if (char.IsAsciiLetter(At()) || At() is '?' or '%') { if (!Command(piped)) return false; }
            else if (piped || !Expression()) return false;
            Blank();
            while (Silent()) Blank();
            if (At() != '|') return true;
            if (At(1) == '|') return false;
            i++;
            while (At() is ' ' or '\t' or '\n' or '\r') i++;
        }
    }

    private bool Command(bool piped)
    {
        var m = CommandName().Match(s, i);
        if (!m.Success) return false;
        i += m.Length;
        if (!End && At() is not (' ' or '\t' or '|' or ';' or '\n' or '\r' or ')' or '}' or '{')) return false;
        var args = new List<(ShellTok, string)>();
        while (true)
        {
            Blank();
            if (End || At() is '|' or ';' or '\n' or '\r' or ')' or '}') break;
            if (Silent()) continue;
            switch (At())
            {
                case ',': args.Add((ShellTok.Comma, ",")); i++; continue;
                case '(': if (!Group() || !Members()) return false; args.Add((ShellTok.Value, "")); continue;
                case '{': i++; if (!Script('}')) return false; i++; args.Add((ShellTok.Block, "")); continue;
                case '@': if (!Collection() || !Members()) return false; args.Add((ShellTok.Value, "")); continue;
                case '$' when At(1) == '(': i++; if (!Group() || !Members()) return false; args.Add((ShellTok.Value, "")); continue;
                case '$' when Mine(): i++; Name0(); if (!Members() || !Ends()) return false; args.Add((ShellTok.Value, "")); continue;
            }
            if (Word() is not { } word) return false;
            args.Add(word);
        }
        Calls.Add(new(m.Value, args, piped));
        return true;

        bool Ends() => End || At() is ' ' or '\t' or ',' or '|' or ';' or '\n' or '\r' or ')' or '}';
    }

    /// <summary>One word, which may have quoted parts in it: C:\Users\"Alex Yang"\x</summary>
    private (ShellTok, string)? Word()
    {
        var sb = new StringBuilder();
        var quoted = false;
        var start = i;
        made = false;
        while (!End)
        {
            var c = At();
            if (c is ' ' or '\t' or '\n' or '\r' or ';' or ',' or '|' or ')' or '}') break;
            if (c is '\'' or '"') { quoted = true; if (Quote() is not { } text) return null; sb.Append(text); continue; }
            if (c == '$')
            {
                var at = i;
                if (Name() is not { } name || !Known.Contains(name) || At() is '[' or '.' or '(' or '?') return null;
                sb.Append(s, at, i - at);
                continue;
            }
            if (c is '`' or '(' or '{' or '<' or '>' or '&' || Odd(c) || c > 127 && !char.IsLetterOrDigit(c) || i == start && c is '@' or '#') return null;
            sb.Append(c);
            i++;
        }
        var word = sb.ToString();
        if (!quoted && (word is "=" or "." || word.StartsWith("--%", StringComparison.Ordinal))) return null;
        Texts.Add(word);
        return (made ? ShellTok.Value : quoted ? ShellTok.Text : ShellTok.Word, word);
    }

    /// <summary>Text between quotes, without them.</summary>
    private string? Quote()
    {
        var q = At();
        var sb = new StringBuilder();
        for (i++; ; i++)
        {
            if (End) return null;
            var c = At();
            if (c == q) { if (At(1) == q) { i++; sb.Append(q); continue; } i++; return sb.ToString(); }
            if (Odd(c) || c is '\n' or '\r') return null;
            if (q == '"' && c == '`') { if (At(1) is not ('n' or 't' or 'r')) return null; i++; sb.Append(' '); continue; }
            if (q == '"' && c == '$')
            {
                if (At(1) == '(') { i++; if (!Group()) return null; Builds = made = true; i--; sb.Append('$'); continue; }
                var at = i;
                var mine = Mine();
                if (Name() is not { } name || !mine && (!Known.Contains(name) || At() is '[' or '.' or '(' or '?')) return null;
                if (mine) Builds = made = true;
                sb.Append(s, at, i - at);
                i--;
                continue;
            }
            sb.Append(c);
        }
    }

    /// <summary>2>$null and 2>&amp;1: they only keep errors quiet.</summary>
    private bool Silent()
    {
        var m = Quiet().Match(s, i);
        if (m.Success) i += m.Length;
        return m.Success;
    }

    // ---- sums and comparisons ----

    private bool Expression()
    {
        if (++depth > Deepest || !Operand()) return false;
        while (true)
        {
            Blank();
            if (At() == ',') { i++; if (!Operand()) return false; continue; }
            if (!Operator()) break;
            if (!Operand()) return false;
        }
        depth--;
        return true;
    }

    private bool Operator()
    {
        var m = Between().Match(s, i);
        if (!m.Success) return false;
        i += m.Length;
        // These make new text out of pieces.
        Builds |= m.Value.ToLowerInvariant().TrimStart('-') is "+" or "f" or "join" or "replace" or "creplace" or "ireplace";
        return true;
    }

    private bool Operand()
    {
        while (true)
        {
            while (At() is ' ' or '\t' or '\n' or '\r') i++;
            var unary = Before().Match(s, i);
            if (!unary.Success) break;
            i += unary.Length;
            Builds |= unary.Value.EndsWith("join", StringComparison.OrdinalIgnoreCase);
        }
        var number = Number().Match(s, i);
        if (number.Success) { i += number.Length; return true; }
        switch (At())
        {
            case '\'' or '"': if (Quote() is not { } text) return false; Texts.Add(text); return Members();
            case '(': return Group() && Members();
            case '@': return Collection() && Members();
            case '{': i++; if (!Script('}')) return false; i++; return true;
            case '$' when At(1) == '(': i++; return Group() && Members();
            case '$':
                var mine = Mine();
                return Name() is { } name && (mine || Known.Contains(name)) && Members();
            case '[': return Type();
            default: return false;
        }
    }

    private bool Group()
    {
        i++;
        if (!Script(')')) return false;
        i++;
        return true;
    }

    /// <summary>@( ... ) or @{ name = value; ... }</summary>
    private bool Collection()
    {
        i++;
        if (At() == '(') return Group();
        if (At() != '{' || ++depth > Deepest) return false;
        i++;
        while (true)
        {
            Lines();
            if (End) return false;
            if (At() == '}') { i++; depth--; return true; }
            if (At() is '\'' or '"') { if (Quote() is null) return false; }
            else
            {
                var key = CommandName().Match(s, i);
                if (!key.Success) return false;
                i += key.Length;
            }
            Blank();
            if (At() != '=') return false;
            i++;
            if (!Pipeline()) return false;
            Blank();
            if (At() is not (';' or '\n' or '\r' or '}')) return false;
        }
    }

    /// <summary>What follows a value: .Name, .ToString('d'), [0]. Reading a property changes nothing; of the methods only a few are known to.</summary>
    private bool Members()
    {
        while (true)
        {
            if (At() == '[')
            {
                i++;
                if (!Expression()) return false;
                Blank();
                if (At() != ']') return false;
                i++;
                continue;
            }
            if (At() != '.' || !char.IsAsciiLetter(At(1))) return true;
            i++;
            var name = Letters();
            if (At() == '(' && !(Methods.Contains(name) && Arguments())) return false;
        }
    }

    private bool Arguments()
    {
        i++;
        Blank();
        if (At() != ')') { if (!Expression()) return false; Blank(); }
        if (At() != ')') return false;
        i++;
        return true;
    }

    /// <summary>[int]$x or [math]::Round(...)</summary>
    private bool Type()
    {
        var m = TypeName().Match(s, i);
        if (!m.Success) return false;
        i += m.Length;
        var type = m.Groups[1].Value.ToLowerInvariant();
        if (type.StartsWith("system.", StringComparison.Ordinal)) type = type[7..];
        // A row of numbers to letters: a monitor's name comes that way. Single letters are how commands are hidden.
        if (type is "char" && m.Value.EndsWith("[]]", StringComparison.Ordinal)) { Builds = true; return At() != ':' && Operand(); }
        if (At() != ':') return Casts.Contains(type) && Operand();
        if (At(1) != ':' || !Statics.TryGetValue(type, out var members)) return false;
        i += 2;
        var name = Letters();
        if (!members.Contains(name)) return false;
        Builds |= name is "join" or "format" or "concat";
        return (At() != '(' || Arguments()) && Members();
    }

    // ---- names ----

    private string Letters()
    {
        var start = i;
        while (char.IsAsciiLetterOrDigit(At()) || At() == '_') i++;
        return s[start..i].ToLowerInvariant();
    }

    /// <summary>The name after a dollar sign. Without one nothing is taken: PowerShell reads a lone "$" as a command of that name.</summary>
    private string? Name()
    {
        if (At() != '$') return null;
        i++;
        if (Name0() is { Length: > 0 } name) return name;
        i--;
        return null;
    }

    private string Name0()
    {
        var start = i;
        while (char.IsAsciiLetterOrDigit(At()) || At() == '_' || At() == ':' && char.IsAsciiLetter(At(1))) i++;
        return s[start..i];
    }

    /// <summary>A variable of this line, or the item a block is working on.</summary>
    private bool Mine()
    {
        var back = i;
        var name = Name();
        i = back;
        return name is not null && (name is "_" || name.Equals("psitem", StringComparison.OrdinalIgnoreCase) || own.Contains(name));
    }

    /// <summary>Variables that hold nothing secret and call nothing.</summary>
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "false", "null", "home", "pwd", "pid", "psversiontable", "env:userprofile", "env:homepath", "env:homedrive", "env:username", "env:computername", "env:temp", "env:tmp", "env:appdata", "env:localappdata",
        "env:programfiles", "env:programdata", "env:systemroot", "env:windir", "env:systemdrive", "env:onedrive", "env:public", "env:path", "env:number_of_processors", "env:processor_identifier", "env:os",
    };

    private static readonly HashSet<string> Methods =
    [
        "tostring", "adddays", "addhours", "addminutes", "addseconds", "addmonths", "addyears", "subtract", "substring", "split", "trim", "trimstart", "trimend", "toupper", "tolower",
        "startswith", "endswith", "contains", "indexof", "lastindexof", "padleft", "padright", "touniversaltime", "tolocaltime", "toshortdatestring", "tolongdatestring", "toshorttimestring", "getenumerator",
    ];

    private static readonly HashSet<string> Casts = ["int", "int32", "int64", "uint32", "uint64", "long", "double", "float", "single", "decimal", "string", "datetime", "timespan", "bool", "array", "object", "version", "pscustomobject", "ordered"];

    private static readonly Dictionary<string, HashSet<string>> Statics = new()
    {
        ["math"] = ["round", "floor", "ceiling", "abs", "max", "min", "sqrt", "pow", "truncate", "log", "log10", "sign", "pi", "e"],
        ["datetime"] = ["now", "utcnow", "today", "parse", "parseexact", "daysinmonth", "isleapyear"],
        ["timespan"] = ["fromdays", "fromhours", "fromminutes", "fromseconds", "frommilliseconds", "zero"],
        ["environment"] = ["osversion", "machinename", "username", "processorcount", "tickcount", "tickcount64", "is64bitoperatingsystem", "version", "getfolderpath", "getlogicaldrives"],
        ["string"] = ["isnullorempty", "isnullorwhitespace", "join", "format", "concat"],
        ["io.path"] = ["getfilename", "getextension", "getfilenamewithoutextension", "getdirectoryname"],
        ["io.driveinfo"] = ["getdrives"],
    };

    /// <summary>Quotes and dashes that PowerShell reads as the plain ones, and characters nobody sees.</summary>
    private static bool Odd(char c) => c is '“' or '”' or '„' or '‘' or '’' or '‚' or '‛' or '–' or '—' or '―' || c < ' ' && c != '\t' || c == 127
        || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse;

    [GeneratedRegex(@"\G(?:[?%]|[a-z][a-z0-9_.-]*)", RegexOptions.IgnoreCase)] private static partial Regex CommandName();
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.IgnoreCase)] private static partial Regex Plain();
    [GeneratedRegex(@"preference$|^(?:ps\w*|ofs|profile|input|args|error|host|home|pwd|pid|true|false|null|this|matches|executioncontext|shellid|_)$", RegexOptions.IgnoreCase)] private static partial Regex Special();
    [GeneratedRegex(@"\G(?:[12*]?>\s*\$null|2>&1)(?=[\s|;)}]|$)", RegexOptions.IgnoreCase)] private static partial Regex Quiet();
    [GeneratedRegex(@"\G(?:-[ci]?(?:eq|ne|gt|ge|lt|le|like|notlike|match|notmatch|contains|notcontains|in|notin|replace|split|join)\b|-(?:and|or|xor|is|isnot|as|f|band|bor|shl|shr)\b|\.\.|[*/%+]|-(?![a-z]))", RegexOptions.IgnoreCase)] private static partial Regex Between();
    [GeneratedRegex(@"\G(?:!|-not\b|-join\b|-split\b|-(?=[\d($])|\+(?=[\d($]))", RegexOptions.IgnoreCase)] private static partial Regex Before();
    [GeneratedRegex(@"\G(?:0x[0-9a-f]+|\d+(?:\.\d+)?(?:e[+-]?\d+)?(?:l|d|kb|mb|gb|tb|pb)?)(?![\w])", RegexOptions.IgnoreCase)] private static partial Regex Number();
    [GeneratedRegex(@"\G\[([a-z][a-z0-9.]*)(?:\[\])?\]", RegexOptions.IgnoreCase)] private static partial Regex TypeName();
}
