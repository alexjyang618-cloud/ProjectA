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
        if (page is { Private: true } || Titles.IsPrivate(w.Title)) return new(PutKind.App, Titles.Browsers[w.Exe], w.Exe, "(Incognito)", []);
        // Tabs without a readable address bar are still a browser window, not a web app.
        if (page is null or { HasBar: false, Tabs.Count: 0 })
        {
            // A web app in its own window has no address bar. It opens again under its own name.
            var app = await AppAsync(w, ct);
            if (app.What != Titles.Browsers[w.Exe]) return app with { Exe = "" };
            // The browser does not show its parts to other programs. The page in front can still be found by its name.
            var title = Titles.Page(w.Title);
            var visit = await Limited.Run("tabs", TimeSpan.FromMilliseconds(1200), [], () => TabAddresses.Find(w.Exe, [title]), ct);
            if (Addresses.Vouched(page?.InPage, visit.GetValueOrDefault(title)) is { } shown) return new(PutKind.Url, shown, w.Exe, title, []) { Profile = profile };
            return visit.TryGetValue(title, out var pages) ? new(PutKind.Url, pages[0], w.Exe, title, [], Sure: false) { MoreTabs = 99, Profile = profile, Late = page?.Late == true } : app with { Sure = false, Late = page?.Late == true };
        }
        var front = page.Tabs.FirstOrDefault(t => t.Front).Title is { Length: > 0 } f ? Titles.Tab(f) : Titles.Page(w.Title);
        var names = page.Tabs.Select(t => Titles.Tab(t.Title)).Where(t => t.Length > 0).ToList();
        var visits = await Limited.Run("tabs", TimeSpan.FromMilliseconds(1200), [], () => TabAddresses.Find(w.Exe, [.. names.Prepend(front)]), ct);
        // Without a bar that can be read, the page's own word counts. How Dia marks a private window is not known, so there and here the
        // list of visited pages has to agree: a private window leaves nothing in it.
        var address = page.HasBar && w.Exe != "dia.exe" ? page.Address : Addresses.Vouched(page.Address ?? (page.HasBar ? null : page.InPage), visits.GetValueOrDefault(front));
        // The bar hides "https://www."; the visit has it all.
        if (visits.TryGetValue(front, out var same)) address = address is null ? null : same.FirstOrDefault(u => Addresses.Same(u, address)) ?? address;
        var behind = new List<(string Title, string Url)>();
        var unknown = 0;
        foreach (var name in page.Tabs.Where(t => !t.Front && !Titles.IsBlankPage(t.Title)).Select(t => Titles.Tab(t.Title)))
        {
            var pages = visits.GetValueOrDefault(name) ?? [];
            // Two tabs with one name are two pages, as long as the list knows two.
            if (pages.FirstOrDefault(u => (address is null || !Addresses.Same(u, address)) && !behind.Any(b => Addresses.Same(b.Url, u))) is { } url) behind.Add((name, url));
            else if (pages.Count == 0) unknown++;
        }
        if (page.Tabs.Count > 1) Log.Info("scenes browser", $"{behind.Count} of {page.Tabs.Count - 1} other tabs have an address, {unknown} are unknown");
        if (address is null)
        {
            if (behind.Count == 0) return new(PutKind.App, Titles.Browsers[w.Exe], w.Exe, w.Title, []);
            // An empty tab in front, or somebody is typing an address: the pages behind it still count.
            ((front, address), behind) = (behind[0], behind[1..]);
        }
        return new(PutKind.Url, address, w.Exe, front, [.. behind.Take(30).Select(b => b.Url)]) { MoreTabs = unknown, Profile = profile };
    }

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
