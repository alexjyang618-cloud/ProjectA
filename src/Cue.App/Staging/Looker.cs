using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using Cue.Core;
using Cue.Core.Scenes;

namespace Cue.App.Staging;

/// <summary>What a window shows, ready to go into a scene (without its place).</summary>
/// <param name="Sure">False when the window could not be asked in time; then it is not kept for the next look.</param>
internal sealed record Shown(PutKind Kind, string What, string Exe, string Title, IReadOnlyList<string> Tabs, bool Sure = true)
{
    /// <summary>Further tabs whose address is not known.</summary>
    public int MoreTabs { get; init; }
    public string Profile { get; init; } = "";
    /// <summary>The program had no time to answer, so this is only a guess: it is worth asking once more.</summary>
    public bool Late { get; init; }
}

/// <summary>Asks windows what they show, each kind of app in its own way and all at the same time. One slow app costs only its own answer.</summary>
internal sealed class Looker(AppList apps) : IDisposable
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20), FoldersFresh = TimeSpan.FromSeconds(1);

    private readonly BrowserReader browsers = new();
    // As long as the title stays the same, the window shows the same thing: opening a scene asks each window only once.
    private readonly ConcurrentDictionary<(nint Handle, string Title), (long At, Task<Shown> Shown)> known = new();
    private readonly ConcurrentDictionary<string, string> descriptions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock folderLock = new();
    private (long At, Task<Dictionary<nint, List<string>>> Task)? folders;
    private static readonly Dictionary<nint, List<string>> NotSaid = [];

    public Task<Shown> LookAsync(Win w, CancellationToken ct)
    {
        foreach (var old in known.Where(k => Stopwatch.GetElapsedTime(k.Value.At) > Fresh).Select(k => k.Key).ToList()) known.TryRemove(old, out _);
        var entry = known.GetOrAdd((w.Handle, w.Title), _ => (Stopwatch.GetTimestamp(), AskAsync(w, CancellationToken.None)));
        return Finish();

        async Task<Shown> Finish()
        {
            var shown = await entry.Shown.WaitAsync(ct);
            if (!shown.Sure) known.TryRemove((w.Handle, w.Title), out _);
            return shown;
        }
    }

    private async Task<Shown> AskAsync(Win w, CancellationToken ct)
    {
        try
        {
            if (Titles.IsBrowser(w.Exe)) return await BrowserAsync(w, ct);
            if (w.Exe == "explorer.exe")
            {
                var open = await FoldersAsync(ct);
                if (open.TryGetValue(w.Handle, out var tabs)) return new(PutKind.File, Documents.FrontFolder(tabs, w.Title), w.Exe, w.Title, []);
                // Explorer was too busy to say. That is no answer to remember: a folder taken for a mere app is left out of a scene, so
                // the next look has to ask again.
                if (ReferenceEquals(open, NotSaid)) return await AppAsync(w, ct) with { Sure = false, Late = true };
            }
            if (w.Exe == "obsidian.exe" && Documents.Note(w.Title) is { } note) return new(PutKind.Url, note.Link, w.Exe, note.Note, []);
            // A script on a console's command line must not run again, and Store apps say nothing about their files.
            if (!w.Framed && !SceneItems.IsConsole(w.Exe))
            {
                var path = Documents.IsOffice(w.Exe) ? await Limited.Sta("office", TimeSpan.FromMilliseconds(900), null, () => Documents.FromOffice(w), ct) : null;
                path ??= await Limited.Sta("documents", TimeSpan.FromMilliseconds(1500), null, () => Documents.PathOf(w), ct);
                if (path is not null) return new(PutKind.File, path, w.Exe, w.Title, []);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("scenes look", e); }
        return await AppAsync(w, ct);
    }

    private async Task<Shown> BrowserAsync(Win w, CancellationToken ct)
    {
        var page = await Limited.Run<BrowserPage?>("browser", TimeSpan.FromMilliseconds(1800), BrowserPage.NoTime, () => browsers.Read(w.Handle), ct);
        var profile = BrowserFiles.Profile(w.Exe, StagingNative.Aumid(w.Handle));
        // The mark makes sure that a private window is recognised, and dropped, wherever this goes.
        if (page is { Private: true } || PrivateWords.InTitle(w.Title)) return new(PutKind.App, Titles.Browsers[w.Exe], w.Exe, "(Incognito)", []);
        // Tabs without a readable address bar are still a browser window, not a web app.
        var blind = page is null or { HasBar: false, Tabs.Count: 0 };
        var app = blind ? await AppAsync(w, ct) : null;
        // A web app in its own window has no address bar. It opens again under its own name.
        if (app is not null && app.What != Titles.Browsers[w.Exe]) return app with { Exe = "" };

        page ??= BrowserPage.NoTime with { Late = false };
        var strip = new TabStrip
        {
            WindowTitle = w.Title, Tabs = page.Tabs, HasBar = page.HasBar, Bar = page.Address, Pages = page.Pages, ShortNames = page.ShortNames, MustAgree = TabPages.MustAgree(w.Exe),
        };
        var title = Titles.Page(w.Title);
        var asked = new Lookup([title, .. page.Tabs.OrderByDescending(t => t.Front).Select(t => Titles.Tab(t.Title))], [.. page.Pages.Select(p => p.Url)], page.ShortNames ? TabPages.Recent : null);
        var visits = await Limited.Run<IReadOnlyList<Visit>>("tabs", TimeSpan.FromMilliseconds(1200), [], () => TabAddresses.Visits(w.Exe, profile, asked), ct);
        var open = TabPages.Read(strip, visits, DateTime.UtcNow);
        if (page.Tabs.Count > 1) Log.Info("scenes browser", $"{open.Behind.Count} of {page.Tabs.Count - 1} other tabs have an address, {open.Unknown} are unknown");
        if (app is not null)
        {
            // The browser does not show its parts to other programs. The page in front can still be found by what it says itself, or by its name.
            if (open.Address is { } shown) return new(PutKind.Url, shown, w.Exe, open.Title, []) { MoreTabs = SceneItems.SomeTabs, Profile = profile };
            return TabPages.Only(title, visits) is { } named && page.Pages.Count == 0 ? new(PutKind.Url, named, w.Exe, title, [], Sure: false) { MoreTabs = SceneItems.SomeTabs, Profile = profile, Late = page.Late } : app with { Sure = false, Late = page.Late };
        }
        var (front, name, behind) = (open.Address, open.Title, open.Behind);
        if (front is null)
        {
            if (behind.Count == 0) return new(PutKind.App, Titles.Browsers[w.Exe], w.Exe, w.Title, []) { MoreTabs = open.Unknown };
            // An empty tab in front, or somebody is typing an address: the pages behind it still count.
            (front, name, behind) = (behind[0].Url, behind[0].Title, [.. behind.Skip(1)]);
        }
        return new(PutKind.Url, front, w.Exe, name, [.. behind.Take(MostTabs).Select(b => b.Url)]) { MoreTabs = open.Unknown + Math.Max(0, behind.Count - MostTabs), Profile = profile };
    }

    /// <summary>A scene that opens more than this at once helps nobody.</summary>
    private const int MostTabs = 30;

    private async Task<Shown> AppAsync(Win w, CancellationToken ct)
    {
        var list = await apps.GetAsync(TimeSpan.FromMilliseconds(1500), ct);
        var app = AppList.Of(list, StagingNative.Aumid(w.Handle), w.Path, w.Exe);
        var exe = w.Framed ? "" : w.Exe;
        var name = app?.Name ?? Titles.Browsers.GetValueOrDefault(w.Exe) ?? (w.Framed ? Titles.Documents(w.Title).LastOrDefault() ?? w.Title : Describe(w.Path));
        return new(PutKind.App, name, exe, w.Title, []);
    }

    /// <summary>The name a program gives itself, such as "7-Zip File Manager".</summary>
    private string Describe(string path) => path.Length == 0 ? "" : descriptions.GetOrAdd(path, p =>
    {
        try { if (FileVersionInfo.GetVersionInfo(p).FileDescription?.Trim() is { Length: > 0 and <= 40 } d) return d; }
        catch (IOException) { }
        return Path.GetFileNameWithoutExtension(p);
    });

    /// <summary>Folders of all Explorer windows; one question answers for every window that asks at the same time.</summary>
    public Task<Dictionary<nint, List<string>>> FoldersAsync(CancellationToken ct)
    {
        lock (folderLock)
        {
            if (folders is { } f && Stopwatch.GetElapsedTime(f.At) < FoldersFresh) return f.Task.WaitAsync(ct);
            var task = Limited.Sta("folders", TimeSpan.FromMilliseconds(3000), NotSaid, Documents.Folders, CancellationToken.None);
            folders = (Stopwatch.GetTimestamp(), task);
            return task.WaitAsync(ct);
        }
    }

    public void Forget(nint hwnd) { foreach (var k in known.Keys.Where(k => k.Handle == hwnd).ToList()) known.TryRemove(k, out _); }

    public void Dispose() => browsers.Dispose();
}
