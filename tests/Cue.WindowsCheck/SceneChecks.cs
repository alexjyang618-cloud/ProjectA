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

    /// <summary>A window that stopped answering costs nobody else time.</summary>
    public static async Task<(bool Ok, string Note)> AHungWindowHoldsNothingUp(string outDir)
    {
        await using var set = await Props.OpenAsync(outDir);
        if (set.Problem is { } p) return (false, p);
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Cue hung window'; $f.Show(); [Windows.Forms.Application]::DoEvents(); Start-Sleep 60";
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

    // ---- the props -----------------------------------------------------------------------------------------------------------

    private sealed class Props : IAsyncDisposable
    {
        public required SceneHost Host { get; init; }
        public required DataFolders Folders { get; init; }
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
                Host = new SceneHost(folders), Folders = folders, Before = [.. Desk.Windows(untitled: true).Select(w => w.Handle)],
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
            await Until(() => Windows.All(h => !StagingNative.IsWindow(h)), 8);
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

    private static Box Place(nint hwnd) => SlotMath.ToFraction(Desk.ToBox(StagingNative.Frame(hwnd)), Desk.Screens()[0].Work);

    /// <summary>The largest distance between two places on any side, as a share of the screen.</summary>
    private static double Off(Box? a, Box? b) => a is not { } x || b is not { } y ? 1 : new[] { x.X - y.X, x.Y - y.Y, x.Right - y.Right, x.Bottom - y.Bottom }.Max(Math.Abs);

    private static async Task<bool> Until(Func<bool> what, int seconds)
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
        public void Render(Show show) { if (Cards.Count == 0) started = clock.Elapsed.TotalMilliseconds; }
        public void Level(double level) { }
        public void Title(TitleCard card) { if (Cards.Count == 0) FirstCardMs = clock.Elapsed.TotalMilliseconds - started; Cards.Add(card); }
        public void Toast(string title, string text) { }
    }
}
