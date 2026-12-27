using System.Globalization;
using System.Text;

namespace Cue.Core.Session;

/// <summary>Which installed app the owner means. Only answers when exactly one fits well; a wrong app is worse than asking Claude.</summary>
internal static class AppMatch
{
    /// <summary>What people say, and what Windows calls it.</summary>
    private static readonly Dictionary<string, string[]> Alias = new()
    {
        ["chrome"] = ["Google Chrome"], ["edge"] = ["Microsoft Edge"], ["firefox"] = ["Mozilla Firefox"],
        ["vscode"] = ["Visual Studio Code"], ["visualstudiocode"] = ["VS Code"],
        ["word"] = ["Microsoft Word"], ["excel"] = ["Microsoft Excel"], ["powerpoint"] = ["Microsoft PowerPoint"], ["outlook"] = ["Outlook (classic)", "Outlook (new)", "Microsoft Outlook"],
        ["teams"] = ["Microsoft Teams"], ["store"] = ["Microsoft Store"],
        ["explorer"] = ["File Explorer"], ["files"] = ["File Explorer"], ["filemanager"] = ["File Explorer"], ["fileexplorer"] = ["Windows Explorer", "Explorer"],
        ["cmd"] = ["Command Prompt"], ["terminal"] = ["Windows Terminal"], ["calc"] = ["Calculator"], ["snippingtool"] = ["Snip & Sketch"],
    };

    /// <summary>Words of an app's name that say nothing about which app it is.</summary>
    private static readonly HashSet<string> Vendor = ["microsoft", "google", "adobe", "mozilla", "windows", "app", "desktop", "for", "the", "by", "inc", "x64", "x86", "64", "32", "bit", "classic", "new"];

    /// <summary>Too general to pick an app by a part of its name: "open the file" is not File Explorer.</summary>
    private static readonly HashSet<string> General =
        ["file", "files", "folder", "document", "documents", "email", "mail", "link", "page", "website", "site", "tab", "window", "video", "photo", "picture", "song",
         "message", "messages", "chat", "note", "notes", "settings", "options", "help", "update", "uninstall", "install", "manual", "support", "setup", "menu", "browser",
         "music", "game", "my", "this", "that", "it", "new", "last", "first", "next", "recent", "download", "downloads", "report", "project", "calendar", "store", "tools", "control", "visual", "remote", "sticky"];

    public static string? Find(string spoken, IReadOnlyList<string> apps)
    {
        var words = Folded(spoken);
        if (words.Length is 0 or > 5) return null;
        var whole = string.Concat(words);
        if (whole.Length < 2 || whole is "it" or "this" or "that" or "settings") return null;

        if (Same(whole, words, apps) is { } exact) return exact;
        if (Alias.TryGetValue(whole, out var names))
            foreach (var name in names)
                if (Same(Spoken.Compact(name), Spoken.Tokens(name), apps) is { } known) return known;

        // A part of the name, if only one app has it and it is most of that name: "photoshop" for "Adobe Photoshop 2026".
        if (words.All(General.Contains) || whole.Length < 3) return null;
        var hits = apps.Where(a => Covers(words, Folded(a))).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    private static string? Same(string whole, string[] words, IReadOnlyList<string> apps)
    {
        var numbered = string.Concat(words.Select(w => Spoken.Digit(w)?.ToString(CultureInfo.InvariantCulture) ?? w));
        return apps.FirstOrDefault(a => string.Concat(Folded(a)) is var name && (name == whole || name == numbered));
    }

    private static bool Covers(string[] words, string[] name)
    {
        var own = name.Where(w => !Vendor.Contains(w) && !w.All(char.IsAsciiDigit)).ToArray();
        if (own.Length == 0) return false;
        var at = Array.IndexOf(own, words[0]);
        if (at < 0 || at + words.Length > own.Length || !own.AsSpan(at, words.Length).SequenceEqual(words)) return false;
        return at == 0 ? words.Length * 2 >= own.Length : words.Length * 2 > own.Length;
    }

    /// <summary>The one window of an app the owner names, or the frontmost when the app has several and any will do.</summary>
    public static OpenWindow? Window(string spoken, IReadOnlyList<OpenWindow> windows, bool any)
    {
        var app = Find(spoken, [.. windows.Select(w => w.App).Distinct()]);
        if (app is null) return null;
        var own = windows.Where(w => w.App == app).ToList();
        return own.Count == 1 || any ? own.MinBy(w => w.N) : null;
    }

    /// <summary>What an app is called without its maker and version, in one piece: "chrome" for "Google Chrome".</summary>
    internal static string Core(string? name)
    {
        var words = Folded(name ?? "");
        var own = string.Concat(words.Where(w => !Vendor.Contains(w) && w != "browser" && !w.All(char.IsAsciiDigit)));
        return own.Length > 0 ? own : string.Concat(words);
    }

    /// <summary>
    /// The words are the name of one of these apps, or a good part of the name of one or several. Then they were heard right, and
    /// which app is meant is another question.
    /// </summary>
    internal static bool IsName(string spoken, IReadOnlyList<string> apps)
    {
        var words = Folded(spoken);
        return words.Length > 0 && (Find(spoken, apps) is not null || apps.Any(a => Core(a) == string.Concat(words) || Covers(words, Folded(a))));
    }

    /// <summary>The one app of these whose name sounds or is written nearly like the word that was heard. Null when none does, or more than one.</summary>
    internal static string? Near(string spoken, IReadOnlyList<string> apps)
    {
        var heard = string.Concat(Folded(spoken));
        var hits = apps.Where(a => Called(a).Any(n => Voice.NearSound.Near(heard, n))).DistinctBy(Core).Take(2).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>"Zoom Workplace" is called Zoom as well.</summary>
    private static IEnumerable<string> Called(string app)
    {
        yield return Core(app);
        if (Folded(app).Where(w => !Vendor.Contains(w) && w != "browser").ToArray() is { Length: > 1 } own && own[0].Length >= 4 && !General.Contains(own[0])) yield return own[0];
    }

    /// <summary>A word such as "file", "page" or "music", which no app is taken for.</summary>
    internal static bool IsGeneral(string word) => General.Contains(word);

    private static string[] Folded(string s)
    {
        var flat = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) flat.Append(c);
        return Spoken.Tokens(flat.ToString());
    }
}
