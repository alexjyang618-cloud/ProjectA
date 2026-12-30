using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>What has a key of its own in the program in front or in Windows, and several programs at once.</summary>
public sealed partial class Router
{
    /// <summary>These have the pages for history and downloads and the key for a bookmark where Chrome and Firefox have them. Arc, Dia and the others do not all.</summary>
    private static readonly HashSet<string> Usual = ["chrome.exe", "msedge.exe", "brave.exe", "firefox.exe", "vivaldi.exe", "opera.exe", "chromium.exe"];
    /// <summary>Ctrl+P prints here. In an editor for code it is something else.</summary>
    private static readonly HashSet<string> Printing = ["winword.exe", "excel.exe", "powerpnt.exe", "notepad.exe", "wordpad.exe", "acrobat.exe", "acrord32.exe"];

    private void Shortcuts()
    {
        void Key(string pattern, Func<ScreenState, bool> where, params string[] keys) => When(pattern, (_, now) => now.Screen is { Blocked: false } s && where(s) ? new Step.Key(keys) : null);
        static bool Files(ScreenState s) => s.Exe == "explorer.exe" && s.Handle != 0;

        // ---- a page ----
        Key("find on (the |this )?page|(open |show )?(the )?find (bar|box|in page)|search (on |in )?(the |this )?page", IsBrowser, "ctrl", "f");
        Key("print|print (this|it|the page|this page|the document|this document|the file|this file)", s => IsBrowser(s) || Printing.Contains(s.Exe), "ctrl", "p");
        // A player has a full screen of its own, and a button for it.
        Key("(go |go to |go into |enter |make it |make this |switch to )?full ?screen( mode)?", s => IsBrowser(s) && !Player(s) && !s.Controls.Concat(s.Drawn).Any(c => FullScreen().IsMatch(c.Label)), "f11");
        Key("(go to|focus|focus on|select|click|click on|click in) (the )?(address|url|location) bar", IsBrowser, "ctrl", "l");
        // Where the page has something of that name, that may be meant.
        Key("(open|show|show me|go to) (the |my )?(browser|browsing|web) history", s => Usual.Contains(s.Exe), "ctrl", "h");
        Key("(open|show|show me|go to) (the |my )?history", s => Usual.Contains(s.Exe) && !s.Controls.Concat(s.Drawn).Any(c => c.Label.Contains("history", StringComparison.OrdinalIgnoreCase)), "ctrl", "h");
        // "Open downloads" is the folder, in a browser too: it always was, and there everything can be found that a browser loaded.
        Key("(open|show|show me|go to) (the |my )?(browser|chrome|edge|firefox) downloads( page| list)?|(open|show|show me|go to) (the |my )?downloads (page|list)( in (the |my )?(browser|chrome|edge|firefox))?", s => Usual.Contains(s.Exe), "ctrl", "j");
        Key("(bookmark|favou?rite) (this|it|the page|this page|the site|this site)|add (a )?bookmark|add (this|this page|the page|it) to (my |the )?(bookmarks|favou?rites)", s => Usual.Contains(s.Exe), "ctrl", "d");
        Key("duplicate (the |this |that |my )?(current )?tab", s => s.Exe == "msedge.exe", "ctrl", "shift", "k");

        // ---- Windows ----
        void Win(string pattern, params string[] keys) => When(pattern, new Step.Key(keys));
        Win("(switch|change|swap) (windows|between windows)|alt tab|switch to the (last|previous) window|(go )?back to the (last|previous) window", "alt", "tab");
        Win("(open |show |show me |go to )?(the )?task view|show (me )?all (of )?(the |my )?(open )?windows|show (me )?(my |the )?(virtual )?desktops", "win", "tab");
        Win("(open|show|show me|bring up|pull up) (the )?start menu|start menu", "win");
        Win("(open|show|show me|bring up|pull up) (the |my )?(notification cent(er|re)|action cent(er|re))|notification cent(er|re)", "win", "n");
        Win("(open|show|show me|bring up|pull up) (the )?quick settings|quick settings", "win", "a");
        Win("(open|show|show me|bring up|pull up) (the |an )?emoji(s| picker| panel| keyboard| menu)?|emoji (picker|panel|keyboard)", "win", ".");
        Win("(open|show|show me|bring up|pull up) (the |my )?clipboard history|clipboard history", "win", "v");
        When("(open|show|show me|bring up|pull up|start|launch) (the )?task manager|task manager", (_, _) => AppMatch.Find("task manager", apps()) is { } app ? new Step.Open(app) : new Step.Key(["ctrl", "shift", "esc"]));
        When("(open|show|show me|bring up|pull up|start|launch) (the |my |a )?(new )?(file|windows) explorer( window)?|(open|show|show me|bring up|pull up) my files|file explorer", (_, now) =>
            now.Low.Contains("new ") || AppMatch.Find("file explorer", apps()) is not { } app ? new Step.Key(["win", "e"]) : new Step.Open(app));

        // ---- File Explorer ----
        Key("(make |create |add )(a |an )?(new )?(empty )?folder|new folder", Files, "ctrl", "shift", "n");
        // What is renamed is what is selected, so something has to be.
        Key("rename (this|it|that|the file|this file|the folder|this folder|the selected file)", Files, "f2");
        Key("go up|(go )?up (one|a) (folder|level)|go to the parent folder|go up (one|a) (folder|level)", Folder, "alt", "up");
        Key("(refresh|reload)( (the |this )?(folder|window|list|it|this))?", Folder, "f5");
        static bool Folder(ScreenState s) => Files(s) && s.App != "Desktop" && s.Title is not ("Desktop" or "Program Manager" or "");
        Several();
    }

    private static bool Player(ScreenState s) => s.Url is { } url ? VideoSite().IsMatch(url) : VideoSite().IsMatch(s.Title);

    /// <summary>"Open Spotify and Notion": only when every part is a program that is there. One that is not makes it a job for Claude.</summary>
    private void Several() => When("(open|launch|start|open up) .+(,| and | & ).+", (_, now) =>
    {
        if (Launch().Match(now.Text) is not { Success: true } m) return null;
        var list = m.Groups["x"].Value;
        if (Second().IsMatch(list)) return null;
        // A program can have an "and" in its name.
        if (AppMatch.Find(Bare(list), apps()) is { } whole && Spoken.Compact(whole) == Spoken.Compact(Bare(list))) return null;
        var names = Between().Split(list).Select(p => Bare(p.Trim())).ToArray();
        if (names.Length is < 2 or > 5) return null;
        var found = names.Select(n => n.Length == 0 || Named(n) is not null ? null : AppMatch.Find(n, apps())).ToArray();
        return found.Contains(null) || found.Distinct().Count() != found.Length ? null : new Instant([.. found.Select(a => new Step.Open(a!))]);
    });

    [GeneratedRegex(@"^(open up|open|launch|start) (?<x>.+?)( for me| right now| now)*$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex Launch();
    [GeneratedRegex(@"\s*,\s*(?:and\s+)?|\s+(?:and|&)\s+(?:also\s+)?", RegexOptions.IgnoreCase)] private static partial Regex Between();
    [GeneratedRegex(@"full ?screen", RegexOptions.IgnoreCase)] private static partial Regex FullScreen();
    [GeneratedRegex(@"\b(youtube|youtu\.be|netflix|twitch|vimeo|hulu|disney ?plus|primevideo|prime video|hbo|max\.com|dailymotion|crunchyroll|peacock|paramount|plex|video|watch|stream)", RegexOptions.IgnoreCase)] private static partial Regex VideoSite();
}
