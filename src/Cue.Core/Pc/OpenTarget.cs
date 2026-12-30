using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

public enum OpenKind { Name, Settings, Path, Web }

/// <summary>What the word after "open" is, before anything on the PC is looked at.</summary>
/// <param name="What">The name, page, path or full address, without the parts that were only instructions.</param>
public sealed partial record OpenTarget(OpenKind Kind, string What, bool NewWindow = false, bool Private = false)
{
    [GeneratedRegex(@"^(?:[a-z]:(?:[\\/]|$)|\\\\[^\\]|~(?:[\\/]|$)|%[a-z_()0-9]+%|file:///?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PathLike();
    [GeneratedRegex(@"\b(?:in |with )?an? ?(?:new|another|second) window(?: of| in| for)?\b|\b(?:new|another|second) window(?: of| in| for)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NewWindowWords();
    [GeneratedRegex(@"^(?:a )?(?:new|another|second) (.+?) window$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NewAppWindow();
    [GeneratedRegex(@"\b(?:in )?(?:an? )?(?:incognito|in ?private|private)(?: mode| window| browsing| tab)?\b(?: of| in)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrivateWords();

    [GeneratedRegex(@"^(?:(?:a|an|the|new|another|second|window|tab) ?)+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoName();

    public static OpenTarget Parse(string what)
    {
        var text = what.Trim().Trim('"', '\u201C', '\u201D').Trim();
        if (text.StartsWith("settings:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            return new(OpenKind.Settings, text[(text.IndexOf(':') + 1)..].Trim());
        if (PathLike().IsMatch(text)) return new(OpenKind.Path, text);
        if (Sites.IsAddress(text)) return new(OpenKind.Web, Sites.Address(text)!);

        bool fresh = false, closed = false;
        if (PrivateWords().Match(text) is { Success: true } p && p.Length < text.Length)
        {
            closed = fresh = true;
            // "A new incognito window" names no app, and what is left of it must not be looked for: "Sticky Notes (new)" is one.
            text = Cut(text, p) is var rest && NoName().IsMatch(rest) ? "private window" : rest;
        }
        if (NewAppWindow().Match(text) is { Success: true } a) { fresh = true; text = a.Groups[1].Value; }
        else if (NewWindowWords().Match(text) is { Success: true } w && w.Length < text.Length) { fresh = true; text = Cut(text, w); }
        return new(OpenKind.Name, text, fresh, closed);
    }

    /// <summary>"My browser" and "an incognito window": the browser that Windows opens pages with.</summary>
    public static bool IsBrowser(string name, out bool isPrivate)
    {
        var words = Words.Split(name);
        words.RemoveAll(w => w is "the" or "my" or "a" or "an" or "default");
        isPrivate = words.Count > 0 && PrivateWords().Match(string.Join(' ', words)) is { Success: true } p && p.Length == string.Join(' ', words).Length;
        return isPrivate || string.Concat(words) is "browser" or "browserwindow" or "webbrowser" or "internetbrowser" or "internet";
    }

    private static string Cut(string text, Match m) =>
        string.Join(' ', (text[..m.Index] + " " + text[(m.Index + m.Length)..]).Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim(' ', ',', '-');

    /// <summary>The switch that opens a new or private window in a program that is already running, or "" when starting it again does that.</summary>
    public static string WindowSwitch(string exe, bool isPrivate) => (exe, isPrivate) switch
    {
        ("chrome.exe" or "brave.exe" or "vivaldi.exe" or "chromium.exe" or "dia.exe", true) => "--incognito",
        ("msedge.exe", true) => "--inprivate",
        ("firefox.exe" or "zen.exe" or "librewolf.exe", true) => "-private-window",
        ("opera.exe", true) => "--private",
        ("chrome.exe" or "msedge.exe" or "brave.exe" or "vivaldi.exe" or "chromium.exe" or "opera.exe" or "dia.exe", false) => "--new-window",
        ("firefox.exe" or "zen.exe" or "librewolf.exe", false) => "-new-window about:home",
        ("code.exe" or "cursor.exe" or "windsurf.exe" or "code - insiders.exe" or "vscodium.exe", _) => "--new-window",
        _ => "",
    };
}

/// <summary>Folders people know by name. The app layer knows where each one is.</summary>
public static class KnownPlaces
{
    private static readonly Dictionary<string, string> Table = new()
    {
        ["downloads"] = "downloads", ["download"] = "downloads", ["documents"] = "documents", ["mydocuments"] = "documents", ["desktop"] = "desktop",
        ["pictures"] = "pictures", ["mypictures"] = "pictures", ["images"] = "pictures", ["videos"] = "videos", ["movies"] = "videos", ["music"] = "music",
        ["screenshots"] = "screenshots", ["screenshot"] = "screenshots", ["home"] = "home", ["user"] = "home", ["profile"] = "home", ["homefolder"] = "home",
        ["onedrive"] = "onedrive", ["recyclebin"] = "recyclebin", ["trash"] = "recyclebin", ["bin"] = "recyclebin", ["trashcan"] = "recyclebin",
        ["thispc"] = "thispc", ["mycomputer"] = "thispc", ["computer"] = "thispc", ["mypc"] = "thispc", ["appdata"] = "appdata", ["temp"] = "temp", ["tempfiles"] = "temp",
        ["programfiles"] = "programfiles", ["startup"] = "startup", ["fonts"] = "fonts",
    };

    /// <summary>The place a name means, such as "downloads" for "my downloads folder", or null.</summary>
    /// <param name="folderSaid">The word folder was said, so an app of the same name is not what is meant.</param>
    public static string? Find(string said, out bool folderSaid)
    {
        var words = Words.Split(said);
        while (words.Count > 1 && words[0] is ("the" or "my" or "a")) words.RemoveAt(0);
        folderSaid = false;
        if (Table.TryGetValue(string.Concat(words), out var whole)) return whole;
        if (words.Count > 1 && words[^1] is ("folder" or "directory" or "files")) { folderSaid = true; words.RemoveAt(words.Count - 1); }
        var key = string.Concat(words);
        // "the d drive", "c drive".
        if (key.Length == 6 && key.EndsWith("drive", StringComparison.Ordinal) && key[0] is >= 'a' and <= 'z') return char.ToUpperInvariant(key[0]) + ":\\";
        return Table.GetValueOrDefault(key);
    }
}
