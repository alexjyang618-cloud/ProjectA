using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

/// <summary>Shortcut: a .lnk file. Store: a packaged app by its id. Shell: any other entry of the apps folder. Program: an exe. Link: a .url file, such as a Steam game.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AppKind>))]
public enum AppKind { Shortcut, Store, Shell, Program, Link }

/// <summary>One thing that "open" can start.</summary>
public sealed record AppEntry(string Name, AppKind Kind, string Target)
{
    /// <summary>The program's file name in lower case, when known: "winword.exe".</summary>
    public string Exe { get; init; } = "";
    /// <summary>The taskbar id (AUMID) its windows carry, when known.</summary>
    public string AppId { get; init; } = "";
    public string Args { get; init; } = "";
    /// <summary>How much it is used. Higher is more; 0 is never seen.</summary>
    public double Uses { get; init; }
    /// <summary>False for uninstallers, manuals and web links: they open by their exact name and are not offered.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool Shown { get; init; } = true;
    /// <summary>A developer's side tool, a setup program or a second edition: opens by its name like any app, but is only listed once it is used.</summary>
    public bool Extra { get; init; }
}

/// <summary>The outcome of looking for an app. App is set when one clearly fits; otherwise Close names the nearest.</summary>
public sealed record AppPick(AppEntry? App, double Score, IReadOnlyList<string> Close, bool Tied);

/// <summary>The installed apps, most used first. Never changes: a new scan makes a new one.</summary>
public sealed partial class AppCatalog
{
    public static AppCatalog Empty { get; } = new([]);
    public IReadOnlyList<AppEntry> Entries { get; }
    /// <summary>The names worth telling Claude: what is used, most used first, then everyday apps, then the tools of Windows.</summary>
    public IReadOnlyList<string> Names { get; }

    private AppCatalog(IReadOnlyList<AppEntry> entries)
    {
        Entries = entries;
        Names = entries.Where(e => e.Shown && (!e.Extra || e.Uses > 0)).Select(e => e.Name).ToList();
    }

    /// <summary>Puts a scan together: one entry per name, noise hidden, ordered by use and then by name.</summary>
    /// <param name="uses">Use by lower-case shortcut file name, exe file name or app id.</param>
    public static AppCatalog Build(IEnumerable<AppEntry> found, IReadOnlyDictionary<string, double>? uses = null)
    {
        var byName = new Dictionary<string, AppEntry>();
        foreach (var raw in found)
        {
            var name = raw.Name.Trim();
            var key = Words.Squash(name);
            if (key.Length == 0 || name.Length > 100) continue;
            var e = raw with { Name = name, Exe = raw.Exe.ToLowerInvariant(), Shown = raw.Shown && !IsNoise(name) };
            byName[key] = byName.TryGetValue(key, out var old) ? Merge(old, e) : e;
        }
        var scored = byName.Values.Select(e => e with { Uses = uses is null ? e.Uses : UsesOf(e, uses), Extra = e.Extra || IsExtra(e.Name, byName) });
        return new(scored.OrderByDescending(e => e.Uses).ThenBy(e => Tools.Contains(Words.Squash(e.Name))).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    [GeneratedRegex(@"\b(?:native tools|cross tools|command prompt for|powershell for vs|developer (?:command prompt|powershell)|sdk|software development kit|cert(?:ification)? kit|example scripts|set ?up|configurator|installer|command line client|debuggable|administrative tools)\b|^(?:install|reload|create|configure)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExtraWords();
    [GeneratedRegex(@"^(.+?) ?\((?:x86|x64|x32|arm64|wow|32-?bit|64-?bit)\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Edition();

    private static bool IsExtra(string name, Dictionary<string, AppEntry> all)
    {
        if (ExtraWords().IsMatch(name)) return true;
        // "Windows PowerShell (x86)" beside "Windows PowerShell"; alone, an edition is simply the app.
        if (Edition().Match(name) is not { Success: true } m || name.EndsWith("(x64)", StringComparison.OrdinalIgnoreCase)) return false;
        var plain = m.Groups[1].Value;
        return new[] { "", " (x64)", " (64-bit)" }.Select(e => Words.Squash(plain + e)).Any(key => key != Words.Squash(name) && all.ContainsKey(key));
    }

    /// <summary>What every Windows has and few people open. They come last, so they are the first to go when a list has to be short.</summary>
    private static readonly HashSet<string> Tools = new[]
    {
        "Component Services", "Computer Management", "Defragment and Optimize Drives", "Disk Cleanup", "Event Viewer", "iSCSI Initiator", "Local Security Policy", "ODBC Data Sources (32-bit)", "ODBC Data Sources (64-bit)",
        "Performance Monitor", "Print Management", "Recovery Drive", "Registry Editor", "Resource Monitor", "Run", "Services", "Steps Recorder", "System Configuration", "System Information", "Task Scheduler", "Character Map",
        "Windows Defender Firewall with Advanced Security", "Windows Fax and Scan", "Windows Media Player Legacy", "Windows Memory Diagnostic", "Windows PowerShell ISE", "Windows PowerShell (x86)", "Windows PowerShell ISE (x86)",
        "Windows Tools", "Hyper-V Manager", "Hyper-V Quick Create", "Math Input Panel", "XPS Viewer", "Narrator", "Magnifier", "On-Screen Keyboard", "Security Configuration Management",
    }.Select(Words.Squash).ToHashSet();

    /// <summary>A shortcut knows its program, so it wins over the same name from the apps folder, and keeps the id its windows carry.</summary>
    private static AppEntry Merge(AppEntry a, AppEntry b)
    {
        var (keep, other) = b.Kind < a.Kind ? (b, a) : (a, b);
        return keep with
        {
            Exe = keep.Exe.Length > 0 ? keep.Exe : other.Exe,
            // A packaged app of the same name is another program (new and classic Outlook), so its id is not taken over.
            AppId = keep.AppId.Length > 0 || other.AppId.Contains('!') ? keep.AppId : other.AppId,
            Shown = keep.Shown || other.Shown,
            Extra = keep.Extra && other.Extra,
        };
    }

    private static double UsesOf(AppEntry e, IReadOnlyDictionary<string, double> uses)
    {
        double best = 0;
        void Try(string key) { if (key.Length > 0 && uses.TryGetValue(key.ToLowerInvariant(), out var u)) best = Math.Max(best, u); }
        if (e.Kind == AppKind.Shortcut) Try(FileName(e.Target));
        Try(e.AppId);
        // Several apps share a stub or a host (Chrome apps, Office tools), so only an entry without arguments takes the exe's count.
        if (e.Args.Length == 0 && !IsStub(e.Exe)) Try(e.Exe);
        return best;
    }

    /// <summary>The last part of a Windows path, on any system.</summary>
    public static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    [GeneratedRegex(@"\b(uninstall\w*|deinstall\w*|remove|read ?me|release notes|what'?s new|changelog|manuals?|documentation|(?<!^)(?<!google )docs|website|web ?site|home ?page|licen[sc]e|faqs?|help|support cent(er|re)|get started|samples?|module docs|repair|modify|sicherer modus|safe mode)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Noise();
    private static bool IsNoise(string name) => Noise().IsMatch(name);

    /// <summary>What people call things, and the names those have in Windows, the likeliest first.</summary>
    private static readonly Dictionary<string, string[]> Nicknames = new()
    {
        ["vscode"] = ["Visual Studio Code"], ["vscodeinsiders"] = ["Visual Studio Code - Insiders"], ["vs"] = ["Visual Studio 2026", "Visual Studio 2022", "Visual Studio"],
        ["code"] = ["Visual Studio Code"], ["files"] = ["File Explorer"], ["explorer"] = ["File Explorer"], ["windowsexplorer"] = ["File Explorer"],
        ["myfiles"] = ["File Explorer"], ["filemanager"] = ["File Explorer"], ["finder"] = ["File Explorer"], ["fileexplorer"] = ["File Explorer"],
        ["calc"] = ["Calculator"], ["terminal"] = ["Terminal", "Windows Terminal"], ["windowsterminal"] = ["Terminal", "Windows Terminal"],
        ["commandline"] = ["Terminal", "Windows Terminal", "Command Prompt"], ["cmd"] = ["Command Prompt"], ["powershell"] = ["Windows PowerShell"],
        ["store"] = ["Microsoft Store"], ["appstore"] = ["Microsoft Store"], ["windowsstore"] = ["Microsoft Store"],
        ["edge"] = ["Microsoft Edge"], ["chrome"] = ["Google Chrome"], ["googlechrome"] = ["Google Chrome"],
        ["word"] = ["Word", "Microsoft Word"], ["excel"] = ["Excel", "Microsoft Excel"], ["powerpoint"] = ["PowerPoint", "Microsoft PowerPoint"],
        ["outlook"] = ["Outlook"], ["mail"] = ["Mail", "Outlook", "Outlook (new)", "Outlook (classic)"], ["email"] = ["Outlook", "Outlook (new)", "Outlook (classic)", "Mail"],
        ["onenote"] = ["OneNote"], ["teams"] = ["Microsoft Teams", "Microsoft Teams (work or school)"], ["zoom"] = ["Zoom Workplace", "Zoom"],
        ["office"] = ["Microsoft 365 Copilot", "Microsoft 365 (Office)", "Office"], ["acrobat"] = ["Adobe Acrobat", "Adobe Acrobat Reader", "Acrobat Reader"],
        ["adobereader"] = ["Adobe Acrobat", "Adobe Acrobat Reader", "Acrobat Reader"], ["pdfreader"] = ["Adobe Acrobat", "Adobe Acrobat Reader", "Acrobat Reader"],
        ["snip"] = ["Snipping Tool"], ["snippingtool"] = ["Snipping Tool"], ["screensnip"] = ["Snipping Tool"], ["screenrecorder"] = ["Snipping Tool"],
        ["alarms"] = ["Clock", "Alarms & Clock"], ["alarm"] = ["Clock", "Alarms & Clock"], ["stickynotes"] = ["Sticky Notes"], ["mspaint"] = ["Paint"],
        ["voicerecorder"] = ["Sound Recorder", "Voice Recorder"], ["recorder"] = ["Sound Recorder", "Voice Recorder"], ["photo"] = ["Photos"], ["taskmanager"] = ["Task Manager"],
        // What speech recognition often makes of these names.
        ["cloud"] = ["Claude"], ["clawed"] = ["Claude"], ["claud"] = ["Claude"], ["clod"] = ["Claude"], ["claudecode"] = ["Claude Code"],
        ["chatgbt"] = ["ChatGPT"], ["chadgpt"] = ["ChatGPT"], ["gpt"] = ["ChatGPT"], ["spotifi"] = ["Spotify"],
        ["steamapp"] = ["Steam"], ["obs"] = ["OBS Studio"], ["photoshop"] = ["Adobe Photoshop"], ["illustrator"] = ["Adobe Illustrator"], ["premiere"] = ["Adobe Premiere Pro"],
        // It lost its number, and people still say it.
        ["fusion360"] = ["Autodesk Fusion"], ["autodeskfusion360"] = ["Autodesk Fusion"],
    };

    /// <summary>The app a spoken name means. Two apps that fit alike give none, and Close names them.</summary>
    public AppPick Find(string spoken)
    {
        var ranked = Same(NameMatch.Rank(spoken, Entries, e => [e.Name]));
        // The name itself beats every nickname: an app that is really called "Cloud" opens for "cloud".
        if (ranked.Count > 0 && ranked[0].Score >= 0.985) return new(ranked[0].Item, ranked[0].Score, [], false);
        if (Nickname(spoken) is { } known) return new(known, 0.98, [], false);

        // Uninstallers and manuals open by their exact name only.
        ranked = ranked.Where(r => r.Item.Shown).ToList();
        var pick = NameMatch.Pick(ranked) ?? Likelier(ranked);
        var tied = pick is null && ranked.Count > 1 && ranked[0].Score >= NameMatch.Good;
        var close = pick is null ? ranked.Take(tied ? 4 : 3).Select(r => r.Name).ToList() : [];
        return new(pick?.Item, pick?.Score ?? (ranked.Count > 0 ? ranked[0].Score : 0), close, tied);
    }

    /// <summary>
    /// Between names that fit alike: the one the owner really uses, or the newest of several versions. Null when neither says.
    /// </summary>
    private static Fit<AppEntry>? Likelier(IReadOnlyList<Fit<AppEntry>> ranked)
    {
        var tied = NameMatch.Best(ranked);
        if (tied.Count < 2) return null;
        var used = tied.OrderByDescending(t => t.Item.Uses).ToList();
        if (used[0].Item.Uses >= 3 && used[0].Item.Uses >= 3 * used[1].Item.Uses) return used[0];
        static string Plain(string name) => string.Concat(Words.Split(name).Where(w => !w.All(char.IsAsciiDigit)));
        if (tied.Select(t => Plain(t.Item.Name)).Distinct().Count() > 1) return null;
        static long[] Version(string name) => [.. Words.Split(name).Where(w => w.All(char.IsAsciiDigit)).Select(w => long.TryParse(w, out var n) ? n : 0)];
        return used[0].Item.Uses > used[1].Item.Uses ? used[0] : tied.OrderBy(t => Version(t.Item.Name), Comparer<long[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))).Last();
    }

    private AppEntry? Nickname(string spoken)
    {
        var words = Words.Split(spoken);
        if (words.Count > 1 && words[0] is "the" or "my") words = words[1..];
        if (words.Count > 1 && words[^1] is "app" or "application" or "program") words = words[..^1];
        if (!Nicknames.TryGetValue(Words.Squash(words), out var names)) return null;
        foreach (var name in names)
        {
            var key = Words.Squash(name);
            if (Entries.FirstOrDefault(e => Words.Squash(e.Name) == key) is { } hit) return hit;
        }
        return null;
    }

    /// <summary>Two names for one program are no tie.</summary>
    private static List<Fit<AppEntry>> Same(List<Fit<AppEntry>> ranked)
    {
        var seen = new HashSet<string>();
        return ranked.Where(r => seen.Add(r.Item.Exe.Length > 0 && r.Item.Exe != "explorer.exe" && !IsStub(r.Item.Exe)
            ? r.Item.Exe + "|" + r.Item.Args : r.Item.Kind + "|" + r.Item.Target)).ToList();
    }

    /// <summary>
    /// Installers such as Squirrel start the real program through a stub: "Update.exe --processStart Discord.exe". This gives the
    /// program whose windows count.
    /// </summary>
    public static string RealExe(string exe, string args)
    {
        var name = FileName(exe).ToLowerInvariant();
        if (name is not "update.exe") return name;
        var m = Regex.Match(args, @"--processStart(?:AndWait)?[ =]+""?([^""\s]+\.exe)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return m.Success ? FileName(m.Groups[1].Value).ToLowerInvariant() : "";
    }

    /// <summary>These start another program's window (installed web apps), so the exe says nothing about whose window it is.</summary>
    public static bool IsStub(string exe) => exe is "update.exe" or "chrome_proxy.exe" or "msedge_proxy.exe" or "brave_proxy.exe" or "vivaldi_proxy.exe" or "rundll32.exe" or "cmd.exe" or "mmc.exe" or "javaw.exe" or "wscript.exe";

    // ---- the cache on disk ----

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public string Save() => JsonSerializer.Serialize(Entries, Json);

    /// <summary>What an earlier start saved, or nothing when the text is not that.</summary>
    public static AppCatalog Load(string text)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<AppEntry?>>(text, Json) ?? [];
            return new(list.Where(e => e is { Name.Length: > 0, Target.Length: > 0, Exe: not null, AppId: not null, Args: not null }).Select(e => e!).ToList());
        }
        catch (JsonException) { return Empty; }
        catch (NotSupportedException) { return Empty; }
    }
}
