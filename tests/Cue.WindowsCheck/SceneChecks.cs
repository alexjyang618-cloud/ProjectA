using System.Diagnostics;
using System.IO;
using Cue.App.Staging;
using Cue.Core;
using Cue.Core.Scenes;

namespace Cue.WindowsCheck;

/// <summary>
/// Scenes on a real Windows desktop: Notepad with a file, an Explorer folder and an Edge window with a local page. Each
/// check starts from a clean desktop, can run alone, and closes only the windows it opened.
/// </summary>
public static class SceneChecks
{
    private static readonly Box NotepadPlace = new(0.02, 0.03, 0.46, 0.6), FolderPlace = new(0.5, 0.05, 0.45, 0.4), EdgePlace = new(0.3, 0.5, 0.6, 0.48);

    /// <summary>The capture finds the file, the folder and the page, with their places.</summary>
    public static async Task<(bool Ok, string Note)> CaptureFindsWhatIsOpen(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir);
        if (set.Problem is { } p) return (false, p);
        var clock = Stopwatch.StartNew();
        var seen = await set.Host.CaptureAsync(Limit(15));
        var ms = clock.ElapsedMilliseconds;
        var notes = new List<string> { $"{seen.Count} windows in {ms} ms" };
        var ok = true;
        foreach (var part in set.Parts)
        {
            var found = seen.FirstOrDefault(s => SceneItems.Same(s, part));
            if (found is null) { ok = false; notes.Add($"{SceneItems.Name(part)} was not found; seen: {string.Join(", ", seen.Select(s => $"{s.Kind} {s.What} ({s.Exe}, \"{s.Title}\")"))}"); continue; }
            var off = Off(found.Place, part.Place);
            if (off > 0.02) { ok = false; notes.Add($"{SceneItems.Name(part)} is reported {off:P1} off its place"); }
        }
        return (ok, string.Join("; ", notes));
    }

    /// <summary>"Save this", "that's a wrap", "open it again": all three go away and come back to their places, in the same windows.</summary>
    public static async Task<(bool Ok, string Note)> WrapAndOpenPutEverythingBack(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir);
        if (set.Problem is { } p) return (false, p);
        var stage = new QuietStage();
        using var director = new SceneDirector(new SceneStore(set.Folders), set.Host, stage, new SystemClock(), () => new Settings());
        Screenshot(Path.Combine(outDir, "scene-1-before.png"));
        var saved = await director.SaveAsync("Check", Limit(20));
        if (!saved.Ok) return (false, "save: " + saved.Fact);
        var wrapped = await director.WrapAsync("", Limit(20));
        await Task.Delay(700);
        var up = set.Windows.Where(w => !StagingNative.IsIconic(w)).ToList();
        Screenshot(Path.Combine(outDir, "scene-2-wrapped.png"));
        if (!wrapped.Ok || up.Count > 0) return (false, $"wrap: {wrapped.Fact}; {up.Count} of the windows are still up: {string.Join(", ", up.Select(StagingNative.Title))}");
        var note = new SceneStore(set.Folders).Get("Check")!.LeftOff;

        var clock = Stopwatch.StartNew();
        stage.Begin();
        var opened = await director.OpenAsync("check", Limit(40));
        var ms = clock.ElapsedMilliseconds;
        await Task.Delay(1800);
        Screenshot(Path.Combine(outDir, "scene-3-opened.png"));
        if (!opened.Ok || opened.Fact.Contains(", but ")) return (false, "open: " + opened.Fact);
        var after = Desk.Windows().Select(w => w.Handle).ToHashSet();
        var problems = new List<string>();
        for (int i = 0; i < set.Parts.Count; i++)
        {
            var name = SceneItems.Name(set.Parts[i]);
            if (!after.Contains(set.Windows[i]) || StagingNative.IsIconic(set.Windows[i])) { problems.Add($"{name} was not reused"); continue; }
            var off = Off(Place(set.Windows[i]), set.Parts[i].Place);
            if (off > 0.02) problems.Add($"{name} is {off:P1} off its place");
        }
        var extra = after.Count(h => !set.Before.Contains(h) && !set.Windows.Contains(h));
        if (extra > 0) problems.Add($"{extra} windows were opened again instead of reused");
        if (stage.Cards.Count == 0) problems.Add("no title card");
        return (problems.Count == 0, $"{string.Join("; ", problems.DefaultIfEmpty("all three are back in their own windows"))}; opened in {ms} ms, card after {stage.FirstCardMs:0} ms; left off: {note}");
    }

    /// <summary>The windows were closed: opening the scene starts the apps again and puts them in the same places.</summary>
    public static async Task<(bool Ok, string Note)> OpenStartsWhatWasClosed(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir);
        if (set.Problem is { } p) return (false, p);
        using var director = new SceneDirector(new SceneStore(set.Folders), set.Host, new QuietStage(), new SystemClock(), () => new Settings());
        var saved = await director.SaveAsync("Check", Limit(20));
        if (!saved.Ok) return (false, "save: " + saved.Fact);
        await set.CloseAllAsync();
        var clock = Stopwatch.StartNew();
        var opened = await director.OpenAsync("check", Limit(60));
        var ms = clock.ElapsedMilliseconds;
        await Task.Delay(1800);
        Screenshot(Path.Combine(outDir, "scene-4-started-again.png"));
        if (!opened.Ok || opened.Fact.Contains(", but ")) return (false, "open: " + opened.Fact);
        var seen = await set.Host.CaptureAsync(Limit(15));
        var problems = new List<string>();
        foreach (var part in set.Parts)
        {
            if (seen.FirstOrDefault(s => SceneItems.Same(s, part)) is not { } found) problems.Add($"{SceneItems.Name(part)} is not there");
            else if (Off(found.Place, part.Place) is var off && off > 0.02) problems.Add($"{SceneItems.Name(part)} is {off:P1} off its place");
        }
        return (problems.Count == 0, $"{string.Join("; ", problems.DefaultIfEmpty("all three started again in their places"))}; {ms} ms");
    }

    /// <summary>Claude builds a scene line by line and gives the same slot three times: everything ends up side by side and the scene is saved.</summary>
    public static async Task<(bool Ok, string Note)> ANewSceneIsBuiltLive(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir, open: false);
        var store = new SceneStore(set.Folders);
        using var director = new SceneDirector(store, set.Host, new QuietStage(), new SystemClock(), () => new Settings());
        var clock = Stopwatch.StartNew();
        director.Stage("Live check");
        foreach (var part in set.Parts.Where(i => i.Kind == PutKind.File))
        {
            director.Put(new Step.Put(Slot.Left, PutKind.File, part.What));
            await Task.Delay(150);
        }
        director.Put(new Step.Put(Slot.Left, PutKind.App, "Calculator"));
        director.Put(new Step.Put(Slot.Left, PutKind.App, "No Such App 123"));
        var r = await director.CurtainAsync("Everything is up.", Limit(60));
        var ms = clock.ElapsedMilliseconds;
        await Task.Delay(1800);
        Screenshot(Path.Combine(outDir, "scene-5-live.png"));
        var scene = store.Get("Live check");
        var good = r.Ok && r.Fact.Contains("No Such App 123 is not installed") && scene is { Items.Count: >= 2 } && scene.Items.All(a => scene.Items.All(b => ReferenceEquals(a, b) || !SlotMath.Clash(a.Place!.Value, b.Place!.Value)));
        return (good, $"{r.Fact}; {ms} ms");
    }

    /// <summary>What a mood changes can be read before, and the volume can be set by the device's own name. It is set to what it is, so nobody hears or sees a thing.</summary>
    public static async Task<(bool Ok, string Note)> AMoodCanBeReadAndPutBack(string outDir)
    {
        var now = await MoodSetter.ReadAsync(null, Limit(5));
        await MoodSetter.PutAsync(new() { Output = now.Output, Volume = now.Volume }, Limit(5));
        var after = await MoodSetter.ReadAsync(now.Output.Length > 0 ? now.Output : null, Limit(5));
        var ok = now.AppsDark is not null && now.WindowsDark is not null && now == after;
        return (ok, $"volume {now.Volume?.ToString() ?? "none"}, muted {now.Muted}, dark {now.AppsDark} and {now.WindowsDark}{(now == after ? "" : $"; afterwards {after.Volume}, {after.Muted}")}");
    }

    /// <summary>A window that stopped answering costs nobody else time.</summary>
    public static async Task<(bool Ok, string Note)> AHungWindowHoldsNothingUp(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir);
        if (set.Problem is { } p) return (false, p);
        // Not Start-Sleep: that one goes on answering messages while it waits, so the window never hangs.
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Cue hung window'; $f.Show(); [Windows.Forms.Application]::DoEvents(); [Threading.Thread]::Sleep(60000)";
        using var hung = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-WindowStyle", "Hidden", "-Command", script]) { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            // Windows calls a window hung after five seconds without an answer.
            var there = await Until(() => Desk.Windows().Any(w => w.Title.Contains("Cue hung window") && StagingNative.IsHungAppWindow(w.Handle)), 20);
            var clock = Stopwatch.StartNew();
            var seen = await set.Host.CaptureAsync(Limit(20));
            var capture = clock.ElapsedMilliseconds;
            clock.Restart();
            await set.Host.ClearAsync([], false, Limit(20));
            var clear = clock.ElapsedMilliseconds;
            await Task.Delay(700);
            var down = set.Windows.All(StagingNative.IsIconic);
            return (there && capture < 4000 && clear < 1000 && down, $"hung window {(there ? "there" : "missing")}, capture {capture} ms ({seen.Count} windows), clear {clear} ms, the others are {(down ? "minimised" : "still up")}");
        }
        finally { hung.Kill(true); }
    }

    /// <summary>"--outline" is made to be shown to somebody: it says how a browser's window is built, and nothing about what is open in it.</summary>
    public static async Task<(bool Ok, string Note)> TheOutlineOfABrowserTellsNothingPrivate(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir, open: false);
        using var site = new Site();
        Process.Start(new ProcessStartInfo("msedge.exe", ["--no-first-run", "--new-window", site.Url("secretword"), site.Url("otherword")]) { UseShellExecute = true })?.Dispose();
        Win? Mine() => Desk.Windows().FirstOrDefault(w => w.Exe == "msedge.exe" && !set.Before.Contains(w.Handle) && w.Title.Contains("Cue page"));
        if (!await Until(() => Mine() is not null, 25)) return (false, "Edge did not open");
        BrowserPage? page = null, bare = null;
        using (var reader = new BrowserReader())
        {
            await Until(() => (page = Mine() is { } w ? reader.Read(w.Handle) : null) is { HasBar: true, Tabs.Count: 2 }, 15);
            // A window that shows no address bar. Edge keeps a hidden one in it, but what counts here is that the page itself gives the address too.
            Process.Start(new ProcessStartInfo("msedge.exe", ["--no-first-run", "--app=" + site.Url("barelyword")]) { UseShellExecute = true })?.Dispose();
            await Until(() => (bare = Desk.Windows().FirstOrDefault(w => w.Exe == "msedge.exe" && w.Title.Contains("barelyword")) is { } w ? reader.Read(w.Handle) : null) is { InPage: not null }, 25);
        }
        var file = Path.Combine(outDir, "outline.txt");
        Cue.App.Start.Outline.Write("msedge.exe", file);
        var text = File.ReadAllText(file);
        string[] secret = ["secretword", "otherword", "barelyword", "Cue page", "localhost", new Uri(site.Url("x")).Port.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        var told = secret.Where(s => text.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
        var useful = text.Contains("value:http") && text.Contains("2 tabs") && text.Contains("TabItem");
        return (told.Count == 0 && useful && page is { HasBar: true, Tabs.Count: 2 } && bare?.InPage == site.Url("barelyword"), $"{text.Length} letters{(told.Count > 0 ? "; it tells " + string.Join(", ", told) : "")}{(useful ? "" : "; it says too little")}; the page itself gives {bare?.InPage ?? "no address"}");
    }

    /// <summary>
    /// Two Edge windows with several tabs and two folders, while another folder is open already: each comes in a window of its
    /// own, a save finds all tabs, and after everything was closed the saved scene brings the same back.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TwoWindowsOfOneAppAndTheirTabs(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir, open: false);
        using var site = new Site();
        string One(string name) { var d = Path.Combine(set.Folder, name); Directory.CreateDirectory(d); return d; }
        Process.Start(new ProcessStartInfo(One("Cue other folder")) { UseShellExecute = true })?.Dispose();
        await Until(() => Desk.Windows().Any(w => w.Title.Contains("Cue other folder")), 15);
        IReadOnlyList<SceneItem> parts =
        [
            new() { Kind = PutKind.File, What = One("Cue folder A"), Exe = "explorer.exe", Place = new(0, 0, 0.5, 0.55) },
            new() { Kind = PutKind.File, What = One("Cue folder B"), Exe = "explorer.exe", Place = new(0.5, 0, 0.5, 0.55) },
            new() { Kind = PutKind.Url, What = site.Url("one"), Exe = "msedge.exe", Place = new(0, 0.4, 0.55, 0.6), Tabs = [site.Url("two"), site.Url("three")] },
            new() { Kind = PutKind.Url, What = site.Url("four"), Exe = "msedge.exe", Place = new(0.42, 0.45, 0.55, 0.55), Tabs = [site.Url("five")] },
        ];
        var store = new SceneStore(set.Folders);
        store.Save(new Scene { Name = "Double", Items = parts });
        using var director = new SceneDirector(store, set.Host, new QuietStage(), new SystemClock(), () => new Settings());
        var problems = new List<string>();
        async Task<string> OpenAndLook(string shot)
        {
            var clock = Stopwatch.StartNew();
            var opened = await director.OpenAsync("double", Limit(50));
            var ms = clock.ElapsedMilliseconds;
            if (!opened.Ok || opened.Fact.Contains(", but ")) problems.Add($"{shot}: {opened.Fact}");
            await Task.Delay(1800);
            Screenshot(Path.Combine(outDir, shot + ".png"));
            // The browser writes its list of visited pages about ten seconds later.
            string[] names = ["Cue page two", "Cue page three", "Cue page five"];
            await Until(() => TabAddresses.Find("msedge.exe", names).Count == names.Length, 25);
            var listed = clock.ElapsedMilliseconds;
            var seen = await set.Host.CaptureAsync(Limit(15));
            foreach (var part in parts)
            {
                if (seen.FirstOrDefault(s => SceneItems.Key(s) == SceneItems.Key(part)) is not { } found) { problems.Add($"{shot}: {SceneItems.Name(part)} has no window of its own; seen: {string.Join(", ", seen.Select(s => $"{s.What} +{s.Tabs.Count}"))}"); continue; }
                if (Off(found.Place, part.Place) is var off && off > 0.02) problems.Add($"{shot}: {SceneItems.Name(part)} is {off:P1} off its place");
                if (!part.Tabs.Order().SequenceEqual(found.Tabs.Order())) problems.Add($"{shot}: {SceneItems.Name(part)} has {found.Tabs.Count} of {part.Tabs.Count} further tabs, {found.MoreTabs} unknown");
            }
            var up = Desk.Windows().Where(w => !set.Before.Contains(w.Handle) && !w.Minimized).ToList();
            if (up.Count != parts.Count) problems.Add($"{shot}: {up.Count} windows are up instead of {parts.Count}: {string.Join(", ", up.Select(w => w.Title))}");
            return $"open {ms} ms, tabs known after {listed} ms";
        }
        var first = await OpenAndLook("scene-6-double");
        var saved = await director.SaveAsync("double", Limit(20));
        var closed = await director.WrapAsync("", true, Limit(20));
        var gone = await Until(() => !Desk.Windows().Any(w => !set.Before.Contains(w.Handle) && w.Exe is "msedge.exe"), 6);
        await set.CloseAllAsync();
        var second = await OpenAndLook("scene-7-double-again");
        return (problems.Count == 0, $"{string.Join("; ", problems.DefaultIfEmpty("four windows with their tabs, twice"))}; first {first}; second {second}; {saved.Fact}; {closed.Fact}; the browser {(gone ? "closed" : "did not close by itself")}");
    }

    /// <summary>The page went on to another address after it was opened, as sign-ins do. "Open it" once more takes the same window.</summary>
    public static async Task<(bool Ok, string Note)> APageThatMovedOnIsNotOpenedTwice(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir, open: false);
        using var site = new Site();
        using var director = new SceneDirector(new SceneStore(set.Folders), set.Host, new QuietStage(), new SystemClock(), () => new Settings());
        director.Stage("Moved");
        director.Put(new Step.Put(Slot.Full, PutKind.Url, site.Url("start")));
        var first = await director.CurtainAsync("Up.", Limit(40));
        List<Win> Pages() => [.. Desk.Windows().Where(w => !set.Before.Contains(w.Handle) && Titles.IsBrowser(w.Exe))];
        var moved = await Until(() => Pages().Any(w => w.Title.Contains("Cue page arrived")), 15);
        var before = Pages().Select(w => w.Handle).ToList();
        var clock = Stopwatch.StartNew();
        var again = await director.OpenAsync("moved", Limit(40));
        var ms = clock.ElapsedMilliseconds;
        await Task.Delay(1500);
        var after = Pages();
        return (first.Ok && again.Ok && moved && after.Count == 1 && before.SequenceEqual(after.Select(w => w.Handle)) && !after[0].Minimized, $"{first.Fact}; moved on: {moved}; then {after.Count} browser windows, {again.Fact} in {ms} ms");
    }

    /// <summary>An empty tab in front of two pages: the pages are the window. And a page of a second profile stays with that profile.</summary>
    public static async Task<(bool Ok, string Note)> TabsAndProfilesAreRead(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir, open: false);
        using var site = new Site();
        // --no-first-run: a new profile greets the owner otherwise.
        void Edge(params string[] args) => Process.Start(new ProcessStartInfo("msedge.exe", ["--no-first-run", .. args]) { UseShellExecute = true })?.Dispose();
        Edge("--new-window", "about:blank", site.Url("two"), site.Url("three"));
        // Earlier checks left pages with these names, at other addresses. The browser writes its list a few seconds late.
        await Until(() => TabAddresses.Find("msedge.exe", ["Cue page two", "Cue page three"]) is { Count: 2 } known && known["Cue page two"][0] == site.Url("two") && known["Cue page three"][0] == site.Url("three"), 40);
        Edge("--profile-directory=Profile 7", "--new-window", site.Url("school"));
        await Until(() => Desk.Windows().Any(w => w.Title.Contains("Cue page school")), 25);
        await Task.Delay(2000);
        Screenshot(Path.Combine(outDir, "scene-8-profiles.png"));
        var ids = string.Join(", ", Desk.Windows().Where(w => w.Exe == "msedge.exe" && !set.Before.Contains(w.Handle)).Select(w => $"\"{StagingNative.Aumid(w.Handle)}\""));
        var seen = await set.Host.CaptureAsync(Limit(15));
        var pages = seen.FirstOrDefault(s => s.What == site.Url("two") || s.What == site.Url("three"));
        var school = seen.FirstOrDefault(s => s.What == site.Url("school"));
        var note = $"behind the empty tab: {pages?.Tabs.Count + 1 ?? 0} of 2 pages, profile \"{pages?.Profile}\"; second profile: \"{school?.Profile}\" (ids {ids}); seen: {string.Join(", ", seen.Select(s => $"{s.Kind} \"{s.What}\" +{s.Tabs.Count} \"{s.Title}\""))}";
        try
        {
            if (pages is not { Tabs.Count: 1 } || school is null || school.Profile != "Profile 7") return (false, note);
            await set.CloseAllAsync();
            // The first profile was used last, so only a scene that knows better opens the second one.
            Edge("--profile-directory=Default", "--new-window", "about:blank");
            await Until(() => Desk.Windows().Any(w => w.Exe == "msedge.exe" && !set.Before.Contains(w.Handle)), 15);
            var placed = await set.Host.PlaceAsync(school with { Place = EdgePlace }, Limit(30));
            await Task.Delay(1500);
            var back = (await set.Host.CaptureAsync(Limit(15))).FirstOrDefault(s => s.What == school.What);
            return (placed.Ok && back?.Profile == "Profile 7", $"{note}; opened again in \"{back?.Profile}\"");
        }
        finally
        {
            // Later checks expect the first profile.
            await set.CloseAllAsync();
            Edge("--profile-directory=Default", "--new-window", "about:blank");
            await Until(() => Desk.Windows().Any(w => w.Exe == "msedge.exe" && !set.Before.Contains(w.Handle)), 15);
        }
    }

    /// <summary>An app that needs longer than the scene waits: it is named as still starting, and goes to its place when it comes.</summary>
    public static async Task<(bool Ok, string Note)> ASlowAppComesToItsPlaceLater(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir, open: false);
        // No time at all: with a little of it a quick start of Notepad was seen at once, and that is not what this is about.
        using var host = new SceneHost(set.Folders) { WindowLimit = TimeSpan.Zero };
        var item = set.Parts[0];
        // Only to have the list of apps, so that its loading is not part of the time.
        await host.CaptureAsync(Limit(15));
        var clock = Stopwatch.StartNew();
        var r = await host.PlaceAsync(item, Limit(20));
        var ms = clock.ElapsedMilliseconds;
        nint Window() => Desk.Windows().FirstOrDefault(w => !set.Before.Contains(w.Handle) && w.Title.Contains("Cue check notes"))?.Handle ?? 0;
        var there = await Until(() => Window() is var h && h != 0 && Off(Place(h), item.Place) <= 0.02, 15);
        return (!r.Ok && r.Fact.Contains("is still starting") && there, $"\"{r.Fact}\" after {ms} ms; {(there ? $"in its place after {clock.ElapsedMilliseconds} ms" : $"{(Window() == 0 ? "no window" : $"{Off(Place(Window()), item.Place):P1} off its place")}")}");
    }

    /// <summary>
    /// "Continue where you left off" is on (by policy, which Cue reads; Edge itself only follows that one in a company). So the
    /// browser starts by itself first, and the empty window that comes with it does not stay.
    /// </summary>
    public static async Task<(bool Ok, string Note)> ABrowserThatContinuesLeavesNothingExtra(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir, open: false);
        if (Desk.Windows().Any(w => w.Exe == "msedge.exe")) return (false, "Edge is open already, so this check says nothing");
        using var site = new Site();
        const string policy = @"Software\Policies\Microsoft\Edge";
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(policy);
        key.SetValue("RestoreOnStartup", 1);
        try
        {
            var store = new SceneStore(set.Folders);
            store.Save(new Scene { Name = "Goes on", Items = [new() { Kind = PutKind.Url, What = site.Url("one"), Exe = "msedge.exe", Place = EdgePlace }] });
            using var director = new SceneDirector(store, set.Host, new QuietStage(), new SystemClock(), () => new Settings());
            var clock = Stopwatch.StartNew();
            var r = await director.OpenAsync("goes on", Limit(50));
            var ms = clock.ElapsedMilliseconds;
            await Task.Delay(2500);
            Screenshot(Path.Combine(outDir, "scene-9-goes-on.png"));
            var windows = Desk.Windows().Where(w => w.Exe == "msedge.exe").ToList();
            return (r.Ok && windows.Count == 1 && windows[0].Title.Contains("Cue page one") && Off(Place(windows[0].Handle), EdgePlace) <= 0.02, $"{r.Fact} in {ms} ms; {windows.Count} Edge windows: {string.Join(", ", windows.Select(w => w.Title))}");
        }
        finally { key.DeleteValue("RestoreOnStartup", false); }
    }

    // ---- the props -----------------------------------------------------------------------------------------------------------

    /// <summary>A few pages on this machine, so that no check depends on the internet: /two is called "Cue page two".</summary>
    internal sealed class Site : IDisposable
    {
        private readonly System.Net.HttpListener listener = new();
        private readonly int port;

        public Site()
        {
            using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0)) { probe.Start(); port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; }
            listener.Prefixes.Add($"http://localhost:{port}/");
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    try
                    {
                        var c = await listener.GetContextAsync();
                        var name = c.Request.Url!.AbsolutePath.Trim('/');
                        var go = name == "start" ? "<meta http-equiv='refresh' content='2;url=/arrived'>" : "";
                        var bytes = System.Text.Encoding.UTF8.GetBytes($"<!doctype html><title>Cue page {name}</title>{go}<body style='font:40px Segoe UI'>Page {name}");
                        c.Response.ContentType = "text/html; charset=utf-8";
                        if (name == "favicon.ico") c.Response.StatusCode = 404; else await c.Response.OutputStream.WriteAsync(bytes);
                        c.Response.Close();
                    }
                    catch (Exception e) when (e is System.Net.HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
                }
            });
        }

        public string Url(string page) => $"http://localhost:{port}/{page}";
        public void Dispose() => listener.Close();
    }

    internal sealed class Props : IAsyncDisposable
    {
        public required SceneHost Host { get; init; }
        public required DataFolders Folders { get; init; }
        /// <summary>Where the check may put files of its own.</summary>
        public required string Folder { get; init; }
        public required IReadOnlyList<SceneItem> Parts { get; init; }
        public List<nint> Windows { get; } = [];
        public HashSet<nint> Before { get; init; } = [];
        public string? Problem { get; private set; }

        public static async Task<Props> OpenAsync(string outDir, bool open = true)
        {
            var root = Path.Combine(Path.GetFullPath(outDir), "scene props " + Guid.NewGuid().ToString("N")[..6]);
            string folder = Path.Combine(root, "Cue figures, final"), file = Path.Combine(root, "Cue check notes.txt"), page = Path.Combine(root, "Cue check page.html");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "one.txt"), "1");
            File.WriteAllText(file, "Notes for the scene check.");
            File.WriteAllText(page, "<!doctype html><title>Cue check page</title><body style='font:40px Segoe UI;background:#22B8A6;color:white'>A local page");
            NoFirstRunPages();
            var folders = new DataFolders(Path.Combine(root, "roaming"), Path.Combine(root, "local"));
            Directory.CreateDirectory(Path.Combine(folders.Roaming, "scenes"));
            var set = new Props
            {
                Host = new SceneHost(folders), Folders = folders, Folder = root, Before = [.. Desk.Windows(untitled: true).Select(w => w.Handle)],
                Parts =
                [
                    new() { Kind = PutKind.File, What = file, Exe = "notepad.exe", Place = NotepadPlace },
                    new() { Kind = PutKind.File, What = folder, Exe = "explorer.exe", Place = FolderPlace },
                    new() { Kind = PutKind.Url, What = Addresses.FileAddress(page), Exe = "msedge.exe", Title = "Cue check page", Place = EdgePlace },
                ],
            };
            if (!open) return set;
            // Opened without Cue, as the owner would, then put in place with a plain call.
            Process.Start(new ProcessStartInfo("notepad.exe", [file]) { UseShellExecute = true })?.Dispose();
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
            Process.Start(new ProcessStartInfo("msedge.exe", ["--no-first-run", "--new-window", Addresses.FileAddress(page)]) { UseShellExecute = true })?.Dispose();
            foreach (var (title, part) in new[] { "Cue check notes", "Cue figures, final", "Cue check page" }.Zip(set.Parts))
            {
                nint h = 0;
                await Until(() => (h = Desk.Windows().FirstOrDefault(w => w.Exe == part.Exe && w.Title.Contains(title))?.Handle ?? 0) != 0, 30);
                if (h == 0) { set.Problem = $"the check could not open {title} itself; open: {string.Join(", ", Desk.Windows().Select(w => $"{w.Exe} \"{w.Title}\""))}"; return set; }
                set.Windows.Add(h);
            }
            await Task.Delay(1500);
            for (int n = 0; n < 3; n++)
            {
                for (int i = 0; i < set.Windows.Count; i++) PlainMove(set.Windows[i], set.Parts[i].Place!.Value);
                await Task.Delay(300);
            }
            return set;
        }

        public async Task CloseAllAsync()
        {
            foreach (var w in Desk.Windows().Where(w => !Before.Contains(w.Handle) && w.Exe is "notepad.exe" or "explorer.exe" or "msedge.exe" or "calc.exe" or "calculatorapp.exe" or "applicationframehost.exe"))
                if (!Before.Contains(w.Handle)) StagingNative.PostMessageW(w.Handle, StagingNative.WM_CLOSE, 0, 0);
            bool Edge() => Desk.Windows().Any(w => !Before.Contains(w.Handle) && w.Exe == "msedge.exe");
            await Until(() => Windows.All(h => !StagingNative.IsWindow(h)) && !Edge(), 8);
            // Edge can ask whether all tabs may go. On the build machine nobody answers.
            if (Edge() && Environment.GetEnvironmentVariable("CI") == "true")
                foreach (var p in Process.GetProcessesByName("msedge")) { try { p.Kill(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { } p.Dispose(); }
            await Task.Delay(500);
        }

        public async ValueTask DisposeAsync() { await CloseAllAsync(); Host.Dispose(); }
    }

    /// <summary>On the build machine only: a fresh Edge shows a welcome page instead of the address it was given.</summary>
    private static void NoFirstRunPages()
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Policies\Microsoft\Edge");
        key.SetValue("HideFirstRunExperience", 1);
    }

    private static void PlainMove(nint hwnd, Box place)
    {
        var want = SlotMath.ToPixels(place, Desk.Screens()[0].Work);
        StagingNative.ShowWindowAsync(hwnd, StagingNative.SW_SHOWNOACTIVATE);
        StagingNative.GetWindowRect(hwnd, out var all);
        var seen = StagingNative.Frame(hwnd);
        StagingNative.SetWindowPos(hwnd, 0, (int)want.X - (seen.Left - all.Left), (int)want.Y - (seen.Top - all.Top), (int)want.W + all.Width - seen.Width, (int)want.H + all.Height - seen.Height, StagingNative.SWP_NOZORDER | StagingNative.SWP_NOACTIVATE);
    }

    internal static Box Place(nint hwnd) => SlotMath.ToFraction(Desk.ToBox(StagingNative.Frame(hwnd)), Desk.Screens()[0].Work);

    /// <summary>The largest distance between two places on any side, as a share of the screen.</summary>
    internal static double Off(Box? a, Box? b) => a is not { } x || b is not { } y ? 1 : new[] { x.X - y.X, x.Y - y.Y, x.Right - y.Right, x.Bottom - y.Bottom }.Max(Math.Abs);

    internal static async Task<bool> Until(Func<bool> what, int seconds)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; await Task.Delay(100)) if (what()) return true;
        return what();
    }

    private static CancellationToken Limit(int seconds) => new CancellationTokenSource(TimeSpan.FromSeconds(seconds)).Token;

    private static void Screenshot(string path)
    {
        try
        {
            var all = Desk.Screens()[0].Bounds;
            using var picture = new System.Drawing.Bitmap((int)all.W, (int)all.H);
            using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen((int)all.X, (int)all.Y, 0, 0, picture.Size);
            picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException or ArgumentException) { File.WriteAllText(path + ".txt", e.Message); }
    }

    private sealed class QuietStage : IStage
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private double started;
        public List<TitleCard> Cards { get; } = [];
        public double FirstCardMs { get; private set; }
        public void Begin() { Cards.Clear(); started = clock.Elapsed.TotalMilliseconds; }
        public void Render(Show show) { }
        public void Level(double level) { }
        public void Title(TitleCard card) { if (Cards.Count == 0) FirstCardMs = clock.Elapsed.TotalMilliseconds - started; Cards.Add(card); }
        public void Toast(string title, string text) { }
    }
}
