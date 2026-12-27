using System.Diagnostics;
using System.IO;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>
/// Apps, windows, files, sound and the rest of Windows. Safe to call from any thread. Every step ends within its limit, whatever
/// another program does: a miss says in one sentence what went wrong. Only cancelling throws (OperationCanceledException).
/// </summary>
public sealed class Shell : IShell, IKnowsBrowser, IDisposable
{
    private readonly AppIndex apps;
    private readonly Forecast forecast;

    public Shell(Func<Settings> settings, DataFolders folders)
    {
        apps = new AppIndex(folders.Local);
        forecast = new Forecast(settings);
        apps.Changed += () => AppsChanged?.Invoke();
        _ = Task.Run(WarmAsync);
    }

    /// <summary>The first use of each part is many times slower than the second. It happens here, before anyone waits for it. Changes nothing.</summary>
    private async Task WarmAsync()
    {
        await Task.Delay(1500);
        foreach (var (part, touch) in new (string, Func<Task>)[]
        {
            ("words", () => { apps.Catalog.Find("warm up"); SettingsPages.Find("warm up"); Sites.Home("warm up"); return Task.CompletedTask; }),
            ("windows", () => { foreach (var w in Desk.All()) { Desk.ExeOf(w); Desk.AppIdOf(w); } return Task.CompletedTask; }),
            ("sound", () => { Sound.Volume(null, VolumeMove.Set); return Task.CompletedTask; }),
            ("media", NowPlaying.WarmAsync),
        })
            try { await touch(); } catch (Exception e) { Log.Error("warm." + part, e); }
    }

    public IReadOnlyList<string> Apps => apps.Names;
    /// <summary>Asked each time: the owner may choose another one while Cue runs.</summary>
    string? IKnowsBrowser.Browser => PcNative.HandlerOf("https") is { Length: > 0 } exe ? exe : null;

    /// <summary>An app was installed or removed, or the first scan is done. Comes from a worker thread.</summary>
    public event Action? AppsChanged;

    /// <summary>Opens Cue's own settings window. Set by whoever has it; safe from any thread.</summary>
    public Action? OwnSettings { get; set; }

    public string? CallOff() => Power.CallOff();

    public void Dispose() { Power.CallOff(); apps.Dispose(); forecast.Dispose(); }

    public async Task<StepResult> DoAsync(Step step, ScreenState seen, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var clock = Stopwatch.StartNew();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        StepResult result;
        try
        {
            var work = Task.Run(() => RouteAsync(step, seen, token), token);
            // A step that is given up may still fail later, with nobody listening.
            _ = work.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            result = await work.WaitAsync(Limit(step), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException) { result = StepResult.Miss("that took too long, so Cue stopped waiting for it"); }
        catch (Exception e)
        {
            Log.Error("shell." + step.GetType().Name, e);
            result = StepResult.Miss("Windows reported an error");
        }
        finally { stop.Cancel(); }
        Log.Info("shell", $"{step.GetType().Name} {(result.Ok ? "ok" : "miss")} in {clock.ElapsedMilliseconds} ms");
        return result;
    }

    /// <summary>The last line of defence. The parts have shorter limits of their own that say more.</summary>
    private static TimeSpan Limit(Step step) => TimeSpan.FromSeconds(step switch { Step.Run => 24, Step.System => 18, Step.Open => 15, Step.Find => 8, Step.Web or Step.Go => 11, _ => 6 });

    private async Task<StepResult> RouteAsync(Step step, ScreenState seen, CancellationToken ct) => step switch
    {
        Step.Open s => await OpenAsync(s.What, ct),
        Step.Focus s => await Desk.FocusAsync(s.Window, seen, ct),
        Step.Close s => await Desk.CloseAsync(s.Window, seen, ct),
        Step.Snap s => await Desk.SnapAsync(s.Window, s.Slot, seen, ct),
        Step.Minimize { Window: { } n } => await Desk.MinimizeAsync(n, seen, ct),
        Step.Minimize => await Desk.ClearAsync(false, ct),
        Step.Web s => await WebAsync(Sites.Search(s.Site, s.Query), s.Query, ct),
        Step.Go s => await GoAsync(s.Url, ct),
        Step.Volume s => Sound.Volume(s.Level, s.Move),
        Step.Media s => await NowPlaying.DoAsync(s.What, ct),
        Step.Brightness s => Machine.Brightness(s),
        Step.System s when SystemWord.Parse(s.What) is { } word => await WindowsSwitches.DoAsync(word, OwnSettings, ct),
        Step.System s => await Machine.DoAsync(s.What, ct),
        Step.Find s => await Finder.DoAsync(s.Query, ct),
        Step.Run s => await CommandRun.DoAsync(s.Command, ct),
        Step.Copy s => await Clip.CopyAsync(s.Text, ct),
        Step.Clipboard => await Clip.ReadAsync(ct),
        Step.Weather s => await forecast.DoAsync(s.Place, ct),
        _ => StepResult.Miss($"{step.GetType().Name.ToLowerInvariant()} is not something Windows does"),
    };

    // ---- open ----

    private async Task<StepResult> OpenAsync(string what, CancellationToken ct)
    {
        var target = OpenTarget.Parse(what);
        if (target.What.Length == 0 && target.Kind != OpenKind.Settings) return StepResult.Miss("there was nothing to open");
        return target.Kind switch
        {
            OpenKind.Settings => await SettingsAsync(target.What, ct),
            OpenKind.Web => await GoAsync(target.What, ct),
            OpenKind.Path => await PathAsync(target.What, ct),
            _ => await NameAsync(target, ct),
        };
    }

    /// <summary>A name can be an app, a folder, a settings page, a site or a file. The surest reading wins.</summary>
    private async Task<StepResult> NameAsync(OpenTarget t, CancellationToken ct)
    {
        var name = t.What;
        if (Words.Squash(name) is "settings" or "windowssettings") return await SettingsAsync("", ct);
        var pick = apps.Catalog.Find(name);
        if (pick is { App: { } exact, Score: >= 0.985 } && KnownPlaces.Find(name, out _) is null) return await Launcher.AppAsync(exact, t.NewWindow, t.Private, ct);
        if (SettingsPages.Asked(name) && SettingsPages.Find(name) is not null) return await SettingsAsync(name, ct);
        if (KnownPlaces.Find(name, out var folderSaid) is { } place && (folderSaid || pick.App is null || pick.Score < 0.985 || place is "downloads" or "documents" or "desktop" or "pictures" or "videos" or "music"))
            return await PlaceAsync(place, t.NewWindow, ct);
        if (pick.Score < NameMatch.Sure && OpenTarget.IsBrowser(name, out var hidden) && Browser() is { } browser) return await Launcher.AppAsync(browser, t.NewWindow || hidden, t.Private || hidden, ct);
        if (pick is { App: { } sure, Score: >= NameMatch.Sure }) return await Launcher.AppAsync(sure, t.NewWindow, t.Private, ct);
        if (!pick.Tied && Sites.Home(name) is { } site) return await WebAsync(site, "", ct);
        if (pick.App is { } good) return await Launcher.AppAsync(good, t.NewWindow, t.Private, ct);
        if (FindRank.Ending(name).Length is > 1 and < 6 && await FileAsync(name, null, ct) is { } file) return file;
        if (pick.Tied) return StepResult.Miss($"several apps fit \"{Words.Short(name, 40)}\": {string.Join(", ", pick.Close)}. Use the full name");

        // Perhaps it was installed since the last look.
        if (await apps.RefreshAsync(TimeSpan.FromSeconds(3), ct) && apps.Catalog.Find(name).App is { } late) return await Launcher.AppAsync(late, t.NewWindow, t.Private, ct);
        var nothing = $"no app, folder or site called \"{Words.Short(name, 40)}\" was found on this PC" + (pick.Close.Count > 0 ? $"; the nearest names are {string.Join(", ", pick.Close)}" : "");
        // "Open my thesis": looking for the file now saves asking Claude once more.
        return await FileAsync(name, nothing, ct) ?? StepResult.Miss(nothing);
    }

    /// <summary>
    /// The browser that opens web pages. Its entry in the list may carry a profile, or no program name at all, so without a
    /// plain one the program itself is started.
    /// </summary>
    private AppEntry? Browser()
    {
        var path = PcNative.HandlerPath("https");
        var exe = Path.GetFileName(path).ToLowerInvariant();
        if (exe.Length == 0) return null;
        if (apps.Catalog.Entries.FirstOrDefault(e => e.Shown && e.Exe == exe && e.Args.Length == 0) is { } plain) return plain;
        if (!File.Exists(path)) return null;
        var name = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription;
        return new AppEntry(string.IsNullOrWhiteSpace(name) ? "the browser" : name.Trim(), AppKind.Program, path) { Exe = exe };
    }

    private static async Task<StepResult> SettingsAsync(string page, CancellationToken ct)
    {
        if (SettingsPages.Find(page) is { } known) return await Launcher.SettingsAsync(known.Uri, known.Title == "Settings" ? "Settings" : $"the {known.Title} settings", ct);
        var r = await Launcher.SettingsAsync("ms-settings:", "Settings", ct);
        return r.Ok ? r with { Fact = $"{r.Fact}, but it has no page that Cue knows as \"{Words.Short(page, 40)}\"" } : r;
    }

    private static async Task<StepResult> PlaceAsync(string place, bool fresh, CancellationToken ct)
    {
        if (Folders.PathOf(place) is not { } path) return StepResult.Miss($"there is no {place} folder on this PC");
        if (!path.StartsWith("shell:", StringComparison.Ordinal)) return await Launcher.PathAsync(path, fresh, ct);
        var (name, title) = place switch { "recyclebin" => ("the Recycle Bin", "Recycle Bin"), "thispc" => ("This PC", "This PC"), _ => ($"the {place} folder", place) };
        return await Launcher.ShellAsync(path, name, title, fresh, ct);
    }

    private static async Task<StepResult> PathAsync(string text, CancellationToken ct)
    {
        var path = Folders.Expand(text);
        bool there;
        // A drive that is asleep or a server that is gone can take half a minute to say so.
        try { there = await Sta.Run("exists", () => File.Exists(path) || Directory.Exists(path)).WaitAsync(TimeSpan.FromSeconds(4), ct); }
        catch (TimeoutException) { return StepResult.Miss("that disk or network folder is not answering"); }
        if (there) return await Launcher.PathAsync(path, false, ct);

        // The name was given without its ending: the same folder often has the one that was meant.
        var near = await Sta.Run("near", () => Near(path)).WaitAsync(TimeSpan.FromSeconds(2), ct);
        if (near.Count == 1 && OnlyShows(near[0])) return await Launcher.PathAsync(near[0], false, ct);
        return new(false, $"there is no file or folder {Words.Short(AppCatalog.FileName(path.TrimEnd('\\')), 50)} at that place", near.Count > 0 ? "Similar names there:\n" + string.Join('\n', near.Take(8)) : null);
    }

    /// <summary>Files in the same folder that have this name and an ending.</summary>
    private static List<string> Near(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(path);
            var name = Path.GetFileName(path);
            if (folder is null || name.Length == 0 || name.IndexOfAny(['*', '?']) >= 0 || !Directory.Exists(folder)) return [];
            return Directory.EnumerateFileSystemEntries(folder, name + ".*").Take(20).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    /// <summary>
    /// Safety has only seen the name that was given. A program or script that turns up under it is named with its whole path in the
    /// answer, never started: opening that path is a step of its own, which Safety judges.
    /// </summary>
    private static bool OnlyShows(string path) => FindQuery.IsHarmless(FindRank.Ending(AppCatalog.FileName(path))) || Directory.Exists(path);

    /// <summary>"report.docx" or "my thesis" without a folder: opened when there is one file of that name, listed when there are more. Null when there is none.</summary>
    /// <param name="none">What to say when files only come near the name. Null: the name was typed with its ending, so it is a file for sure.</param>
    private static async Task<StepResult?> FileAsync(string name, string? none, CancellationToken ct)
    {
        var now = DateTime.Now;
        var query = FindQuery.Parse(name, now);
        if (query.Words.Count == 0) return null;
        var found = await Finder.SearchAsync(name, now, ct);
        var same = found.Hits.Where(h => FindRank.IsCalled(h, name, query)).ToList();
        if (none is null && same.Count == 0 && found is { Note: "", Hits.Count: 1 }) same = [.. found.Hits];
        if (same.Count == 1 && OnlyShows(same[0].Path)) return await Launcher.PathAsync(same[0].Path, false, ct);
        if (found.Hits.Count == 0) return null;
        var why = same.Count > 1 ? $"there are {same.Count} files called {Words.Short(name, 50)}" : same.Count == 1 ? $"{Words.Short(name, 50)} can run things on this PC, so it only opens by its whole path" : none ?? $"no file is called exactly {Words.Short(name, 50)}";
        return new(false, why, FindRank.Text(same.Count > 0 ? new(same, "") : found, now));
    }

    // ---- web ----

    private async Task<StepResult> WebAsync(SiteHit hit, string query, CancellationToken ct)
    {
        var words = Words.Short(query);
        var done = words.Length == 0 ? $"opened {hit.Name}" : hit.Searched ? $"searched {hit.Name} for \"{words}\"" : $"opened {hit.Name}; it takes no search from outside, so the words are not in yet";
        // Spotify and the like: their own app when it is installed.
        if (hit.AppUrl is { } app && (Launcher.Handles(app[..app.IndexOf(':')]) || apps.Catalog.Find(hit.Name).Score >= 0.985)) return await Launcher.PageAsync(app, done + " in its app", ct);
        return await Launcher.PageAsync(hit.Url, done, ct);
    }

    private async Task<StepResult> GoAsync(string url, CancellationToken ct)
    {
        if (Sites.Address(url) is { } address) return await Launcher.PageAsync(address, $"opened {Sites.HostOf(address)}", ct);
        return Sites.Home(url) is { } site ? await WebAsync(site, "", ct) : StepResult.Miss($"\"{Words.Short(url, 60)}\" is not a web address");
    }
}
