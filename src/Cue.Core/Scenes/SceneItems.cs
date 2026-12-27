namespace Cue.Core.Scenes;

/// <summary>Small rules about the things in a scene: which are the same, which are noise, and what to call them.</summary>
public static class SceneItems
{
    /// <summary>More than this is a full desktop, not a scene. The windows in front win.</summary>
    public const int Most = 12;

    /// <summary>How a host ends the miss for an app that was started and shows no window yet. It still gets its place when it comes.</summary>
    public const string Starting = "is still starting";

    /// <summary>It did not open and will not: not installed, refused, failed.</summary>
    public static bool Failed(StepResult? r) => r is { Ok: false } && !r.Fact.TrimEnd('.').EndsWith(Starting, StringComparison.Ordinal);

    /// <summary>Two items with the same key are the same thing, whatever window or place they are in.</summary>
    public static string Key(SceneItem i) => i.Kind switch
    {
        PutKind.Url or PutKind.Web => "url " + Addresses.Bare(i.What),
        PutKind.File => "file " + i.What.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant(),
        _ => "app " + (i.Exe.Length > 0 && !Hosted(i.Exe) ? i.Exe : i.What).ToLowerInvariant().Replace(".exe", ""),
    };

    // Store apps all run inside this one, so it does not say which app it is.
    private static bool Hosted(string exe) => exe.Equals("applicationframehost.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A window on the desktop is this part of the scene: the same thing, or a browser window that still holds most of
    /// the same pages (the owner is just on another tab now).
    /// </summary>
    public static bool Same(SceneItem a, SceneItem b)
    {
        if (Key(a) == Key(b)) return true;
        if (a.Kind == PutKind.App && b.Kind == PutKind.App) return a.What.Equals(b.What, StringComparison.OrdinalIgnoreCase);
        if (a.Kind is not (PutKind.Url or PutKind.Web) || b.Kind is not (PutKind.Url or PutKind.Web)) return false;
        if (a.Exe.Length > 0 && b.Exe.Length > 0 && !a.Exe.Equals(b.Exe, StringComparison.OrdinalIgnoreCase)) return false;
        var pa = Pages(a);
        var pb = Pages(b);
        var few = Math.Min(pa.Count, pb.Count);
        return few >= 2 && pa.Intersect(pb).Count() * 2 >= Math.Max(pa.Count, pb.Count);
    }

    private static HashSet<string> Pages(SceneItem i) => [.. i.Tabs.Prepend(i.What).Select(Addresses.Bare)];

    private static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase)
    {
        "cue.exe", "systemsettings.exe", "taskmgr.exe", "consent.exe", "lockapp.exe", "logonui.exe", "textinputhost.exe", "shellexperiencehost.exe", "startmenuexperiencehost.exe",
        "searchhost.exe", "searchapp.exe", "searchui.exe", "gamebar.exe", "gamebarftserver.exe", "xboxgamebarwidgets.exe", "nvidia overlay.exe", "nvidia share.exe", "snippingtool.exe",
        "screenclippinghost.exe", "msiexec.exe", "credentialuibroker.exe", "pickerhost.exe", "applicationframehost.exe", "widgets.exe", "widgetboard.exe", "phoneexperiencehost.exe",
        "securityhealthsystray.exe", "rainmeter.exe", "powertoys.exe", "powertoys.powerlauncher.exe", "wallpaper32.exe", "wallpaper64.exe", "dwm.exe", "ctfmon.exe", "msedgewebview2.exe", "onedrive.exe",
    };

    /// <summary>Consoles and script engines. The script on their command line must never run again by itself, so only the app is remembered.</summary>
    public static bool IsConsole(string exe) => Consoles.Contains(Titles.Leaf(exe));

    private static readonly HashSet<string> Consoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "windowsterminal.exe", "openconsole.exe", "conhost.exe", "wsl.exe", "bash.exe", "mintty.exe", "git-bash.exe", "wscript.exe", "cscript.exe", "mshta.exe",
        "rundll32.exe", "regsvr32.exe", "python.exe", "pythonw.exe", "py.exe", "pyw.exe", "node.exe", "java.exe", "javaw.exe", "dotnet.exe", "wezterm-gui.exe", "alacritty.exe", "mmc.exe",
        "autohotkey.exe", "autohotkey32.exe", "autohotkey64.exe", "autohotkeyu32.exe", "autohotkeyu64.exe", "autoit3.exe", "autoit3_x64.exe", "ruby.exe", "rubyw.exe", "perl.exe", "wperl.exe", "deno.exe", "bun.exe", "lua.exe", "wish.exe",
    };

    /// <summary>Not something the owner works in: Cue itself, parts of Windows, overlays, and private browsing.</summary>
    public static bool IsNoise(SceneItem i)
    {
        // A host may name Store apps by their frame only when it could not tell more; those cannot be opened again.
        if (Noise.Contains(i.Exe) && !(Hosted(i.Exe) && i.Kind == PutKind.App && i.What.Length > 0 && !Hosted(i.What))) return true;
        if (i.What.Trim().Length == 0) return true;
        return Titles.IsPrivate(i.Title) || Titles.IsBrowser(i.Exe) && PrivateWords.InTitle(i.Title);
    }

    /// <summary>What belongs in a scene out of everything on the desktop, front window first: no noise, nothing twice, readable names, not too many.</summary>
    public static IReadOnlyList<SceneItem> Tidy(IEnumerable<SceneItem> items)
    {
        var kept = new List<SceneItem>();
        foreach (var raw in items)
        {
            if (IsNoise(raw)) continue;
            var item = raw with { Title = Name(raw), Slot = raw.Place is null ? raw.Slot : null, Window = 0 };
            var at = kept.FindIndex(k => Key(k) == Key(item));
            if (at < 0) { kept.Add(item); continue; }
            // The same page in two windows: one window with the tabs of both.
            var more = item.Tabs.Where(t => !kept[at].Tabs.Prepend(kept[at].What).Any(o => Addresses.Same(o, t))).ToList();
            if (more.Count > 0) kept[at] = kept[at] with { Tabs = [.. kept[at].Tabs, .. more] };
        }
        // An empty browser window says nothing as long as something else is open.
        var real = kept.Where(k => !(k.Kind == PutKind.App && Titles.Browsers.TryGetValue(k.Exe, out var browser) && k.What.Equals(browser, StringComparison.OrdinalIgnoreCase))).ToList();
        if (real.Count > 0) kept = real;
        return kept.Count > Most ? kept[..Most] : kept;
    }

    /// <summary>What was known about this thing before fills in what the capture could not see this time (a file's path, other tabs).</summary>
    public static SceneItem Enrich(SceneItem seen, SceneItem before)
    {
        if (seen.Place is null) seen = seen with { Place = before.Place, Slot = before.Slot };
        if (seen.Profile.Length == 0) seen = seen with { Profile = before.Profile };
        // Only as many as are really there: tabs that the owner closed stay closed.
        if (seen.Kind != PutKind.Url || before.Kind != PutKind.Url) return seen;
        var known = before.Tabs.Prepend(before.What).ToList();
        // Open before the scene came, but the owner has made it part of the scene since.
        if (seen.NotOurs.Where(t => known.Any(k => Addresses.Same(k, t))).ToList() is { Count: > 0 } ours) seen = seen with { Tabs = [.. seen.Tabs, .. ours], NotOurs = [.. seen.NotOurs.Except(ours)] };
        if (seen.MoreTabs <= 0) return seen;
        var filled = known.Where(t => !seen.Tabs.Prepend(seen.What).Any(o => Addresses.Same(o, t))).Take(seen.MoreTabs).ToList();
        return seen with { Tabs = [.. seen.Tabs, .. filled], MoreTabs = seen.MoreTabs == SomeTabs ? 0 : seen.MoreTabs - filled.Count };
    }

    /// <summary>MoreTabs when the browser did not even say how many tabs there are.</summary>
    public const int SomeTabs = 99;

    /// <summary>What was seen first, and what of it went into the scene: ", but only 3 of 5 tabs could be saved". Empty when no tab is missing.</summary>
    public static string LostTabs(IEnumerable<SceneItem> seen, IEnumerable<SceneItem> saved)
    {
        static bool Counted(SceneItem i) => i.MoreTabs is > 0 and < SomeTabs;
        var pages = saved.Where(i => i.Kind == PutKind.Url && Counted(i)).ToList();
        // A browser window without a single page that is known is not in the scene at all.
        var lost = pages.Sum(i => i.MoreTabs) + seen.Where(i => i.Kind == PutKind.App && Counted(i)).Sum(i => i.MoreTabs);
        if (lost == 0) return "";
        var found = pages.Sum(i => 1 + i.Tabs.Count);
        return found == 0 ? lost == 1 ? ", but its browser tab could not be saved" : $", but none of its {lost} browser tabs could be saved" : $", but only {found} of {found + lost} browser tabs could be saved";
    }

    /// <summary>
    /// The scene's part behind a window that only shows as "Word": the capture did not find the file this time, but the
    /// title still names it. Then the part keeps its file and only takes the new place.
    /// </summary>
    public static SceneItem? Behind(SceneItem seen, IEnumerable<SceneItem> scene) =>
        seen.Kind != PutKind.App ? null
        : scene.FirstOrDefault(s => s.Kind == PutKind.File && s.Exe.Length > 0 && s.Exe.Equals(seen.Exe, StringComparison.OrdinalIgnoreCase) && Titles.Shows(seen.Title, s.What)) is { } f
            ? f with { Place = seen.Place, Monitor = seen.Monitor, Minimized = seen.Minimized } : null;

    /// <summary>
    /// The scene's part behind a browser window that could not be read, or that shows a page of the browser itself such as its
    /// settings. Losing all its tabs from the scene would be worse than bringing back the ones from the last time.
    /// </summary>
    /// <param name="missing">Parts of the scene that no other window shows.</param>
    public static SceneItem? Unread(SceneItem seen, IReadOnlyList<SceneItem> missing)
    {
        if (seen.Kind != PutKind.App || !Titles.Browsers.TryGetValue(seen.Exe, out var browser) || seen.What != browser || Titles.IsBlankPage(seen.Title)) return null;
        var pages = missing.Where(m => m.Kind != PutKind.App && m.Kind != PutKind.File && m.Exe.Equals(seen.Exe, StringComparison.OrdinalIgnoreCase)).ToList();
        var page = pages.FirstOrDefault(p => p.Title.Length > 0 && Titles.Page(seen.Title).StartsWith(Titles.Page(p.Title), StringComparison.OrdinalIgnoreCase)) ?? (pages.Count == 1 ? pages[0] : null);
        return page is null ? null : page with { Place = seen.Place ?? page.Place, Monitor = seen.Monitor, Minimized = seen.Minimized };
    }

    /// <summary>Short and for people: "Chapter 2.docx", "1040 instructions", "Slack".</summary>
    public static string Name(SceneItem i)
    {
        switch (i.Kind)
        {
            case PutKind.File:
                var leaf = Titles.Leaf(i.What);
                // "This PC" and "Home" are addresses such as ::{20D04FE0-...} with a readable title.
                return i.What.Contains("::{") || leaf.Length == 0 ? Titles.Short(FolderTitle(i.Title), 60) : Titles.Short(leaf, 60);
            case PutKind.Url or PutKind.Web:
                var page = Titles.Page(i.Title);
                return page.Length > 0 && !Titles.IsBlankPage(page) ? Titles.Short(page, 60) : Addresses.Site(i.What);
            default:
                var what = i.What.Length > 0 ? i.What : i.Exe;
                var app = Titles.Leaf(what);
                return Titles.Short(app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app, 40);
        }
    }

    private static string FolderTitle(string title)
    {
        var t = Titles.Documents(title) is [var first, ..] ? first : title;
        return t.Length > 0 ? t : "a folder";
    }

    /// <summary>"a", "a and b", "a, b and 2 more".</summary>
    public static string List(IEnumerable<string> names, int most = 3)
    {
        var all = names.Where(n => n.Length > 0).ToList();
        if (all.Count > most + 1) return string.Join(", ", all.Take(most)) + $" and {all.Count - most} more";
        return all.Count switch { 0 => "", 1 => all[0], _ => string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1] };
    }

    /// <summary>What a put line of Claude's asks for, checked: web addresses, documents and folders on this PC, app names. Null with a plain reason when it is not one of them.</summary>
    public static SceneItem? From(Step.Put put, out string problem)
    {
        problem = "";
        var what = put.What.Trim();
        var kind = put.Kind;
        if (what.Length == 0) { problem = "one thing for the scene had no name"; return null; }
        if (kind != PutKind.Web && (what.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || what.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) kind = PutKind.Url;
        switch (kind)
        {
            case PutKind.Web:
                return new SceneItem { Kind = PutKind.Url, What = Addresses.Search(what, put.Query ?? ""), Title = (put.Query ?? what).Trim(), Slot = put.Slot };
            case PutKind.Url:
                if (Addresses.Web(what) is not { } url) { problem = $"\"{Titles.Short(what)}\" is not a web address"; return null; }
                return new SceneItem { Kind = PutKind.Url, What = url, Slot = put.Slot };
            case PutKind.File:
                var path = KnownFolder(what) ?? Environment.ExpandEnvironmentVariables(what).Replace('/', '\\');
                if (path.StartsWith(@"\\", StringComparison.Ordinal)) { problem = $"\"{Titles.Short(Titles.Leaf(path))}\" is on another computer"; return null; }
                // On a PC a full path starts with a drive; the second half is only for tests on other systems.
                if (!(path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\') && KnownFolder(what) is null) { problem = $"\"{Titles.Short(what)}\" is not a full path"; return null; }
                if (Titles.IsProgram(path)) { problem = $"\"{Titles.Short(Titles.Leaf(path))}\" is a program, and a scene only opens documents, folders and installed apps"; return null; }
                return new SceneItem { Kind = PutKind.File, What = path, Slot = put.Slot };
            default:
                if (what.Contains('\\') || what.Contains("://") || Titles.IsProgram(what) && !what.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { problem = $"\"{Titles.Short(Titles.Leaf(what))}\" is not the name of an app"; return null; }
                return new SceneItem { Kind = PutKind.App, What = what, Slot = put.Slot };
        }
    }

    /// <summary>"Downloads", "my documents" as the real folder, wherever the owner moved it.</summary>
    internal static string? KnownFolder(string words)
    {
        var w = words.Trim().ToLowerInvariant();
        if (w.StartsWith("my ", StringComparison.Ordinal)) w = w[3..];
        if (w.EndsWith(" folder", StringComparison.Ordinal)) w = w[..^7];
        Environment.SpecialFolder? special = w switch
        {
            "documents" => Environment.SpecialFolder.MyDocuments, "desktop" => Environment.SpecialFolder.DesktopDirectory, "pictures" => Environment.SpecialFolder.MyPictures,
            "music" => Environment.SpecialFolder.MyMusic, "videos" => Environment.SpecialFolder.MyVideos, _ => null,
        };
        var path = special is { } s ? Environment.GetFolderPath(s) : w == "downloads" ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") : "";
        return path.Length > 0 ? path : null;
    }
}
