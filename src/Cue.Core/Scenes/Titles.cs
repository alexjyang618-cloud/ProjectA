using System.Text.RegularExpressions;

namespace Cue.Core.Scenes;

/// <summary>What window titles tell. Titles are untrusted text: they are only compared, shortened and shown, never followed.</summary>
public static partial class Titles
{
    public static bool IsBrowser(string exe) => Browsers.ContainsKey(Leaf(exe));

    /// <summary>Browsers Cue can read the address of and open a fresh window in, with the name people use for them.</summary>
    public static readonly IReadOnlyDictionary<string, string> Browsers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = "Google Chrome", ["msedge.exe"] = "Microsoft Edge", ["brave.exe"] = "Brave", ["firefox.exe"] = "Firefox",
        ["vivaldi.exe"] = "Vivaldi", ["opera.exe"] = "Opera", ["chromium.exe"] = "Chromium", ["arc.exe"] = "Arc", ["dia.exe"] = "Dia",
    };

    /// <summary>The last part of a Windows path or address. Path.GetFileName does not split on backslashes where the tests run.</summary>
    public static string Leaf(string path)
    {
        var p = path.TrimEnd('\\', '/');
        return p[(p.LastIndexOfAny(['\\', '/']) + 1)..];
    }

    /// <summary>Without the invisible marks some apps put into titles (Edge, Photos), on one line.</summary>
    public static string Plain(string title) => Spaces().Replace(Invisible().Replace(title, ""), " ").Trim();

    /// <summary>A browser window's page title without the browser's own words around it.</summary>
    public static string Page(string title)
    {
        var t = EdgeTail().Replace(Plain(title), "");
        t = BrowserTail().Replace(t, "");
        return Tab(t);
    }

    /// <summary>A tab's name without what the browser adds for screen readers and without an unread count.</summary>
    public static string Tab(string name)
    {
        var t = Plain(name);
        for (int i = 0; i < 4; i++)
        {
            var cut = TabTail().Replace(t, "");
            if (cut == t) break;
            t = cut;
        }
        return t.Trim();
    }

    /// <summary>"(3) Inbox" and "Inbox (3)" as "Inbox", to compare a tab with what it was called earlier.</summary>
    public static string NoCount(string title) => Spaces().Replace(Count().Replace(title, " "), " ").Trim();

    /// <summary>Private windows are never remembered.</summary>
    public static bool IsPrivate(string title) => PrivateWords().IsMatch(title);

    /// <summary>A tab with nothing in it.</summary>
    public static bool IsBlankPage(string title) => Page(title).ToLowerInvariant() is "" or "new tab" or "about:blank" or "start page" or "speed dial" or "mozilla firefox" or "home";

    /// <summary>
    /// What the open document may be called, best guess first: "*Chapter 2.docx [Read-Only] - Word" gives "Chapter 2.docx".
    /// Names may hold " - " themselves, so the longest one comes first.
    /// </summary>
    public static IReadOnlyList<string> Documents(string title)
    {
        var parts = Dashes().Split(Plain(title));
        var seps = Dashes().Matches(Plain(title));
        var found = new List<string>();
        void Add(string s)
        {
            s = s.Trim().TrimStart('*', '●', '•').TrimEnd('*').Trim();
            s = Notes().Replace(s, "").Trim();
            if (s.Length is > 0 and < 400 && !found.Contains(s, StringComparer.OrdinalIgnoreCase)) found.Add(s);
        }
        // The last part is the app's own name, unless it is the only one.
        for (int take = Math.Max(1, parts.Length - 1); take >= 1; take--)
        {
            var s = parts[0];
            for (int i = 1; i < take; i++) s += seps[i - 1].Value + parts[i];
            Add(s);
        }
        foreach (var p in parts.Skip(1)) Add(p);
        return found;
    }

    /// <summary>The title shows this file: its name is there, with or without the ending.</summary>
    public static bool Shows(string title, string path)
    {
        var name = Leaf(path);
        if (name.Length == 0) return false;
        var t = Plain(title);
        if (t.Contains(name, StringComparison.OrdinalIgnoreCase)) return true;
        // Windows can hide endings. A short bare name must stand on its own, so that "a.txt" does not match every title.
        var bare = Bare(name);
        return bare.Length > 0 && Documents(t).Any(d => d.Equals(bare, StringComparison.OrdinalIgnoreCase) || d.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A file name without its ending; folders and dot files keep theirs.</summary>
    public static string Bare(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 && name.Length - dot <= 9 && !name[dot..].Contains(' ') ? name[..dot] : name;
    }

    /// <summary>Programs and scripts. A scene opens documents and folders; it never starts one of these from a path.</summary>
    public static bool IsProgram(string path)
    {
        var name = Leaf(path).TrimEnd(' ', '.');
        // "report.pdf:evil.exe" names a stream inside a file.
        if (name.Contains(':')) return true;
        var dot = name.LastIndexOf('.');
        return dot >= 0 && Programs.Contains(name[(dot + 1)..]);
    }

    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "com", "scr", "pif", "bat", "cmd", "ps1", "psm1", "psd1", "vbs", "vbe", "js", "jse", "ws", "wsf", "wsh", "wsc", "sct", "hta", "msi", "msp", "mst", "msc",
        "msix", "msixbundle", "appx", "appxbundle", "appinstaller", "application", "appref-ms", "cpl", "jar", "reg", "inf", "lnk", "url", "scf", "gadget", "dll", "chm", "diagcab", "library-ms", "search-ms", "settingcontent-ms", "iso", "img", "vhd", "vhdx", "py", "pyw", "pyz", "xll", "wll", "ahk", "au3", "rb", "pl", "sh", "tcl", "lua",
    };

    /// <summary>
    /// Scripts that people also write. A scene may show one again in the editor it was open in, but only by handing it to
    /// that editor: opened on its own it would run.
    /// </summary>
    public static bool IsSource(string path) => IsProgram(path) && Leaf(path) is var name && !name.Contains(':') && Sources.Contains(name[(name.LastIndexOf('.') + 1)..]);

    private static readonly HashSet<string> Sources = new(StringComparer.OrdinalIgnoreCase) { "py", "pyw", "js", "ps1", "psm1", "psd1", "bat", "cmd", "vbs", "reg", "inf", "ahk", "au3", "rb", "pl", "sh", "tcl", "lua" };

    /// <summary>For the screen and the log of steps: one line, no quotes, not too long.</summary>
    public static string Short(string text, int most = 48)
    {
        var t = Plain(Control().Replace(text, " ")).Replace('"', '\'');
        if (t.Length <= most) return t;
        var cut = t.LastIndexOf(' ', most - 1);
        return t[..(cut > most / 2 ? cut : most - 1)].TrimEnd(' ', ',', '-', ':') + "…";
    }

    [GeneratedRegex(@"[\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF\u00AD]")] private static partial Regex Invisible();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[\p{Cc}\p{Cf}\u2028\u2029]")] private static partial Regex Control();
    // "Page and 3 more pages - Personal - Microsoft Edge": the part before the browser's name is the profile.
    [GeneratedRegex(@"( and \d+ more pages?)?( - (Personal|Work|Guest|Profile \d+|Default))? - Microsoft Edge( Beta| Dev| Canary)?$", RegexOptions.IgnoreCase)] private static partial Regex EdgeTail();
    [GeneratedRegex(@"( and \d+ more pages?$)|( [-–—] (Google Chrome|Chromium|Brave|Vivaldi|Opera|Arc|Dia|Mozilla Firefox|Firefox)( Beta| Dev| Canary| Developer Edition| Nightly)?$)", RegexOptions.IgnoreCase)] private static partial Regex BrowserTail();
    [GeneratedRegex(@" - (Audio playing|Audio muted|Muted|Pinned|Pinned tab|Sleeping|Sleeping tab|Inactive tab|Tab content shared|Camera or microphone recording|Camera recording|Microphone recording|(High )?memory usage - [\d.,]+\s?[KMG]B|Part of (unnamed )?group.*|Unnamed group.*)$", RegexOptions.IgnoreCase)] private static partial Regex TabTail();
    [GeneratedRegex(@"(^\s*[\(\[]\d+\+?[\)\]]\s*)|(\s*[\(\[]\d+[,\d]*\+?[\)\]](?=\s|$))")] private static partial Regex Count();
    [GeneratedRegex(@"\[InPrivate\]|\(InPrivate\)|InPrivate( - |$)|\(Incognito\)|New Incognito tab|\(Private\)|Private Browsing|\(Tor Browser\)", RegexOptions.IgnoreCase)] private static partial Regex PrivateWords();
    [GeneratedRegex(@"\s+[-–—|•·]\s+")] private static partial Regex Dashes();
    [GeneratedRegex(@"\s*(\[(Read-Only|Compatibility Mode|Protected View|Autosaved|Repaired|Recovered|Shared|Group|Administrator)\]|\((Read-Only|Protected View|Compatibility Mode)\))", RegexOptions.IgnoreCase)] private static partial Regex Notes();
}
