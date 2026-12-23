using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Cue.Core;
using Cue.Core.Scenes;
using static Cue.App.Staging.StagingNative;

namespace Cue.App.Staging;

/// <summary>
/// The hands behind scenes on real Windows: sees what is open, opens things or finds them again, and glides them into
/// place. Every call works on worker threads and has its own limits, so a hung app or a slow disk costs one window, never the scene.
/// </summary>
public sealed class SceneHost : ISceneHost, ISceneHostExtras, IDisposable
{
    private static readonly TimeSpan WindowLimit = TimeSpan.FromSeconds(8);

    private readonly DataFolders folders;
    private readonly AppList apps = new();
    private readonly Looker looker;
    private readonly Glider glider = new();

    /// <summary>Which window belongs to which part of the scene that is being set up, so that no two parts take the same one.</summary>
    private sealed record Claim(string Key, nint Handle, int Pid) { public Func<CancellationToken, Task>? PutBack { get; init; } }
    private readonly Lock claimLock = new();
    private readonly Dictionary<string, Claim> claims = [];
    private IReadOnlyList<SceneItem> wanted = [];
    /// <summary>Late corrections after a scene is up. Anything new stops them.</summary>
    private CancellationTokenSource stay = new();

    /// <summary>One start per program at a time. Two new Chrome windows at once could not be told apart.</summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> starting = new(StringComparer.OrdinalIgnoreCase);

    public SceneHost(DataFolders folders)
    {
        this.folders = folders;
        looker = new Looker(apps);
        // Reading the Start menu takes a while; begin now, so it is there when the first scene opens.
        _ = apps.GetAsync(TimeSpan.Zero, CancellationToken.None);
    }

    public int Monitors => Desk.Screens().Count;

    // ---- capture -----------------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<SceneItem>> CaptureAsync(CancellationToken ct) => Task.Run(async () =>
    {
        var clock = Stopwatch.StartNew();
        var windows = Desk.Windows();
        var screens = Desk.Screens();
        var shown = await Task.WhenAll(windows.Select(w => looker.LookAsync(w, ct)));
        IReadOnlyList<SceneItem> items = [.. windows.Zip(shown, (w, s) =>
        {
            var at = Desk.ScreenOf(w.Handle, screens);
            return new SceneItem
            {
                Kind = s.Kind, What = s.What, Exe = s.Exe, Title = s.Title, Tabs = s.Tabs, Monitor = at, Minimized = w.Minimized,
                Place = Desk.FrameOf(w, screens[at]) is not { } frame ? SlotMath.Of(Slot.Full) : frame.Empty || !frame.Hits(screens[at].Bounds) ? null : SlotMath.ToFraction(frame, screens[at].Work),
            };
        })];
        Log.Info("scenes capture", $"{items.Count} windows in {clock.ElapsedMilliseconds} ms");
        return items;
    }, ct);

    // ---- clear -------------------------------------------------------------------------------------------------------------

    public Task ClearAsync(IReadOnlyList<SceneItem> keep, bool close, CancellationToken ct)
    {
        // Taken before anything opens: windows that come later belong to the scene and are never touched here.
        var there = Desk.Windows();
        lock (claimLock) { stay.Cancel(); claims.Clear(); wanted = keep; }
        return Task.Run(() => Task.WhenAll(there.Where(w => close || !w.Minimized).Select(w => ClearOneAsync(w, keep, close, ct))), ct);
    }

    private async Task ClearOneAsync(Win w, IReadOnlyList<SceneItem> keep, bool close, CancellationToken ct)
    {
        // Most windows can be told by a glance; only the few that might belong are asked.
        if (keep.Any(k => Could(k, w)))
        {
            var shown = Item(await looker.LookAsync(w, ct));
            if (keep.Any(k => SceneItems.Same(k, shown))) return;
        }
        if (Claimed(w.Handle)) return;
        // Closing a console would kill what runs in it, and closing asks, never forces: unsaved work gets its question.
        if (close && !SceneItems.IsConsole(w.Exe)) PostMessageW(w.Handle, WM_CLOSE, 0, 0);
        else ShowWindowAsync(w.Handle, SW_SHOWMINNOACTIVE);
    }

    private static bool Could(SceneItem item, Win w) => item.Kind switch
    {
        PutKind.Url or PutKind.Web => Titles.IsBrowser(w.Exe) || item.Exe.Length > 0 && item.Exe == w.Exe,
        PutKind.File => w.Exe == "explorer.exe" || Titles.Shows(w.Title, item.What) || Documents.IsEditor(w.Exe),
        _ => true,
    };

    private static SceneItem Item(Shown s) => new() { Kind = s.Kind, What = s.What, Exe = s.Exe, Title = s.Title, Tabs = s.Tabs };

    private bool Claimed(nint hwnd) { lock (claimLock) return claims.Values.Any(c => c.Handle == hwnd); }

    /// <summary>Takes a window for a part of the scene. False when another part has it.</summary>
    private bool Take(string key, nint hwnd, int pid)
    {
        lock (claimLock)
        {
            if (claims.Values.Any(c => c.Handle == hwnd && c.Key != key)) return false;
            claims[key] = new Claim(key, hwnd, pid);
            return true;
        }
    }

    // ---- place -------------------------------------------------------------------------------------------------------------

    public Task<StepResult> PlaceAsync(SceneItem item, CancellationToken ct) => Task.Run(async () =>
    {
        var name = SceneItems.Name(item);
        lock (claimLock) stay.Cancel();
        try
        {
            var clock = Stopwatch.StartNew();
            var key = SceneItems.Key(item);
            var (window, reused) = (await FindOpenAsync(item, key, ct), true);
            if (window is null)
            {
                reused = false;
                (window, var problem) = await StartAsync(item, key, name, ct);
                if (window is null) return StepResult.Miss(problem);
            }
            if (item.Minimized)
            {
                ShowWindowAsync(window.Handle, SW_SHOWMINNOACTIVE);
                return StepResult.Did($"opened {name}, minimised");
            }
            var moved = await MoveAsync(window, item, ct);
            if (moved == Moved.Yes) lock (claimLock) if (claims.GetValueOrDefault(key) is { } c && c.Handle == window.Handle) claims[key] = c with { PutBack = t => IsIconic(window.Handle) ? Task.CompletedTask : MoveAsync(window, item, t, again: true) };
            Log.Info("scenes place", $"{item.Kind} {(reused ? "reused" : "opened")} in {clock.ElapsedMilliseconds} ms, {moved}");
            return moved switch
            {
                Moved.NotAllowed => StepResult.Miss($"{name} runs as administrator, so Windows does not let Cue move it"),
                Moved.NotResponding => StepResult.Miss($"{name} is not responding"),
                Moved.Gone => StepResult.Miss($"{name} closed again right away"),
                _ => StepResult.Did($"opened {name}"),
            };
        }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("scenes place", e); return StepResult.Miss($"{name} could not be opened"); }
    }, ct);

    /// <summary>A window that already shows this thing.</summary>
    private async Task<Win?> FindOpenAsync(SceneItem item, string key, CancellationToken ct)
    {
        Claim? mine;
        lock (claimLock) mine = claims.GetValueOrDefault(key);
        var windows = Desk.Windows(untitled: true);
        // Placed a moment ago, now it only moves over.
        if (mine is not null && windows.FirstOrDefault(w => w.Handle == mine.Handle && w.Pid == mine.Pid) is { } again) return again;
        windows.RemoveAll(w => w.Title.Length == 0 || Claimed(w.Handle));

        if (item.Kind == PutKind.App)
        {
            var list = await apps.GetAsync(TimeSpan.FromSeconds(5), ct);
            var app = AppList.Find(list, item.What);
            var want = app is null ? new Expected(item.Exe, "", item.What) : AppList.Expect(app);
            foreach (var w in windows)
            {
                if (!WindowPick.Is(want, Seen(w, want, true, 0)) && !(item.Exe.Length > 0 && item.Exe == w.Exe)) continue;
                // A window that shows a document or page of this scene is that part's, not "the app".
                if (Others(item).Any(o => o.Exe == w.Exe && Titles.Shows(w.Title, o.Kind == PutKind.File ? o.What : o.Title))) continue;
                // A browser as such is an empty window. An installed web app runs in the same program, but is itself.
                if (Titles.IsBrowser(w.Exe) && want.Exe == w.Exe && !Titles.IsBlankPage(w.Title)) continue;
                if (Take(key, w.Handle, w.Pid)) return w;
            }
            return null;
        }
        foreach (var w in windows.Where(w => Could(item, w)))
        {
            // One hung or slow window must not use up the time of the whole part.
            Shown shown;
            try { shown = await looker.LookAsync(w, ct).WaitAsync(TimeSpan.FromSeconds(3), ct); }
            catch (TimeoutException) { continue; }
            var open = Item(shown);
            var same = SceneItems.Same(item, open) || SceneItems.Behind(open with { Title = w.Title }, [item]) is not null;
            if (same && Take(key, w.Handle, w.Pid)) return w;
        }
        return null;
    }

    private IEnumerable<SceneItem> Others(SceneItem item) { lock (claimLock) return [.. wanted.Where(o => o.Kind != PutKind.App && !ReferenceEquals(o, item))]; }

    private static SeenWindow Seen(Win w, Expected e, bool isNew, nint front) => new(w.Handle, w.Exe, w.Class, w.Title, isNew, w.Handle == front, e.Aumid.Length > 0 ? Aumid(w.Handle) : "");

    /// <summary>How to open something: what to start, what its window will be, or why it cannot be opened.</summary>
    private sealed record Plan(string File, IReadOnlyList<string> Args, Expected Window, string? Problem = null)
    {
        public static Plan No(string why) => new("", [], new(), why);
    }

    private async Task<(Win? Window, string Problem)> StartAsync(SceneItem item, string key, string name, CancellationToken ct)
    {
        var plan = await PlanAsync(item, name, ct);
        if (plan.Problem is { } why) return (null, why);
        var turn = starting.GetOrAdd(plan.Window.Exe.Length > 0 ? plan.Window.Exe : plan.Window.Aumid.Length > 0 ? plan.Window.Aumid : plan.File, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(ct);
        try
        {
            var before = Desk.Windows(untitled: true).Select(w => w.Handle).ToHashSet();
            var failed = await Limited.Sta<string?>("start", TimeSpan.FromSeconds(6), null, () => Start(plan, name), ct);
            if (failed is not null) return (null, failed);
            var window = await WaitAsync(item, key, plan.Window, before, ct);
            return (window, $"{name} did not show a window in time");
        }
        finally { turn.Release(); }
    }

    private async Task<Plan> PlanAsync(SceneItem item, string name, CancellationToken ct)
    {
        var list = await apps.GetAsync(TimeSpan.FromSeconds(6), ct);
        switch (item.Kind)
        {
            case PutKind.App:
                var app = AppList.Find(list, item.What) ?? list.Where(a => item.Exe.Length > 0 && a.Exe == item.Exe).MinBy(a => a.Name.Length);
                // Installed since the list was read?
                app ??= AppList.Find(await apps.GetAsync(TimeSpan.FromSeconds(6), ct, again: true), item.What);
                if (app is not null) return new(@"shell:AppsFolder\" + app.Id, [], AppList.Expect(app));
                var exe = item.Exe.Length > 0 ? item.Exe : item.What.Replace(" ", "");
                return SceneItems.IsConsole(exe) || AppList.PathOf(list, exe) is not { } program ? Plan.No($"{name} is not installed on this PC") : new(program, [], new(Path.GetFileName(program).ToLowerInvariant(), "", item.What));
            case PutKind.File:
                return await Limited.Sta("file", TimeSpan.FromSeconds(4), Plan.No($"{name} is on a disk that does not answer"), () => PlanFile(item, name, list), ct);
            default:
                return PlanAddress(item, name, list);
        }
    }

    private static Plan PlanFile(SceneItem item, string name, IReadOnlyList<InstalledApp> list)
    {
        var path = item.What;
        // "This PC", "Home" and other places that are not on a disk.
        if (path.StartsWith("::{", StringComparison.Ordinal)) return new("shell:" + path, [], new("explorer.exe"));
        var folder = Directory.Exists(path);
        if (!folder && !File.Exists(path))
        {
            var root = Path.GetPathRoot(path);
            if (!string.IsNullOrEmpty(root) && !Directory.Exists(root)) return Plan.No($"{name} is on {root.TrimEnd('\\')}, which is not connected");
            // Moved, but opened since: then Windows remembers the new place.
            if (Documents.Recent(Titles.Leaf(path)) is not { } moved) return Plan.No($"{name} is not where it was any more");
            path = moved;
            folder = Directory.Exists(path);
        }
        var known = item.Exe is { Length: > 0 } && item.Exe != "explorer.exe" && !SceneItems.IsConsole(item.Exe) ? item.Exe : "";
        // The folder itself, not explorer.exe with a path: that one trips over commas.
        if (folder && known.Length == 0) return new(path, [], new("explorer.exe"));
        var usual = folder ? null : Path.GetFileName(AppList.DefaultFor(Path.GetExtension(path)) ?? "").ToLowerInvariant();
        if (known.Length > 0 && (folder || known != usual || Titles.IsSource(path)) && (!Titles.IsProgram(path) || Titles.IsSource(path)) && AppList.PathOf(list, known) is { } program)
            return new(program, Documents.IsEditor(known) ? ["--new-window", path] : [path], new(known));
        // A browser would put it as one more tab into a window the owner has; the scene wants its own.
        if (!folder && Titles.IsBrowser(usual ?? "") && !Titles.IsProgram(path)) return PlanAddress(item with { Kind = PutKind.Url, What = Addresses.FileAddress(path), Exe = usual!, Tabs = [] }, name, list);
        // Without a program that only shows it, the usual one decides what happens, and a program or script would run.
        if (Titles.IsProgram(path)) return Plan.No($"{name} is a program, and a scene only opens documents, folders and installed apps");
        return new(path, [], new(usual is { Length: > 0 } and not "openwith.exe" ? usual : ""));
    }

    private static readonly HashSet<string> OtherSchemes = new(StringComparer.OrdinalIgnoreCase) { "obsidian", "spotify", "ms-settings", "ms-clock" };

    private static Plan PlanAddress(SceneItem item, string name, IReadOnlyList<InstalledApp> list)
    {
        var address = item.Kind == PutKind.Web ? Addresses.FromBar(item.What) ?? Addresses.Search("google", item.What) : item.What;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return Plan.No($"{name} has no address that can be opened");
        if (OtherSchemes.Contains(uri.Scheme)) return new(address, [], new(item.Exe));
        if (uri.Scheme is not ("http" or "https" or "file")) return Plan.No($"{name} has an address that Cue does not open");
        // Only pages: a "file:" address could name a program too.
        if (uri.IsFile && (Addresses.PathOf(address) is not { } page || Titles.IsProgram(page) || !File.Exists(page) && !Directory.Exists(page))) return Plan.No($"{name} is not where it was any more");
        var usual = AppList.DefaultFor("https");
        var exe = Titles.IsBrowser(item.Exe) ? item.Exe : Path.GetFileName(usual ?? "").ToLowerInvariant();
        var program = usual is not null && Path.GetFileName(usual).Equals(exe, StringComparison.OrdinalIgnoreCase) ? usual : AppList.PathOf(list, exe);
        // The browser of this page was uninstalled: the usual one will do.
        if (program is null && usual is not null) (program, exe) = (usual, Path.GetFileName(usual).ToLowerInvariant());
        if (program is null || !Titles.IsBrowser(exe)) return new(address, [], new(exe));

        var pages = new List<string> { address };
        var length = address.Length;
        foreach (var t in item.Tabs)
        {
            if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) continue;
            // Windows cuts command lines off at 32,767 characters.
            if ((length += t.Length + 12) > 28_000) break;
            pages.Add(t);
        }
        IReadOnlyList<string> args = exe == "firefox.exe" ? ["-new-window", address, .. pages.Skip(1).SelectMany(p => new[] { "-new-tab", p })] : ["--new-window", .. pages];
        return new(program, args, new(exe));
    }

    /// <summary>Starts it. The answer is null when that went well, else a reason in plain words.</summary>
    private static string? Start(Plan plan, string name)
    {
        AllowSetForegroundWindow(ASFW_ANY);
        try
        {
            var info = new ProcessStartInfo(plan.File) { UseShellExecute = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
            foreach (var a in plan.Args) info.ArgumentList.Add(a);
            using var p = Process.Start(info);
            return null;
        }
        catch (Win32Exception e)
        {
            Log.Error("scenes start", e);
            return e.NativeErrorCode switch
            {
                2 or 3 => $"{name} could not be found",
                5 => $"Windows did not allow {name} to open",
                1155 => $"no app on this PC opens {name}",
                1223 => $"{name} was not allowed to start",
                _ => $"Windows could not open {name}",
            };
        }
    }

    /// <summary>Watches for the window of something that was just started.</summary>
    private async Task<Win?> WaitAsync(SceneItem item, string key, Expected expected, HashSet<nint> before, CancellationToken ct)
    {
        // A link into an app behaves like the app: it may answer in the window it has.
        var watch = item.Kind == PutKind.Url && !item.What.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !item.What.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? item with { Kind = PutKind.App } : item;
        var isFolder = expected.Exe == "explorer.exe" && item.Kind == PutKind.File;
        var clock = Stopwatch.StartNew();
        for (int n = 0; clock.Elapsed < WindowLimit; n++)
        {
            await Task.Delay(n < 40 ? 40 : 80, ct);
            var windows = Desk.Windows(untitled: true).Where(w => !Claimed(w.Handle)).ToList();
            nint found = 0;
            // Explorer says exactly which window shows a folder, also when it opened it as a tab in one it had.
            if (isFolder && n % 6 == 5)
            {
                var open = await looker.FoldersAsync(ct);
                found = windows.Where(w => open.TryGetValue(w.Handle, out var tabs) && tabs.Any(t => t.TrimEnd('\\').Equals(item.What.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(w => !before.Contains(w.Handle)).FirstOrDefault()?.Handle ?? 0;
            }
            if (found == 0)
            {
                var front = GetForegroundWindow();
                found = (nint)(WindowPick.Choose(watch, expected, windows.Select(w => Seen(w, expected, !before.Contains(w.Handle), front)), clock.Elapsed) ?? 0);
            }
            if (found != 0 && windows.FirstOrDefault(w => w.Handle == found) is { } window && Take(key, window.Handle, window.Pid)) { looker.Forget(found); return window; }
        }
        return null;
    }

    private async Task<Moved> MoveAsync(Win w, SceneItem item, CancellationToken ct, bool again = false)
    {
        var screens = Desk.Screens();
        var (index, meant) = SlotMath.Monitor(item.Monitor, screens.Count);
        var screen = screens[index];
        var place = item.Place ?? SlotMath.Of(item.Slot ?? Slot.Full);
        var full = SlotMath.IsFull(place) && (GetWindowLongPtr(w.Handle, GWL_STYLE) & WS_THICKFRAME) != 0;
        if (full && IsZoomed(w.Handle) && !IsIconic(w.Handle) && MonitorFromWindow(w.Handle, MONITOR_DEFAULTTONEAREST) == screen.Handle) return Moved.Yes;
        var result = await glider.ToAsync(w.Handle, w.Pid, SlotMath.ToPixels(place, screen.Work), screen.Work, Still(), ct);
        if (result != Moved.Yes) return result;
        if (full) ShowWindowAsync(w.Handle, SW_SHOWMAXIMIZED);
        // Its own monitor is not connected: it waits behind what belongs here.
        if (!meant && !again) Behind(w.Handle);
        return result;
    }

    private static void Behind(nint hwnd) => SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNC);

    /// <summary>No gliding: the owner turned motion off in Cue or in Windows.</summary>
    private bool Still() => Settings.Load(folders.Roaming).ReducedMotion || SystemParametersInfoGet(SPI_GETCLIENTAREAANIMATION, 0, out var on, 0) && on == 0;

    // ---- finish and mood ---------------------------------------------------------------------------------------------------

    public Task FinishAsync(IReadOnlyList<SceneItem> items, CancellationToken ct) => Task.Run(() =>
    {
        var screens = Monitors;
        List<nint> order;
        List<Func<CancellationToken, Task>> back;
        CancellationToken late;
        lock (claimLock)
        {
            stay.Cancel();
            late = (stay = new CancellationTokenSource()).Token;
            back = [.. claims.Values.Select(c => c.PutBack).OfType<Func<CancellationToken, Task>>()];
            order = [.. items.Where(i => !i.Minimized).OrderBy(i => i.Monitor < screens ? 0 : 1).Select(i => claims.GetValueOrDefault(SceneItems.Key(i))).OfType<Claim>().Where(c => Desk.Alive(c.Handle, c.Pid)).Select(c => c.Handle).Distinct()];
        }
        if (order.Count == 0) return;
        Desk.Raise(order[0]);
        // Each one right below the one before. That needs no right to take the foreground.
        for (int n = 1; n < order.Count && !ct.IsCancellationRequested; n++) SetWindowPos(order[n], order[n - 1], 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNC);
        _ = StayAsync(back, late);
    }, ct);

    /// <summary>
    /// Some apps put a new window where it was the last time, a moment after it appears. So everything is looked at twice
    /// more while the owner still reads the title card. A window that is in place is not touched.
    /// </summary>
    private static async Task StayAsync(IReadOnlyList<Func<CancellationToken, Task>> back, CancellationToken ct)
    {
        try
        {
            foreach (var wait in new[] { 350, 800 })
            {
                await Task.Delay(wait, ct);
                // Holding a button is the owner moving things: from then on it is their desktop.
                if (GetAsyncKeyState(VK_LBUTTON) < 0) return;
                await Task.WhenAll(back.Select(b => b(ct)));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("scenes stay", e); }
    }

    public Task SetMoodAsync(SceneMood mood, CancellationToken ct) => MoodSetter.SetAsync(mood, Behind, ct);

    public void Dispose() { lock (claimLock) stay.Cancel(); glider.Dispose(); looker.Dispose(); }
}
