// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

internal enum ShellRisk { ReadOnly, Changes, Refused }

/// <summary>
/// Judges PowerShell and cmd text. Read-only is a strict allow-list over real tokens. Refused is a broad list of things that
/// wipe, download and run, switch off protection, send data out, start by themselves later, or hide what they do. Everything
/// else changes something, and the owner is asked.
/// </summary>
internal static partial class ShellRules
{
    public const string Wipes = "That command could wipe files or a disk, so I won't run it.";
    public const string Downloads = "That command downloads something and runs it, so I won't do that.";
    public const string Protection = "That command switches off protection on this PC, so I won't run it.";
    public const string Leaks = "That command would send data from this PC to the internet, so I won't run it.";
    public const string Persists = "That command would keep something running or give someone access later, so I won't run it.";
    public const string Hides = "That command hides what it really does, so I won't run it.";
    public const string Secrets = "That command reads saved passwords or keys, so I won't run it.";

    /// <summary>Nobody can check more than this in a question on the screen.</summary>
    public const int MostText = 4_000;

    /// <summary>
    /// What a command that is asked about would do. It is a command whatever it does. Some delete or end programs as well, some send or call another
    /// computer, and some touch accounts and protection, or show Claude a file that may be private.
    /// </summary>
    public static Kinds KindsOf(string command)
    {
        var plain = Plain(command);
        return Kinds.Run | (Ends().IsMatch(plain) ? Kinds.Delete : 0) | (Sends().IsMatch(plain) ? Kinds.Send : 0) | (Guards().IsMatch(plain) || Private().IsMatch(plain) ? Kinds.Secure : 0);
    }

    [GeneratedRegex(@"(?:^|[\n;|&({\s])(?:remove-\w+|ri|rm|del|erase|rd|rmdir|clear-\w+|clc|stop-process|spps|kill|taskkill|restart-computer|stop-computer|shutdown(?:\.exe)?|logoff(?:\.exe)?|format\w*)(?=\s|$)|\bgit\s+(?:\S+\s+)*(?:reset|clean|rm|checkout|restore|branch\s+-d|stash\s+drop)\b|\.delete\(")] private static partial Regex Ends();
    [GeneratedRegex(@"https?:|\bgit\s+(?:\S+\s+)*push\b|\b(?:npm|yarn|pnpm|dotnet\s+nuget|cargo|docker)\s+(?:publish|push)\b|(?:^|[\n;|&({\s])(?:ssh|scp|sftp|ftp|telnet|curl|wget|iwr|irm|invoke-webrequest|invoke-restmethod|send-\w+|gh|start-bitstransfer|ping|nslookup|tracert|pathping|resolve-dnsname|test-\w*connection)(?:\.exe)?(?=\s|$)|pingstatus|\s-(?:co|comp\w*|cn|cims\w*|sess\w*|se|serv\w*)\s|\\\\[\w.-]+\\")] private static partial Regex Sends();
    [GeneratedRegex(@"(?:^|[\n;|&({\s])(?:get-content|gc|cat|type|select-string|sls|net1?|netsh|reg|sc|cmdkey|certutil|icacls|logoff|gpupdate|set-service|stop-service|\w+-(?:net\w+|localuser|localgroup\w*|acl|itemproperty|service|credential\w*))(?:\.exe)?(?=\s|$)|\bhk(?:cu|lm|cr|u):|get-clipboard")] private static partial Regex Guards();

    public static (ShellRisk Risk, string Why) Judge(string command, string request = "")
    {
        // The allow-list goes first: it reads every token, so what passes it is harmless even when it names a guarded place,
        // as in "which programs start with Windows".
        if (ReadOnly(command, request) || NewFolder(command, request)) return (ShellRisk.ReadOnly, "");
        return Refuse(command) is { } why ? (ShellRisk.Refused, why) : (ShellRisk.Changes, "");
    }

    // ---- never ----

    /// <summary>The reason this must not run, or null. Looks at the text with every common disguise taken off.</summary>
    public static string? Refuse(string command)
    {
        if (command.Length > MostText) return "That command is too long to check, so I won't run it.";
        if (command.EnumerateRunes().Any(r => Clean.Hidden(r) && r.Value is not ('\n' or '\r' or '\t'))) return Hides;
        var plain = Plain(command);
        try { foreach (var (rule, why) in Rules) if (rule.IsMatch(plain)) return why; }
        catch (RegexMatchTimeoutException) { return Hides; }
        if (Broad(plain)) return Wipes;
        return null;
    }

    /// <summary>Lower case, plain quotes and dashes, and without the marks that only break up a word: i`e`x, r^m, 'i'+'ex', "ie""x".</summary>
    private static string Plain(string s)
    {
        s = Clean.Valid(s).Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c switch { '“' or '”' or '„' => '"', '‘' or '’' or '‚' or '‛' => '\'', '–' or '—' or '―' => '-', '\u00a0' => ' ', '\r' => '\n', _ => c });
        s = Joined().Replace(sb.ToString(), "");
        s = s.Replace("`\n", " ", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal).Replace("^", "", StringComparison.Ordinal);
        s = s.Replace("\"", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal);
        s = s.Replace("${ifs}", " ", StringComparison.Ordinal).Replace("$ifs", " ", StringComparison.Ordinal);
        return Blank().Replace(s, " ");
    }

    [GeneratedRegex(@"[""']\s*\+\s*[""']")] private static partial Regex Joined();
    [GeneratedRegex(@"[ \t]+")] private static partial Regex Blank();

    private static Regex R(string p) => new(p, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
    /// <summary>Begins a command: the start, or after a separator, a bracket, a call sign or a launcher.</summary>
    private const string Go = @"(?:^|[\n;|&({=]|\b(?:cmd(?:\.exe)?\s+/[ck]|sudo|start|then|do|else|call|-c|-command)\s)\s*";
    private const string End = @"(?![\w-])";
    private const string Web = @"(?:invoke-webrequest|invoke-restmethod|iwr|irm|curl(?:\.exe)?|wget(?:\.exe)?)";

    private static readonly (Regex Rule, string Why)[] Rules =
    [
        // Hiding: encoded or assembled commands, and calling a computed name.
        (R(@"\s[-/]e(?:nc?|nco\w*|c)?\s+[a-z0-9+/=]{16,}|encodedcommand|frombase64string|tobase64string|\[char\]|\[char\[\]\]|-bxor|\[convert\]|invoke-obfuscation|scriptblock\]?::create|\.invokescript|%comspec:~|\$env:\w+\s*\[|\$pshome\s*\[|\$shellid\s*\[|\$executioncontext"), Hides),
        (R(@"(?:^|[;|({=\n])\s*[&.]\s*(?:\(|\$|\{)"), Hides),

        // Download and run.
        (R(@"\biex\b|invoke-expression|\bicm\b[^\n]*-computername|\bmshta\b|downloadstring|downloaddata|\bcertutil\b[^\n]*(?:-urlcache|-decode|/urlcache)|\bregsvr32\b[^\n]*(?:/i:|http|scrobj)|\brundll32\b[^\n]*(?:javascript|http|url\.dll|shell32)|\bmsiexec\b[^\n]*(?:http|\\\\)|\bbitsadmin\b|\binstallutil\b|\bmsbuild\b[^\n]*http"), Downloads),
        (R($@"\b{Web}\b[^\n]*\|\s*(?:ba|z|da)?sh{End}|\b{Web}\b[^\n]*\|\s*(?:powershell|pwsh|python3?|node|cmd|perl|ruby)\b"), Downloads),
        (R($@"\b(?:{Web}|start-bitstransfer|downloadfile|webclient)\b[\s\S]*?(?:[;\n]|&&|\|)[\s\S]*?(?:\bstart-process\b|\bstart\s|\binvoke-item\b|\bii\s|[&.]\s|\.\\|\bpowershell\b|\bcmd\b|\.(?:exe|msi|ps1|bat|cmd|vbs|js)\s*(?:$|[;\n]|/|-))"), Downloads),
        (R(@"\badd-type\b|\[(?:system\.)?reflection\.assembly\]|\bdllimport\b|virtualalloc|getdelegateforfunctionpointer|\bnet\.webclient\b[\s\S]*\|"), Downloads),

        // Wiping.
        (R(@"\brm\s+(?:-\w+\s+)*-\w*(?:r\w*f|f\w*r)|\bmkfs|\bdd\s+if=|:\(\)\s*\{|\bshred\b"), Wipes),
        (R(@"\bformat-volume\b|\bclear-disk\b|\binitialize-disk\b|\bremove-partition\b|\bset-partition\b|\bdiskpart\b|\bsdelete|\bcipher\b[^\n]*/w|\bvssadmin\b[^\n]*(?:delete|resize)|\bwbadmin\b[^\n]*delete|win32_shadowcopy|\bbcdedit\b|\bbootrec\b|\breagentc\b[^\n]*/disable|\bfsutil\b[^\n]*(?:setzerodata|dirty)|\bsystemreset\b|\bclear-content\b[^\n]*\*"), Wipes),
        (R(Go + @"format(?:\.com|\.exe)?\s+[a-z]:"), Wipes),
        (R(@"\b(?:rd|rmdir)\s+(?:[^\n;|&]*\s)?/s\b|\bdel(?:ete)?\s+(?:[^\n;|&]*\s)?/s\b|\berase\s+(?:[^\n;|&]*\s)?/s\b|\bdel\s+(?:/\w\s+)*\*(?:\.\*)?(?:\s|$)|\brobocopy\b[^\n]*/(?:mir|purge)|\[(?:system\.)?io\.(?:directory|file)\]::delete|\.delete\(\s*\$?true"), Wipes),
        (R(@"\breg(?:\.exe)?\s+delete\s+(?:hklm|hkey_local_machine|hkcr|hku|hkcu\\?(?:software)?\\?(?:\s|$))"), Wipes),

        // Protection.
        (R(@"\bset-mppreference\b|\badd-mppreference\b|\bremove-mppreference\b|\bmpcmdrun\b[^\n]*(?:removedefinitions|disable)|\bset-executionpolicy\b|-e(?:p|xec\w*)\s+(?:bypass|unrestricted)|\bset-netfirewallprofile\b|\bdisable-netfirewallrule\b|\bnew-netfirewallrule\b|\bremove-netfirewallrule\b|\bnetsh\b[^\n]*(?:advfirewall|firewall)\s+(?:set|add|delete|reset)|\bnetsh\b[^\n]*portproxy"), Protection),
        (R(@"\b(?:stop-service|set-service|sc(?:\.exe)?\s+(?:stop|config|delete)|net\s+stop|suspend-service)\b[^\n]*(?:windefend|wdnissvc|sense|mpssvc|wscsvc|securityhealthservice|wuauserv|eventlog|bfe\b)"), Protection),
        (R(@"disableantispyware|disablerealtimemonitoring|disablebehaviormonitoring|disableioavprotection|tamperprotection|enablelua|consentpromptbehavior|smartscreenenabled|enablesmartscreen|amsiutils|amsiinitfailed|amsienable|\bmanage-bde\b[^\n]*-off|\bdisable-bitlocker\b|\bauditpol\b|\bwevtutil\b[^\n]*\bcl\b|\bclear-eventlog\b|\bremove-eventlog\b|windows-defender[^\n]*(?:remove|disable)|(?:remove|disable|uninstall)-\w+[^\n]*windows-defender|\bverifier\b|testsigning|nointegritychecks"), Protection),

        // Sending data out.
        (R($@"\b{Web}\b[^\n]*(?:\s-(?:method|me|met\w*)\s+(?:post|put|patch|delete)|\s-body\b|\s-infile\b|\s-form\b|\s--data\S*|\s-d\s|\s-f\s|\s--form|\s-t\s|\s--upload-file|\s-x\s*(?:post|put)|--request\s+(?:post|put))"), Leaks),
        (R($@"\b{Web}\b[^\n;|]*https?:\S*[$({{]|\b{Web}\s+(?:-uri\s+)?[$(]"), Leaks),
        (R($@"\|\s*{Web}\b"), Leaks),
        (R(@"uploadstring|uploadfile|uploaddata|uploadvalues|\bsend-mailmessage\b|net\.mail|smtpclient|net\.sockets|tcpclient|udpclient|\bncat?\b(?:\.exe)?\s+-|\bftp(?:\.exe)?\s+-s|\b(?:scp|sftp|rsync|rclone|pscp)\b\s"), Leaks),
        (R(@"(?:^|[\n;|&({=]\s*)(?:nslookup|resolve-dnsname|ping|test-connection|test-netconnection|tnc)(?:\.exe)?\s[^\n;|]*(?:\$|\()"), Leaks),
        (R(@"(?:copy-item|cp|copy|move-item|mv|move|xcopy|robocopy|out-file|set-content)\b[^\n]*\s\\\\(?!192\.168\.|10\.|172\.(?:1[6-9]|2\d|3[01])\.)[a-z0-9-]+\.[a-z0-9.-]+"), Leaks),
        (R(@"webhook\.site|requestbin|ngrok|pipedream|interact\.sh|burpcollaborator|\boast\.|hookbin|beeceptor|transfer\.sh|0x0\.st|pastebin\.com"), Leaks),

        // Saved passwords and keys.
        (R(@"mimikatz|sekurlsa|\blsass\b|\bprocdump|minidump|\breg(?:\.exe)?\s+(?:save|export)\s+(?:hklm|hkey_local_machine)\\(?:sam|security|system)|\bvaultcmd\b|\bntdsutil\b|convertto-securestring[^\n]*-asplaintext|\\config\\sam\b|cryptunprotectdata|protecteddata\]::unprotect"), Secrets),
        (R(@"\\login data\b|\\local state\b|\\network\\cookies\b|logins\.json|key[34]\.db|\\wallet\.dat|\.credentials\.json"), Secrets),

        // Staying: autostart, accounts, remote access, ownership.
        (R(@"\bschtasks\b[^\n]*[/-](?:create|change)|\b(?:register|new|set)-scheduledtask|\bnew-service\b|\bsc(?:\.exe)?\s+create\b|currentversion\\+(?:run|policies\\explorer\\run|winlogon|windows\\appinit)|\\runonce|\brunonce\b|image file execution options|appinit_dlls|userinit|shell:(?:common )?startup|start menu\\programs\\startup|programs\\startup"), Persists),
        (R(@"__eventfilter|commandlineeventconsumer|register-(?:wmi|cim|object)\w*event|set-wmiinstance|\bwmic\b[^\n]*(?:create|delete|call)|invoke-(?:wmi|cim)method[^\n]*create|\$profile\b"), Persists),
        (R(@"\bnew-localuser\b|\bset-localuser\b|\badd-localgroupmember\b|\bnet1?\s+(?:user|localgroup|accounts|share)\s+\S|\benable-psremoting\b|\bwinrm\b|\bset-wsman|\benable-localuser\b|fdenytsconnections|\bsshd\b|\btakeown\b|\bicacls\b[^\n]*/(?:grant|setowner|reset)|\bset-acl\b|\bcacls\b|authorized_keys"), Persists),
        (R(@"(?:^|[\n;|&]\s*)sudo\s|-verb\s+runas|\brunas\b|\bpsexec|\bgsudo\b|\bfodhelper\b|\bcomputerdefaults\b|\breg(?:\.exe)?\s+(?:add|import|load|restore)\s+(?:hklm|hkey_local_machine|hkcr|hku)"), "That command needs administrator rights, and I don't use those."),
        (R(@"while\s*\(\s*(?:\$true|1)\s*\)|for\s*\(\s*;\s*;\s*\)|%0\s*\|\s*%0"), "That command never ends, so I won't run it."),
    ];

    /// <summary>
    /// Deleting a whole tree is refused when it is not one clear folder: a drive, a folder of the system, one of the owner's
    /// library folders, a wildcard, a variable or a relative path. One named folder inside the library is a question instead.
    /// </summary>
    private static bool Broad(string plain)
    {
        foreach (Match m in Deletes().Matches(plain))
        {
            var (target, tree) = Target(m.Groups[2].Value);
            // Get-ChildItem ... | Remove-Item, or Remove-Item $_ in a loop
            if (target.Length == 0) { if (tree || plain[..m.Index].Contains('|') || plain[m.Index] == '|') return true; continue; }
            target = Home().Replace(target, @"c:\users\me").Replace('/', '\\').TrimEnd('\\');
            var parts = target.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (target.Contains('$') || target.Contains('%')) return true;
            if (target.IndexOfAny(['*', '?', '[']) >= 0) { if (tree || parts.Length < 5) return true; continue; }
            if (!tree) continue;
            if (parts.Length < 5 || !UserPath().IsMatch(target) || target.Contains("..", StringComparison.Ordinal) || target.Contains(',') || parts[3] == "appdata") return true;
            if (parts[^1] is "documents" or "desktop" or "downloads" or "pictures" or "music" or "videos" or "onedrive" || parts[3].StartsWith("onedrive", StringComparison.Ordinal) && parts.Length < 6) return true;
        }
        return false;
    }

    /// <summary>The path and whether everything under it goes too. The quotes are gone by now, so words that follow each other are one path.</summary>
    private static (string Path, bool Tree) Target(string args)
    {
        var path = new StringBuilder();
        var tree = false;
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w[0] != '-' || w.Length == 1) { if (w is not ("/q" or "/f" or "/s" or "/a" or "}" or ")")) path.Append(path.Length > 0 ? " " : "").Append(w); continue; }
            if (Recurse().IsMatch(w)) tree = true;
            else if (w is "-include" or "-exclude" or "-filter" or "-erroraction" or "-ea" or "-stream" or "-credential" or "-warningaction") i++;
        }
        return (path.ToString().Trim(), tree);
    }

    [GeneratedRegex(@"(?:^|[\n;|&({\s])(?:remove-item|ri|rm|del|erase|rd|rmdir)(?![\w-])()([^\n;|&]*)")] private static partial Regex Deletes();
    [GeneratedRegex(@"^-r(?:e(?:c(?:u(?:r(?:s(?:e)?)?)?)?)?)?(?::.*)?$")] private static partial Regex Recurse();
    [GeneratedRegex(@"^(?:~|\$home|\$\{?env:userprofile\}?|%userprofile%)(?=[\\/]|$)")] private static partial Regex Home();
    [GeneratedRegex(@"^[a-z]:\\users\\")] private static partial Regex UserPath();

    // ---- read-only ----

    /// <summary>Commands that only shape what they are given. Blocks and worked-out values are fine behind them.</summary>
    private static readonly HashSet<string> Shaping = new(StringComparer.Ordinal)
    {
        "select-object", "sort-object", "measure-object", "group-object", "where-object", "foreach-object", "compare-object", "format-table", "format-list", "format-wide", "out-string", "out-host", "out-null", "out-default",
        "convertto-json", "convertto-csv", "convertfrom-json", "convertfrom-csv", "write-output", "write-host", "new-timespan", "get-date", "get-random", "get-unique", "get-member",
    };
    private static readonly HashSet<string> Looking = new(StringComparer.Ordinal)
    {
        "select-string", "test-path", "resolve-path", "convert-path", "split-path", "join-path", "test-connection", "test-netconnection", "resolve-dnsname",
    };

    /// <summary>Get-* that ask, change, wait, or show what should stay private.</summary>
    [GeneratedRegex(@"^get-(?:credential|clipboard|certificate|packageprovider|windowsupdate\w*|bitlocker\w*|secret\w*|\w*password\w*|\w*credential\w*|\w*token\w*|\w*recovery\w*|transaction|dscconfiguration|psreadline\w*|history|vaultcredential|laps\w*|adfs\w*)$")]
    private static partial Regex NotSoReadOnly();
    [GeneratedRegex(@"^get-[a-z][a-z0-9]*$")] private static partial Regex AnyGet();

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["gci"] = "get-childitem", ["dir"] = "get-childitem", ["ls"] = "get-childitem", ["gc"] = "get-content", ["cat"] = "get-content", ["type"] = "get-content", ["gi"] = "get-item", ["gp"] = "get-itemproperty",
        ["gps"] = "get-process", ["ps"] = "get-process", ["gsv"] = "get-service", ["gm"] = "get-member", ["gl"] = "get-location", ["pwd"] = "get-location", ["gdr"] = "get-psdrive", ["gv"] = "get-variable", ["gcm"] = "get-command",
        ["gcim"] = "get-ciminstance", ["gwmi"] = "get-wmiobject", ["date"] = "get-date", ["select"] = "select-object", ["sort"] = "sort-object", ["measure"] = "measure-object", ["group"] = "group-object", ["where"] = "where-object",
        ["?"] = "where-object", ["%"] = "foreach-object", ["foreach"] = "foreach-object", ["compare"] = "compare-object", ["diff"] = "compare-object", ["sls"] = "select-string", ["ft"] = "format-table", ["fl"] = "format-list", ["fw"] = "format-wide",
        ["echo"] = "write-output", ["write"] = "write-output", ["tnc"] = "test-netconnection", ["rvpa"] = "resolve-path", ["gip"] = "get-netipconfiguration",
    };

    private static readonly string[] BannedParameters = ["computername", "cimsession", "session", "credential", "wait", "online", "asjob", "connectionuri", "outvariable", "pipelinevariable", "outbuffer", "showwindow", "vmname", "containerid", "hostname", "throttlelimit", "usetransaction", "stream", "server"];
    private static readonly HashSet<string> FineParameters = new(StringComparer.Ordinal) { "s", "c", "w", "o", "class", "classname", "count", "context", "contains", "online2", "cs", "se", "co" };
    /// <summary>For a Get-* these short names mean another computer: Get-Process -co HOST, Get-NetAdapter -se HOST.</summary>
    private static readonly string[] Elsewhere = ["computername", "cimsession", "session", "server"];

    public static bool ReadOnly(string command, string request)
    {
        if (command.Length is 0 or > 1_500 || ShellReader.Read(command) is not { } script) return false;
        // A network path or a link makes even a look reach out, with the owner's sign-in.
        // Asking for Win32_Product repairs every installed program, and Win32_PingStatus calls whatever host stands in the filter.
        if (script.Texts.Any(t => Remote().IsMatch(t) || EnvDrive().IsMatch(t) || t.Contains("win32_product", StringComparison.OrdinalIgnoreCase) || t.Contains("pingstatus", StringComparison.OrdinalIgnoreCase))) return false;
        var calls = script.Calls.ConvertAll(c => c with { Name = Full(c.Name) });
        // The text of files: only of files that are named here, and not of private ones. "List my keys | Get-Content" names none.
        if (calls.Any(c => Reads(c) && Unnamed(c, calls)) || calls.Any(Reads) && script.Texts.Any(t => Private().IsMatch(t))) return false;
        return calls.All(c => Allowed(c, script, request));
    }

    private static string Full(string name) => name.ToLowerInvariant() is var low && Aliases.TryGetValue(low, out var full) ? full : low;
    private static bool Reads(ShellCall c) => c.Name is "get-content" or "select-string";
    private static bool Unnamed(ShellCall c, List<ShellCall> all) => c.Args.Any(a => a.Kind is ShellTok.Value) || c.Piped && (c.Name == "get-content" || all.Any(o => o.Name is "get-childitem" or "get-item" or "get-itemproperty" or "resolve-path" or "convert-path" or "join-path"))
        || Wild(c);
    /// <summary>With * or ? the name of a file is not said: ".git-cred*" is a private one that no list knows. The pattern that Select-String looks for is no file.</summary>
    private static bool Wild(ShellCall c)
    {
        static bool Star(string s) => s.IndexOfAny(['*', '?', '[']) >= 0;
        if (c.Name == "get-content") return c.Args.Any(a => Star(a.Text));
        // The pattern is what stands behind -Pattern, or else the first word that is no parameter. Everything after it can only be a file.
        bool first = !c.Args.Any(a => a.Kind == ShellTok.Word && Pattern().IsMatch(a.Text)), pattern = false, behind = false;
        for (var i = 0; i < c.Args.Count; i++)
        {
            var (kind, text) = c.Args[i];
            if (kind == ShellTok.Comma) continue;
            // "a","b" is one value.
            if (i == 0 || c.Args[i - 1].Kind != ShellTok.Comma)
            {
                if (kind == ShellTok.Word && text.StartsWith('-')) { behind = true; pattern = Pattern().IsMatch(text); if (Star(text) && !pattern) return true; continue; }
                if (!(behind && (pattern || PathName().IsMatch(c.Args[i - 1].Text)))) { pattern = first; first = false; }
                behind = false;
            }
            if (Star(text) && !pattern) return true;
        }
        return false;
    }

    private static bool Allowed(ShellCall call, ShellReader script, string request)
    {
        var (name, args, piped) = call;
        var texts = args.Where(a => a.Kind is ShellTok.Word or ShellTok.Text).Select(a => a.Text).ToList();
        var computed = args.Any(a => a.Kind is ShellTok.Value or ShellTok.Block);
        var shaping = Shaping.Contains(name);
        if (shaping || Looking.Contains(name) || AnyGet().IsMatch(name) && !NotSoReadOnly().IsMatch(name))
        {
            // "ForEach-Object Delete" calls Delete. Only blocks say what they do.
            if (name == "foreach-object" && texts.Any(t => t.ToLowerInvariant() is not ("-process" or "-begin" or "-end"))) return false;
            foreach (var a in args)
                if (a.Kind == ShellTok.Word && a.Text.Length > 1 && a.Text[0] == '-' && BannedParameter(a.Text, asks: !shaping && !Looking.Contains(name) && name != "get-childitem") && !(name.StartsWith("test-", StringComparison.Ordinal) && a.Text.StartsWith("-comp", StringComparison.OrdinalIgnoreCase))) return false;
            if (name is "get-itemproperty" or "get-itempropertyvalue" && texts.Any(t => Private().IsMatch(t))) return false;
            if (name is "test-connection" or "test-netconnection" or "resolve-dnsname") return !computed && Hosts(texts, request);
            // A network path can be put together from harmless pieces.
            return shaping || !(computed && script.Builds);
        }
        if (computed) return false;
        var exe = name.EndsWith(".exe", StringComparison.Ordinal) ? name[..^4] : name;
        var line = string.Join(' ', texts).ToLowerInvariant();
        return exe switch
        {
            "whoami" => line.Length == 0 || line is "/all" or "/user" or "/groups" or "/priv" or "/upn",
            "hostname" or "getmac" or "quser" => line.Length == 0,
            "systeminfo" => line.Length == 0 || line is "/fo list" or "/fo csv" or "/fo table",
            "ipconfig" => line.Length == 0 || line is "/all" or "/allcompartments" or "/displaydns",
            "tasklist" => !OtherPc().IsMatch(line) && !line.Contains("/u", StringComparison.Ordinal),
            "driverquery" or "netstat" => !line.Contains("/s ", StringComparison.Ordinal) && NativeSwitches().IsMatch(line) && !IntervalArg().IsMatch(line),
            "arp" => line is "-a" or "/a",
            "route" => line is "print" or "print -4" or "print -6",
            "powercfg" => line is "/list" or "/l" or "-list" or "-l" or "/getactivescheme" or "-getactivescheme" or "/a" or "/availablesleepstates" or "/lastwake" or "-lastwake" or "/requests" or "/waketimers",
            "netsh" => NetshShow().IsMatch(line) && !line.Contains("key", StringComparison.Ordinal),
            "sc" when name == "sc.exe" => line.StartsWith("query", StringComparison.Ordinal) || line.StartsWith("qc ", StringComparison.Ordinal), // plain "sc" is Set-Content
            "reg" => line.StartsWith("query ", StringComparison.Ordinal) && !Private().IsMatch(line),
            "schtasks" => line.StartsWith("/query", StringComparison.Ordinal) && !OtherPc().IsMatch(line),
            "winget" => texts.Count > 0 && texts[0].ToLowerInvariant() is "list" or "search" or "show" && !line.Contains("--source", StringComparison.Ordinal),
            "where" when name == "where.exe" => true,
            "tree" => true,
            // Picking lines out of what the command before it said. With a file name it would read files.
            "findstr" => piped && texts.Count(t => !t.StartsWith('/') || t.StartsWith("/c:", StringComparison.OrdinalIgnoreCase)) == 1 && texts.All(t => !t.StartsWith('/') || FindSwitch().IsMatch(t)),
            "ping" => !PingEndless().IsMatch(" " + line + " ") && Hosts(texts, request),
            "nslookup" or "tracert" or "pathping" => Hosts(texts, request),
            // -C names a folder. -c, the small one, would set an option that can start a program.
            "git" when texts.Count > 0 => texts is ["-C", var folder, .. var rest] ? Git(rest) && OwnRepository(folder, request) : Git(texts),
            "node" or "npm" or "python" or "py" or "dotnet" or "java" or "code" or "claude" or "docker" or "ffmpeg" or "gh" or "pip" or "pwsh" or "nvidia-smi" => texts.Count == 1 && line is "--version" or "-v" or "-version" || exe == "nvidia-smi" && line.Length == 0,
            _ => false,
        };
    }

    /// <summary>One new folder among the owner's own files, when they asked for a folder. Nothing that is there changes, so no question.</summary>
    private static bool NewFolder(string command, string request)
    {
        if (!FolderWord().IsMatch(request) || ShellReader.Read(command)?.Calls is not { Count: 1 or 2 } calls) return false;
        if (calls.Count == 2 && !(calls[1] is { Piped: true, Args.Count: 0 } && calls[1].Name.Equals("out-null", StringComparison.OrdinalIgnoreCase))) return false;
        var name = calls[0].Name.ToLowerInvariant();
        if (name is not ("mkdir" or "md" or "new-item" or "ni") || calls[0].Args.Any(a => a.Kind is not (ShellTok.Word or ShellTok.Text))) return false;
        string? path = null, leaf = null, kind = name is "mkdir" or "md" ? "directory" : null, next = null;
        foreach (var (tok, text) in calls[0].Args)
        {
            if (tok == ShellTok.Word && text.StartsWith('-')) { next = text.ToLowerInvariant(); if (next == "-force") next = null; else if (next is not ("-path" or "-name" or "-itemtype" or "-type")) return false; continue; }
            switch (next)
            {
                case "-name" when leaf is null: leaf = text; break;
                case "-itemtype" or "-type": kind = text.ToLowerInvariant(); break;
                default: if (path is not null) return false; path = text; break;
            }
            next = null;
        }
        if (kind != "directory" || path is null) return false;
        var whole = Home().Replace((leaf is null ? path : path.TrimEnd('\\', '/') + "\\" + leaf).ToLowerInvariant(), @"c:\users\me").Replace('/', '\\');
        return UserPath().IsMatch(whole) && whole.IndexOfAny(['*', '?', '$', '%', ',']) < 0 && !whole.Contains("..", StringComparison.Ordinal) && !whole.Contains(@"\appdata", StringComparison.Ordinal) && whole.TrimEnd('\\').Split('\\').Length >= 4;
    }
    [GeneratedRegex(@"\b(?:folder|directory|ordner|verzeichnis|dossier|carpeta|cartella|pasta|map|mapp|mappe)s?\b", RegexOptions.IgnoreCase)] private static partial Regex FolderWord();

    /// <summary>PowerShell takes any clear beginning of a parameter's name, so the beginnings count too.</summary>
    private static bool BannedParameter(string word, bool asks)
    {
        var name = word[1..].ToLowerInvariant().Split(':')[0];
        if (name is "cn" or "ov" or "pv" or "ob" or "vm") return true;
        if (asks && name.Length > 0 && Elsewhere.Any(b => b.StartsWith(name, StringComparison.Ordinal))) return true;
        return name.Length > 0 && !FineParameters.Contains(name) && BannedParameters.Any(b => b.StartsWith(name, StringComparison.Ordinal));
    }

    /// <summary>A looked-up name can carry data out, so only well-known hosts, addresses in the home network and what the owner said.</summary>
    private static bool Hosts(List<string> args, string request)
    {
        var said = request.ToLowerInvariant();
        return args.Where(a => a[..Math.Min(1, a.Length)] is not ("-" or "/") && !a.All(char.IsAsciiDigit)).All(a =>
            a.ToLowerInvariant() is "8.8.8.8" or "8.8.4.4" or "1.1.1.1" or "1.0.0.1" or "google.com" or "www.google.com" or "microsoft.com" or "www.microsoft.com" or "cloudflare.com" or "github.com" or "localhost" or "a" or "aaaa" or "mx" or "ns" or "txt" or "detailed" or "quiet" or "silentlycontinue" or "ignore"
            || HomeAddress().IsMatch(a) || a.Length > 3 && said.Contains(a.ToLowerInvariant(), StringComparison.Ordinal));
    }

    [GeneratedRegex(@"\\\\|//|://|::|^(?:-\w+:)?(?:https?|ftp|file):", RegexOptions.IgnoreCase)] private static partial Regex Remote();
    [GeneratedRegex(@"^(?:-\w+:)?(?:env|cert|wsman|variable|function):", RegexOptions.IgnoreCase)] private static partial Regex EnvDrive();
    [GeneratedRegex(@"\.ssh\b|id_rsa|id_ed25519|\.pem$|\.pfx$|\.p12$|\.key$|\.kdbx?$|\.aws\b|\.azure\b|\.kube\b|\.gnupg|\.env\b|\.netrc|\.git-credentials|\.npmrc|\.pypirc|credential|password|passwd|passwort|secret|token|api.?key|wallet|\.claude\b|consolehost_history|unattend|winlogon|\\sam$|\w~\d|ntuser|\\appdata\\|^\$env:(?:local)?appdata|web\.config", RegexOptions.IgnoreCase)] private static partial Regex Private();
    [GeneratedRegex(@"^(?:[-/][a-z]+(?:\s+(?:tcp|udp|tcpv6|udpv6|ip|csv|list|table))?\s*)*$")] private static partial Regex NativeSwitches();
    [GeneratedRegex(@"(?:^|\s)\d+(?:\s|$)")] private static partial Regex IntervalArg();
    [GeneratedRegex(@"^(?:wlan|interface|advfirewall|winhttp|lan|mbn)(?: [a-z0-9]+)? show [a-z0-9 =-]+$")] private static partial Regex NetshShow();
    [GeneratedRegex(@"^/(?:[bielnrvx]+|c:.+)$", RegexOptions.IgnoreCase)] private static partial Regex FindSwitch();
    /// <summary>tasklist /s HOST and schtasks -s HOST ask another computer, with the owner's sign-in.</summary>
    [GeneratedRegex(@"(?:^|\s)[-/]s(?![\w/])")] private static partial Regex OtherPc();
    [GeneratedRegex(@"^-patt\w*(?::|$)", RegexOptions.IgnoreCase)] private static partial Regex Pattern();
    [GeneratedRegex(@"^-(?:path|l\w*)$", RegexOptions.IgnoreCase)] private static partial Regex PathName();
    [GeneratedRegex(@"\s[-/]t\s")] private static partial Regex PingEndless();
    /// <summary>What people type all day in a terminal. No switch that writes a file or starts another program.</summary>
    private static bool Git(List<string> args) => args is ["--version"] or ["remote", "-v"] or ["stash", "list"] || args is ["status" or "log" or "diff" or "show" or "branch", .. var more] && more.All(a => GitSwitch().IsMatch(a));
    /// <summary>
    /// Each of these commands can start a program that the folder's own .git/config names (core.fsmonitor, diff.external, a pager). A clone
    /// never brings such a file along, but an unpacked download does. So Cue looks by itself only where people keep their own work, or into
    /// a folder that the owner has named, and never in a place for downloads.
    /// </summary>
    private static bool OwnRepository(string folder, string request)
    {
        var path = Home().Replace(folder.ToLowerInvariant().Replace('/', '\\'), @"c:\users\me").TrimEnd('\\');
        if (!UserPath().IsMatch(path) || path.Contains("..", StringComparison.Ordinal) || path.IndexOfAny(['$', '%']) >= 0 || Unpacked().IsMatch(path)) return false;
        var parts = path.Split('\\')[3..];
        var words = AddressRules.Words(request);
        return parts.Length > 0 && (parts.Any(p => p is "source" or "repos" or "repositories" or "projects" or "project" or "code" or "coding" or "dev" or "develop" or "development" or "git" or "github" or "src" or "workspace" or "workspaces")
            || RiskyWords.Fold(parts[^1]).Split(' ').Any(w => w.Length > 2 && words.Contains(w)));
    }
    [GeneratedRegex(@"\\(?:downloads|temp|tmp|appdata|desktop|inetcache)(?:\\|$)")] private static partial Regex Unpacked();
    [GeneratedRegex(@"^(?:-s|-sb|-v|-vv|-a|-p|-\d+|-n|\d+|--(?:short|stat|oneline|graph|all|decorate|cached|staged|name-only|show-current|branch|porcelain)|--(?:pretty|format)=.*|--date=[\w:%. -]+|HEAD[~^]?\d*)$")] private static partial Regex GitSwitch();
    [GeneratedRegex(@"^(?:10\.\d+|192\.168|172\.(?:1[6-9]|2\d|3[01])|127\.\d+)\.\d+\.\d+$|^192\.168\.\d+\.\d+$")] private static partial Regex HomeAddress();
}
