using System.Diagnostics;
using System.IO;
using Cue.App.Pc;
using Cue.Core;
using Cue.Core.Pc;
using Microsoft.Win32;

namespace Cue.WindowsCheck;

/// <summary>
/// The Pc folder on a real Windows desktop, through the same Shell the app uses. Each check stands alone, reads the outcome back
/// from Windows itself, and puts back what it changed. A note that starts with "skipped" means that this machine lacks what is
/// needed, not that it worked.
/// </summary>
public static class PcChecks
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static Shell NewShell(string outDir, string name = "pc-data")
    {
        var folder = Path.Combine(Path.GetFullPath(outDir), name);
        return new Shell(() => new Settings(), new DataFolders(folder, folder));
    }

    /// <summary>The window list as the eyes would give it, front window first.</summary>
    private static ScreenState Seen() => new()
    {
        App = "check",
        Windows = Desk.All().Select((w, i) => { PcNative.GetWindowRect(w, out var r); return new OpenWindow(i + 1, w, Desk.ExeOf(w), PcNative.Title(w), new Box(r.Left, r.Top, r.Width, r.Height), PcNative.IsIconic(w), i == 0); }).ToList(),
    };

    private static int NumberOf(ScreenState seen, nint w) => seen.Windows.First(o => o.Handle == w).N;
    private static nint Front() => PcNative.GetForegroundWindow();
    private static Task<StepResult> Do(Shell shell, Step step, ScreenState? seen = null) => shell.DoAsync(step, seen ?? ScreenState.None, None);

    private static async Task<bool> Names(Shell shell)
    {
        for (int i = 0; i < 600 && shell.Apps.Count == 0; i++) await Task.Delay(50);
        return shell.Apps.Count > 0;
    }

    /// <summary>Opens a new Notepad window and gives it, or 0 with the reason.</summary>
    private static async Task<(nint Window, string Note)> Notepad(Shell shell)
    {
        await Names(shell);
        var before = Desk.All().ToHashSet();
        var clock = Stopwatch.StartNew();
        var r = await Do(shell, new Step.Open("new window of note pad"));
        var took = clock.ElapsedMilliseconds;
        var w = Desk.All().FirstOrDefault(h => !before.Contains(h) && Desk.ExeOf(h) == "notepad.exe");
        return (w, $"{r.Fact} in {took} ms");
    }

    private static async Task Close(nint w)
    {
        if (w == 0) return;
        PcNative.PostMessageW(w, PcNative.WM_CLOSE, 0, 0);
        await Desk.UntilAsync(() => !PcNative.IsWindow(w), 3000, None);
    }

    public static async Task<(bool Ok, string Note)> AppIndexFindsNotepad(string outDir)
    {
        var clock = Stopwatch.StartNew();
        using var first = NewShell(outDir, "pc-index");
        if (!await Names(first)) return (false, "no app names after 30 s");
        var scan = clock.ElapsedMilliseconds;
        // The next start has the names before anything else happens.
        for (int i = 0; i < 100 && !File.Exists(Path.Combine(outDir, "pc-index", "apps.json")); i++) await Task.Delay(50);
        clock.Restart();
        using var second = NewShell(outDir, "pc-index");
        var cached = second.Apps.Count; var load = clock.ElapsedMilliseconds;
        await File.WriteAllLinesAsync(Path.Combine(outDir, "pc-apps.txt"), first.Apps);
        // Names of files instead of apps, second editions, toolkits and setup programs.
        var junk = first.Apps.Where(a => a is "dfrgui" or "services" or "Magnify" or "LiveCaptions" or "Administrative Tools" || a.EndsWith("(WOW)", StringComparison.Ordinal) || a.EndsWith("(ARM64)", StringComparison.Ordinal)
            || a.Contains("Cross Tools") || a.Contains("Uninstall") || a.Contains("Setup") || a.Contains("Software Development Kit")).ToList();
        string[] wanted = ["Calculator", "Settings", "File Explorer", "Control Panel", "Task Manager", "Command Prompt", "Microsoft Edge", "Google Chrome"];
        var missing = wanted.Except(first.Apps).ToList();
        var ok = first.Apps.Any(a => a.Contains("Notepad", StringComparison.OrdinalIgnoreCase)) && missing.Count == 0 && junk.Count == 0 && cached == first.Apps.Count;
        return (ok, $"{first.Apps.Count} names in {scan} ms, {cached} from the cache in {load} ms; missing: {string.Join(", ", missing)}; junk: {string.Join(", ", junk)}; first: {string.Join(", ", first.Apps.Take(12))}");
    }

    /// <summary>What an installer does: a new shortcut in the Start menu. It has to turn up by itself, and open with its arguments.</summary>
    public static async Task<(bool Ok, string Note)> ANewShortcutIsSeenAndOpens(string outDir)
    {
        using var shell = NewShell(outDir, "pc-shortcut");
        if (!await Names(shell)) return (false, "no app names after 30 s");
        await Task.Delay(1000);
        var name = "Quokka Painter " + Random.Shared.Next(100, 999);
        var text = Path.Combine(Path.GetFullPath(outDir), name + " text.txt");
        await File.WriteAllTextAsync(text, "made by a check of Cue");
        var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), name + ".lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        nint w = 0;
        try
        {
            var made = await Do(shell, new Step.Run($"$s = (New-Object -ComObject WScript.Shell).CreateShortcut('{link}'); $s.TargetPath = \"$env:windir\\system32\\notepad.exe\"; $s.Arguments = '\"{text}\"'; $s.Save()"));
            if (!File.Exists(link)) return (false, $"the shortcut could not be made: {made.Data}");
            var clock = Stopwatch.StartNew();
            await Desk.UntilAsync(() => shell.Apps.Contains(name), 15_000, None);
            var seen = clock.ElapsedMilliseconds;
            if (!shell.Apps.Contains(name)) return (false, "the new shortcut was not noticed within 15 s");
            var before = Desk.All().ToHashSet();
            var r = await Do(shell, new Step.Open(name.ToLowerInvariant().Replace("quokka", "kwokka")));
            w = Desk.All().FirstOrDefault(h => !before.Contains(h));
            var named = w != 0 && await Desk.UntilAsync(() => PcNative.Title(w).Contains(name, StringComparison.OrdinalIgnoreCase), 4000, None);
            // The five seconds are on purpose: an installer writes several shortcuts, and one look after the last of them is enough.
            return (r.Ok && named && Desk.InFront(w), $"noticed after {seen} ms, of which 5000 wait for the installer to finish; {r.Fact}; window {(w != 0 ? PcNative.Title(w) : "not there")}");
        }
        finally
        {
            // Windows looks at a new shortcut itself, and for that moment nobody can take it away.
            await Desk.UntilAsync(() => { try { File.Delete(link); return true; } catch (IOException) { return false; } }, 5000, None);
            await Close(w);
        }
    }

    public static async Task<(bool Ok, string Note)> OpensFocusesAndSnapsNotepad(string outDir)
    {
        using var shell = NewShell(outDir);
        var (pad, note) = await Notepad(shell);
        nint other = 0;
        try
        {
            if (pad == 0) return (false, "no new Notepad window: " + note);
            if (!Desk.InFront(pad)) return (false, "Notepad is open but not in front: " + note);

            // Something else in front, then Notepad again: once by its number, once by "open", which must not start another one.
            var before = Desk.All().ToHashSet();
            var folder = await Do(shell, new Step.Open("my documents folder"));
            other = Desk.All().FirstOrDefault(w => !before.Contains(w));
            if (!folder.Ok || other == 0) return (false, $"the documents folder did not open: {folder.Fact}");
            if (Desk.InFront(pad)) return (false, "the documents folder opened behind Notepad");
            var seen = Seen();
            var focus = await Do(shell, new Step.Focus(NumberOf(seen, pad)), seen);
            if (!focus.Ok || !Desk.InFront(pad)) return (false, $"focus failed: {focus.Fact}; in front: {PcNative.ClassName(Front())}");
            await Desk.RaiseAsync(other, None);
            var count = Desk.All().Count;
            var again = await Do(shell, new Step.Open("Notepad"));
            if (Desk.All().Count != count || Desk.ExeOf(Front()) != "notepad.exe") return (false, $"open did not reuse the window: {again.Fact}");

            var area = PcNative.WorkArea(pad);
            var work = new Box(area.Left, area.Top, area.Width, area.Height);
            var wrong = new List<string>();
            foreach (var slot in Enum.GetValues<Slot>())
            {
                seen = Seen();
                var r = await Do(shell, new Step.Snap(NumberOf(seen, pad), slot), seen);
                await Task.Delay(150);
                var f = PcNative.Frame(pad) ?? default;
                var goal = SlotMap.Place(slot, work);
                // A maximized window may reach a few pixels over the edge; the others must match.
                var slack = slot == Slot.Full ? 10 : 2;
                if (!r.Ok || Math.Abs(f.Left - goal.X) > slack || Math.Abs(f.Top - goal.Y) > slack || Math.Abs(f.Right - goal.Right) > slack || Math.Abs(f.Bottom - goal.Bottom) > slack)
                    wrong.Add($"{slot}: wanted {goal}, got {f.Left},{f.Top} {f.Width}x{f.Height} ({r.Fact})");
            }
            return (wrong.Count == 0, wrong.Count == 0 ? $"{note}; all {Enum.GetValues<Slot>().Length} slots exact on {work.W}x{work.H}" : string.Join("; ", wrong));
        }
        finally { await Close(pad); await Close(other); }
    }

    /// <summary>What a window is, for the notes.</summary>
    private static string Describe(nint w) => w == 0 ? "nothing" : $"{Desk.ExeOf(w)} {PcNative.ClassName(w)} \"{Words.Short(PcNative.Title(w), 40)}\"";

    /// <summary>
    /// Explorer opens a window and takes the front once more when it has loaded. Whoever asked for another window in the meantime
    /// must still get that one, and keep it.
    /// </summary>
    public static async Task<(bool Ok, string Note)> AFocusedWindowStaysInFront(string outDir)
    {
        using var shell = NewShell(outDir);
        var (pad, note) = await Notepad(shell);
        if (pad == 0) return (false, note);
        var notes = new List<string>();
        var lost = 0;
        var before = Desk.All().ToHashSet();
        try
        {
            for (int round = 1; round <= 5; round++)
            {
                await Do(shell, new Step.Open("new window of my documents folder"));
                // At once, and in the middle of loading.
                await Task.Delay((round - 1) * 60);
                var seen = Seen();
                var clock = Stopwatch.StartNew();
                var focus = await Do(shell, new Step.Focus(NumberOf(seen, pad)), seen);
                var took = clock.ElapsedMilliseconds;
                clock.Restart();
                var gone = await Desk.UntilAsync(() => !Desk.InFront(pad), 1200, None);
                if (gone || !focus.Ok) lost++;
                notes.Add($"{took} ms{(focus.Ok ? "" : " refused")}{(gone ? $", lost after {clock.ElapsedMilliseconds} ms to {Describe(Front())}" : "")}");
            }
            return (lost == 0, $"lost {lost} of 5: {string.Join("; ", notes)}");
        }
        finally { await Close(pad); foreach (var w in Desk.All().Where(w => !before.Contains(w))) await Close(w); }
    }

    /// <summary>Asked for twice, there is still one: folders, Windows' own folders, the Control Panel and apps.</summary>
    public static async Task<(bool Ok, string Note)> AskingTwiceOpensOne(string outDir)
    {
        using var shell = NewShell(outDir);
        await Names(shell);
        var before = Desk.All().ToHashSet();
        var notes = new List<string>();
        var wrong = new List<string>();
        try
        {
            foreach (var what in new[] { "downloads", "recycle bin", "this pc", "control panel", "notepad", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) })
            {
                var clock = Stopwatch.StartNew();
                var one = await Do(shell, new Step.Open(what));
                var first = clock.ElapsedMilliseconds;
                await Task.Delay(600);
                var (window, count) = (Front(), Desk.All().Count);
                clock.Restart();
                var two = await Do(shell, new Step.Open(what));
                notes.Add($"{one.Fact} in {first} ms, {two.Fact} in {clock.ElapsedMilliseconds} ms");
                await Task.Delay(600);
                if (!one.Ok || !two.Ok || Desk.All().Count != count || Front() != window) wrong.Add($"{what}: {count} windows, then {Desk.All().Count}, in front {Describe(Front())}");
            }
            // A new window is still to be had when it is asked for.
            var had = Desk.All().Count;
            var fresh = await Do(shell, new Step.Open("new window of downloads"));
            await Task.Delay(600);
            if (!fresh.Ok || Desk.All().Count != had + 1) wrong.Add($"no second Downloads window when asked: {fresh.Fact}");
            return (wrong.Count == 0, (wrong.Count > 0 ? "WRONG: " + string.Join("; ", wrong) + ". " : "") + string.Join("; ", notes));
        }
        finally { foreach (var w in Desk.All().Where(w => !before.Contains(w))) await Close(w); }
    }

    /// <summary>What people open on their first day, by the words they use. What this machine lacks is left out and named.</summary>
    public static async Task<(bool Ok, string Note)> OpensEverydayThings(string outDir)
    {
        using var shell = NewShell(outDir);
        await Names(shell);
        var before = Desk.All().ToHashSet();
        List<string> notes = [], wrong = [], absent = [];
        // What is said, the app it needs, and a word of the window's program, class or title.
        foreach (var (said, app, sign) in new[]
        {
            ("calculator", "Calculator", "calc"), ("file explorer", "File Explorer", "CabinetWClass"), ("settings", "Settings", "ApplicationFrameWindow"), ("control panel", "Control Panel", "Control Panel"),
            ("task manager", "Task Manager", "taskmgr"), ("command prompt", "Command Prompt", "Command Prompt|cmd|WindowsTerminal"), ("power shell", "Windows PowerShell", "PowerShell|WindowsTerminal"), ("paint", "Paint", "mspaint"),
            ("snipping tool", "Snipping Tool", "snip"), ("my browser", "Microsoft Edge", "msedge|chrome|firefox"), ("incognito window", "Microsoft Edge", "msedge|chrome|firefox"),
            ("word", "Word", "winword"), ("vs code", "Visual Studio Code", "code"),
        })
        {
            if (!shell.Apps.Contains(app)) { absent.Add(app); continue; }
            var clock = Stopwatch.StartNew();
            // How long an app takes to start is the machine's business. How long Cue takes to see that its window is there is not.
            var there = 0L;
            using var over = new CancellationTokenSource();
            var watch = Task.Run(async () =>
            {
                for (; !over.IsCancellationRequested; await Task.Delay(30))
                    if (Desk.All().Any(x => !before.Contains(x) && sign.Split('|').Any(s => Describe(x).Contains(s, StringComparison.OrdinalIgnoreCase)))) { Volatile.Write(ref there, clock.ElapsedMilliseconds); return; }
            });
            var r = await Do(shell, new Step.Open(said));
            var took = clock.ElapsedMilliseconds;
            over.Cancel();
            await watch;
            // A Cue with administrator rights starts apps through Explorer, which passes no switches on. It has to say so and
            // must never open a normal window instead. The owner's Cue has no such rights; this test machine has.
            if (said == "incognito window" && PcNative.SelfElevated)
            {
                notes.Add($"{said}: as administrator, {r.Fact}");
                if (r.Ok) wrong.Add($"{said}: {r.Fact}, although it cannot be private");
                continue;
            }
            await Desk.UntilAsync(() => !before.Contains(Front()) && !Desk.IsShell(Front()), 1500, None);
            var w = Front();
            var signs = Describe(w);
            notes.Add($"{said}: {r.Fact} in {took} ms{(there > 0 ? $", its window after {there}" : "")}");
            if (!r.Ok || !sign.Split('|').Any(s => signs.Contains(s, StringComparison.OrdinalIgnoreCase))) wrong.Add($"{said}: in front is {signs} ({r.Fact})");
            // After two and a half seconds Cue takes any new window for the app's. An app it had to do that for was not recognised.
            else if (took > 2500 && there > 0 && took - there > 1000) wrong.Add($"{said}: its window was there after {there} ms and recognised after {took} ms");
            // PowerShell is still starting when its window is there. Closed in that moment, it leaves an error of Windows in front of everything.
            if (said is "power shell" or "command prompt") await Task.Delay(2500);
            foreach (var mine in Desk.All().Where(x => !before.Contains(x))) await Close(mine);
        }
        return (wrong.Count == 0, (wrong.Count > 0 ? "WRONG: " + string.Join("; ", wrong) + ". " : "") + string.Join("; ", notes) + $"; not on this machine: {string.Join(", ", absent)}");
    }

    public static async Task<(bool Ok, string Note)> MinimizesAllAndComesBack(string outDir)
    {
        using var shell = NewShell(outDir);
        var (pad, note) = await Notepad(shell);
        if (pad == 0) return (false, note);
        try
        {
            var seen = Seen();
            var clock = Stopwatch.StartNew();
            var all = await Do(shell, new Step.Minimize(null));
            var down = await Desk.UntilAsync(() => Desk.All().All(PcNative.IsIconic), 2000, None);
            var took = clock.ElapsedMilliseconds;
            var twice = await Do(shell, new Step.Minimize(null));
            var desk = await Do(shell, new Step.System("showdesktop"));
            await Task.Delay(500);
            var stillDown = Desk.All().All(PcNative.IsIconic);
            var back = await Do(shell, new Step.Focus(NumberOf(seen, pad)), seen);
            return (all.Ok && down && stillDown && back.Ok && Desk.InFront(pad) && !PcNative.IsIconic(pad), $"{all.Fact}, all down after {took} ms; {twice.Fact}; {desk.Fact}, still down: {stillDown}; {back.Fact}");
        }
        finally { await Close(pad); }
    }

    /// <summary>The keys and the mouse move that Cue sends to raise a window or press "play" must not count as the owner's, who stops Cue by typing.</summary>
    public static async Task<(bool Ok, string Note)> OwnKeysDoNotStopCue(string outDir)
    {
        var ready = new TaskCompletionSource<System.Windows.Threading.Dispatcher>();
        var thread = new Thread(() => { ready.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher); System.Windows.Threading.Dispatcher.Run(); }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var ui = await ready.Task;
        try
        {
            using var keys = new Cue.App.Voice.Keys(ui, () => new Settings()) { Acting = true };
            var took = 0;
            keys.TookOver += () => Interlocked.Increment(ref took);
            await Task.Delay(200);
            PcNative.Nudge(); PcNative.Tap(0x12, 0xE8); PcNative.Tap(0xE8);
            await Task.Delay(300);
            return (took == 0, $"{took} of Cue's own keys were taken for the owner's");
        }
        finally { ui.InvokeShutdown(); }
    }

    /// <summary>
    /// Safety judges the name in the step. A program that turns up under a harmless name, in Downloads of all places, must be named
    /// and not started; a document with just that name opens.
    /// </summary>
    public static async Task<(bool Ok, string Note)> AFoundProgramIsNotStarted(string outDir)
    {
        using var shell = NewShell(outDir);
        await Names(shell);
        var mark = "quillwort" + Random.Shared.Next(1000, 9999);
        var folder = PcNative.KnownFolder("374DE290-123F-4565-9164-39C4925E467B")!;
        Directory.CreateDirectory(folder);
        string program = Path.Combine(folder, mark + " tool.exe"), text = Path.Combine(folder, mark + " essay.txt");
        File.Copy(Path.Combine(Environment.SystemDirectory, "charmap.exe"), program);
        await File.WriteAllTextAsync(text, "made by a check of Cue");
        var before = Desk.All().ToHashSet();
        try
        {
            var byName = await Do(shell, new Step.Open(mark + " tool.exe"));
            var byPath = await Do(shell, new Step.Open(Path.Combine(folder, mark + " tool")));
            var spoken = await Do(shell, new Step.Open($"my {mark} tool"));
            await Task.Delay(1500);
            var started = Desk.All().Where(w => !before.Contains(w)).Select(Describe).ToList();
            var told = new[] { byName, byPath, spoken }.All(r => !r.Ok && r.Data?.Contains(program, StringComparison.OrdinalIgnoreCase) == true);
            var essay = await Do(shell, new Step.Open($"my {mark} essay"));
            var shown = Desk.All().Any(w => !before.Contains(w) && PcNative.Title(w).Contains(mark + " essay", StringComparison.OrdinalIgnoreCase));
            return (started.Count == 0 && told && essay.Ok && shown, $"started: {string.Join(", ", started)}; {byName.Fact}; {byPath.Fact}; {spoken.Fact}; paths given: {told}; {essay.Fact}, shown: {shown}");
        }
        finally
        {
            foreach (var w in Desk.All().Where(w => !before.Contains(w))) await Close(w);
            File.Delete(program); File.Delete(text);
        }
    }

    public static async Task<(bool Ok, string Note)> MinimizesAndClosesAWindow(string outDir)
    {
        using var shell = NewShell(outDir);
        var (pad, note) = await Notepad(shell);
        if (pad == 0) return (false, note);
        var seen = Seen();
        var small = await Do(shell, new Step.Minimize(NumberOf(seen, pad)), seen);
        if (!PcNative.IsIconic(pad)) { await Close(pad); return (false, $"not minimized: {small.Fact}"); }
        var back = await Do(shell, new Step.Focus(NumberOf(seen, pad)), seen);
        if (PcNative.IsIconic(pad) || !Desk.InFront(pad)) { await Close(pad); return (false, $"did not come back: {back.Fact}"); }
        var close = await Do(shell, new Step.Close(NumberOf(seen, pad)), seen);
        var gone = !PcNative.IsWindow(pad) || !PcNative.IsWindowVisible(pad);
        if (!gone) await Close(pad);
        var late = await Do(shell, new Step.Focus(NumberOf(seen, pad)), seen);
        return (gone && !late.Ok, $"{small.Fact}; {back.Fact}; {close.Fact}; then: {late.Fact}");
    }

    /// <summary>Starts a small window made by PowerShell. The script gets a form in $f and decides what it does.</summary>
    private static async Task<(nint Window, Process Process)> Form(string title, string script)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[]
        {
            "-NoLogo", "-NoProfile", "-STA", "-Command",
            $"Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; $f.Text = '{title}'; $f.Width = 500; $f.Height = 400; $f.StartPosition = 'CenterScreen'; {script}",
        }) info.ArgumentList.Add(a);
        var p = Process.Start(info)!;
        nint w = 0;
        await Desk.UntilAsync(() => (w = Desk.All().FirstOrDefault(h => PcNative.Title(h) == title)) != 0, 20_000, None);
        await Task.Delay(400);
        return (w, p);
    }

    /// <summary>Windows that hang, ask questions, or do not take every size: each gets an honest answer in time.</summary>
    public static async Task<(bool Ok, string Note)> DifficultWindowsAreHandled(string outDir)
    {
        using var shell = NewShell(outDir);
        var notes = new List<string>();
        var wrong = new List<string>();
        var running = new List<Process>();
        async Task<(StepResult Result, long Ms)> On(nint w, Func<int, Step> step)
        {
            var seen = Seen();
            var clock = Stopwatch.StartNew();
            var r = seen.Windows.Any(o => o.Handle == w) ? await Do(shell, step(NumberOf(seen, w)), seen) : StepResult.Miss("not in the list");
            notes.Add($"{r.Fact} ({clock.ElapsedMilliseconds} ms)");
            return (r, clock.ElapsedMilliseconds);
        }
        try
        {
            // Asks before it closes.
            var (asks, p1) = await Form("Cue asks", "$f.add_FormClosing({ [void][System.Windows.Forms.MessageBox]::Show($f, 'Save?', 'Cue question') }); [void]$f.ShowDialog()");
            running.Add(p1);
            var close = await On(asks, n => new Step.Close(n));
            if (asks == 0 || !close.Result.Ok || !close.Result.Fact.Contains("asking a question") || !PcNative.IsWindow(asks)) wrong.Add("the window with a question");
            var behind = await On(asks, n => new Step.Focus(n));
            if (!behind.Result.Ok) wrong.Add("focus on a window behind its own dialog");
            p1.Kill(true);

            // Larger than the slot, fixed, and minimized while maximized.
            var (large, p2) = await Form("Cue large", "$f.MinimumSize = New-Object System.Drawing.Size 1100, 700; $f.ShowDialog()");
            running.Add(p2);
            PcNative.ShowWindowAsync(large, PcNative.SW_MAXIMIZE);
            await Task.Delay(400);
            PcNative.ShowWindowAsync(large, PcNative.SW_MINIMIZE);
            await Task.Delay(400);
            var right = await On(large, n => new Step.Snap(n, Slot.BottomRight));
            var area = PcNative.WorkArea(large);
            var f = PcNative.Frame(large) ?? default;
            if (!right.Result.Ok || PcNative.IsIconic(large) || PcNative.IsZoomed(large) || f.Right > area.Right + 2 || f.Bottom > area.Bottom + 2 || f.Left < area.Left - 2) wrong.Add($"the large window at {f.Left},{f.Top} {f.Width}x{f.Height}, minimized {PcNative.IsIconic(large)}, maximized {PcNative.IsZoomed(large)}");
            p2.Kill(true);

            var (still, p3) = await Form("Cue fixed", "$f.FormBorderStyle = 'FixedDialog'; $f.MaximizeBox = $false; $f.ShowDialog()");
            running.Add(p3);
            var was = PcNative.Frame(still) ?? default;
            var left = await On(still, n => new Step.Snap(n, Slot.Left));
            f = PcNative.Frame(still) ?? default;
            if (!left.Result.Ok || f.Width != was.Width || Math.Abs(f.Left + f.Width / 2 - (area.Left + area.Width / 4)) > 3) wrong.Add($"the fixed window at {f.Left},{f.Top} {f.Width}x{f.Height}");
            p3.Kill(true);

            // Stops answering for good. Windows calls it hung after five seconds.
            var (hung, p4) = await Form("Cue hung", "$f.Show(); [System.Windows.Forms.Application]::DoEvents(); [System.Threading.Thread]::Sleep(90000)");
            running.Add(p4);
            foreach (var wait in new[] { 0, 6000 })
            {
                await Task.Delay(wait);
                foreach (var step in new Func<int, Step>[] { n => new Step.Snap(n, Slot.Left), n => new Step.Focus(n), n => new Step.Minimize(n), n => new Step.Close(n) })
                    if ((await On(hung, step)).Ms > 7000) wrong.Add($"a hung window held Cue up after {wait} ms");
            }
            return (wrong.Count == 0, (wrong.Count > 0 ? "WRONG: " + string.Join("; ", wrong) + ". " : "") + string.Join("; ", notes));
        }
        finally { foreach (var p in running) { try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } p.Dispose(); } }
    }

    public static async Task<(bool Ok, string Note)> FindSeesANewFile(string outDir)
    {
        using var shell = NewShell(outDir);
        var word = "zebrafinch" + Random.Shared.Next(1000, 9999);
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{word} résumé.txt");
        await File.WriteAllTextAsync(path, "made by a check of Cue");
        try
        {
            var clock = Stopwatch.StartNew();
            var r = await Do(shell, new Step.Find($"{word} resume txt from today"));
            var took = clock.ElapsedMilliseconds;
            var none = await Do(shell, new Step.Find("qqzzyx nothing is called this"));
            var ok = r.Ok && r.Data?.Contains(path, StringComparison.OrdinalIgnoreCase) == true && r.Data.Contains("just now") && !none.Ok && took < 5000;
            return (ok, $"{r.Fact} in {took} ms: {r.Data}; then: {none.Fact}");
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// The Windows index alone, without the walk through the folders. It is off on servers, so on the build machine (and only there)
    /// it is started first. Not a failure when there is none; the note tells.
    /// </summary>
    public static async Task<(bool Ok, string Note)> SearchIndexAnswers(string outDir)
    {
        using var shell = NewShell(outDir);
        var clock = Stopwatch.StartNew();
        var r = await Do(shell, new Step.Find("newest document"));
        var whole = $"{r.Fact} in {clock.ElapsedMilliseconds} ms";
        await File.WriteAllTextAsync(Path.Combine(outDir, "pc-find.txt"), $"{r.Fact}\n{r.Data}");

        var roots = new List<string> { Folders.Home };
        async Task<(List<FileHit>? Hits, string Trouble)> Index(string said, bool inside)
        {
            try { return (await Sta.Run("index", () => Finder.Ask(FindQuery.Parse(said, DateTime.Now), roots, inside)).WaitAsync(TimeSpan.FromSeconds(8)), ""); }
            catch (Exception e) { return (null, $"{(e.InnerException ?? e).GetType().Name} 0x{(e.InnerException ?? e).HResult:X8}"); }
        }
        var (start, off) = await Index("newest pdf", false);
        var service = "it was on";
        if (start is null)
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return (true, $"skipped, the index is off here ({off}); {whole}");
            var on = await Do(shell, new Step.Run("Set-Service WSearch -StartupType Manual; Start-Service WSearch; (Get-Service WSearch).Status"));
            service = $"started by the check: {Words.Short(on.Data ?? on.Fact, 160)}";
        }

        var mark = "zwieback" + Random.Shared.Next(1000, 9999);
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name = Path.Combine(folder, $"{mark} CV 2026-03.txt"), inside = Path.Combine(folder, "notes of the check.txt");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(name, "made by a check of Cue");
        await File.WriteAllTextAsync(inside, $"The {mark}cake is for Ana.");
        try
        {
            clock.Restart();
            long named = 0, akin = 0, read = 0, ask = 0;
            var trouble = off;
            while (clock.ElapsedMilliseconds < 75_000 && (named == 0 || akin == 0 || read == 0))
            {
                bool Has(List<FileHit>? hits, string path) => hits?.Any(h => h.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) == true;
                var at = clock.ElapsedMilliseconds;
                var (hits, wrong) = await Index($"{mark} from today", false);
                ask = clock.ElapsedMilliseconds - at;
                if (wrong.Length > 0) trouble = wrong;
                if (named == 0 && Has(hits, name)) named = clock.ElapsedMilliseconds;
                // Under another name, and with the month only in the name.
                if (akin == 0 && Has((await Index($"{mark} resume from march 2026", false)).Hits, name)) akin = clock.ElapsedMilliseconds;
                if (read == 0 && Has((await Index(mark + "cake", true)).Hits, inside)) read = clock.ElapsedMilliseconds;
                await Task.Delay(500);
            }
            var note = $"{service}; a new file by name after {named} ms, by another name and the month after {akin} ms, by its text after {read} ms, one question {ask} ms; {whole}";
            return named == 0 && trouble.Length > 0 ? (true, $"skipped, no index to be had ({trouble}); {note}") : (named > 0 && akin > 0 && read > 0, note);
        }
        finally { File.Delete(name); File.Delete(inside); }
    }

    public static async Task<(bool Ok, string Note)> RunWorksAndStops(string outDir)
    {
        using var shell = NewShell(outDir);
        var clock = Stopwatch.StartNew();
        var hello = await Do(shell, new Step.Run("Write-Output \"héllo 'wörld' ✓ $(1+1)\""));
        var first = clock.ElapsedMilliseconds;
        if (!hello.Ok || hello.Data != "héllo 'wörld' ✓ 2") return (false, $"output came back as \"{hello.Data}\"");
        var bad = await Do(shell, new Step.Run("Get-Item C:\\no\\such\\file"));
        if (bad.Ok || bad.Data?.Contains("Errors:") != true) return (false, $"an error was not reported: {bad.Fact} {bad.Data}");
        var asks = await Do(shell, new Step.Run("Read-Host 'name'; 'after'"));
        var much = await Do(shell, new Step.Run("1..20000 | ForEach-Object { \"line $_\" }"));
        if (much.Data is not { Length: <= 6000 } || !much.Data.EndsWith("line 20000", StringComparison.Ordinal)) return (false, $"long output has {much.Data?.Length} characters");

        // A command that never ends, with a child of its own.
        const string slow = "$p = Start-Process ping -ArgumentList '-n 60 127.0.0.1' -PassThru -WindowStyle Hidden; \"child $($p.Id)\"; Start-Sleep 60";
        clock.Restart();
        var late = await CommandRun.DoAsync(slow, None, TimeSpan.FromSeconds(4));
        var limit = clock.ElapsedMilliseconds;
        var childId = int.TryParse(late.Data?.Split('\n')[0].Replace("child ", ""), out var id) ? id : 0;
        await Task.Delay(300);
        if (late.Ok || limit > 5500 || childId == 0 || Alive(childId)) return (false, $"the limit did not hold: {limit} ms, child {childId} alive {Alive(childId)}: {late.Data}");

        using var cancel = new CancellationTokenSource(2000);
        clock.Restart();
        try { await shell.DoAsync(new Step.Run("Start-Sleep 60"), ScreenState.None, cancel.Token); return (false, "a cancelled command went on"); }
        catch (OperationCanceledException) { }
        var after = clock.ElapsedMilliseconds - 2000;
        return (after < 500, $"first command {first} ms; Read-Host gave: {asks.Fact}; stopped at the limit with its child; cancelled within {after} ms");

        static bool Alive(int pid) { try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch (ArgumentException) { return false; } }
    }

    public static async Task<(bool Ok, string Note)> ClipboardRoundTrip(string outDir)
    {
        using var shell = NewShell(outDir);
        var clock = Stopwatch.StartNew();
        var before = await Do(shell, new Step.Clipboard());
        var first = clock.ElapsedMilliseconds;
        var text = "Cue ✓ line one\nline two\t\"quoted\" 🙂";
        var copy = await Do(shell, new Step.Copy(text));
        var read = await Do(shell, new Step.Clipboard());
        if (before is { Ok: true, Data: { } old } && !old.StartsWith("Copied files:", StringComparison.Ordinal)) await Do(shell, new Step.Copy(old));
        return (copy.Ok && read.Data == text, $"first look: {before.Fact} in {first} ms; {copy.Fact}; {read.Fact}{(read.Data == text ? "" : $", but got \"{read.Data}\"")}");
    }

    public static async Task<(bool Ok, string Note)> WeatherForBoston(string outDir)
    {
        using var shell = NewShell(outDir);
        var nowhere = await Do(shell, new Step.Weather(""));
        if (nowhere.Ok || nowhere.Data?.Contains("Ask the owner") != true) return (false, "without a place it did not say to ask");
        var clock = Stopwatch.StartNew();
        var r = await Do(shell, new Step.Weather("Boston tomorrow"));
        var took = clock.ElapsedMilliseconds;
        if (!r.Ok) return (r.Fact.Contains("too many requests") && took < 5000, $"skipped: {r.Fact}");
        clock.Restart();
        var again = await Do(shell, new Step.Weather("Boston"));
        await File.WriteAllTextAsync(Path.Combine(outDir, "pc-weather.txt"), r.Data);
        return (r.Data!.Contains("Boston, Massachusetts") && r.Data.Contains("Tomorrow") && again.Data == r.Data && clock.ElapsedMilliseconds < 100, $"{took} ms, again {clock.ElapsedMilliseconds} ms: {r.Data.Split('\n')[0]}");
    }

    public static async Task<(bool Ok, string Note)> DarkModeFlipsAndFlipsBack(string outDir)
    {
        using var shell = NewShell(outDir);
        const string themes = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        object? apps = Registry.GetValue(themes, "AppsUseLightTheme", null), system = Registry.GetValue(themes, "SystemUsesLightTheme", null);
        var dark = Machine.IsDark();
        try
        {
            var there = await Do(shell, new Step.System(dark ? "lightmode" : "darkmode"));
            var flipped = Machine.IsDark() != dark;
            var twice = await Do(shell, new Step.System(dark ? "lightmode" : "darkmode"));
            var back = await Do(shell, new Step.System(dark ? "darkmode" : "lightmode"));
            return (there.Ok && back.Ok && flipped && Machine.IsDark() == dark && twice.Fact.Contains("already"), $"{there.Fact}; {twice.Fact}; {back.Fact}");
        }
        finally
        {
            if (apps is int a) Registry.SetValue(themes, "AppsUseLightTheme", a, RegistryValueKind.DWord);
            if (system is int s) Registry.SetValue(themes, "SystemUsesLightTheme", s, RegistryValueKind.DWord);
        }
    }

    public static async Task<(bool Ok, string Note)> OpensASettingsPageAndAWebPage(string outDir)
    {
        using var shell = NewShell(outDir);
        await Names(shell);
        var before = Desk.All().ToHashSet();
        try
        {
            var notes = new List<string>();
            var wrong = new List<string>();
            var clock = Stopwatch.StartNew();
            async Task<long> Timed(string what, Step step)
            {
                clock.Restart();
                var r = await Do(shell, step);
                var took = clock.ElapsedMilliseconds;
                notes.Add($"{r.Fact} in {took} ms, in front: {Describe(Front())}");
                if (!r.Ok) wrong.Add(what);
                return took;
            }
            await Timed("the settings page", new Step.Open("settings:display"));
            var settings = Front();
            if (await Timed("another settings page", new Step.Open("bluetooth settings")) > 1500) wrong.Add("a second settings page was slow");
            var browser = PcNative.HandlerOf("https");
            await Timed("the first page", new Step.Go("example.com"));
            if (browser.Length > 0 && Desk.ExeOf(Front()) != browser) wrong.Add("the browser is not in front after the first page");
            await Task.Delay(1500);
            // A new tab in a browser that runs: in front already, and behind another window.
            if (await Timed("a page in the browser in front", new Step.Go("example.org")) > 1500) wrong.Add("a new tab in the browser in front was slow");
            await Task.Delay(1000);
            if (settings != 0 && PcNative.IsWindow(settings)) await Desk.RaiseAsync(settings, None);
            if (await Timed("a page in the browser behind", new Step.Go("www.iana.org")) > 1500) wrong.Add("a new tab in the browser behind was slow");
            await Task.Delay(500);
            if (browser.Length > 0 && Desk.ExeOf(Front()) != browser) wrong.Add("the browser is not in front at the end");
            // "My browser": the shell says which program that is, and the list of windows which one is its window.
            if (browser.Length > 0 && ((IKnowsBrowser)shell).Browser != browser) wrong.Add("the shell names another browser");
            if (browser.Length > 0 && !Cue.App.Screen.AppWindow.List(null).Any(w => w.Exe == browser && !w.WebApp)) wrong.Add("the list of windows does not show the browser");
            return (wrong.Count == 0, (wrong.Count > 0 ? "WRONG: " + string.Join("; ", wrong) + ". " : "") + $"browser {browser}; " + string.Join("; ", notes));
        }
        finally { foreach (var w in Desk.All().Where(w => !before.Contains(w))) await Close(w); }
    }

    public static async Task<(bool Ok, string Note)> SoundScreenAndMediaAnswerPlainly(string outDir)
    {
        using var shell = NewShell(outDir);
        var notes = new List<string>();
        // Up and down again; without a sound card this has to be a plain miss.
        var up = await Do(shell, new Step.Volume(2, VolumeMove.Down));
        notes.Add(up.Fact);
        if (up.Ok) notes.Add((await Do(shell, new Step.Volume(2, VolumeMove.Up))).Fact);
        var clock = Stopwatch.StartNew();
        // Playing music is left alone: "play" while something plays does nothing, and with no app it is only a key press.
        var media = await Do(shell, new Step.Media(MediaKey.Play));
        notes.Add($"{media.Fact} in {clock.ElapsedMilliseconds} ms");
        var shot = await Do(shell, new Step.System("screenshot"));
        var saved = shot.Data is { } p && File.Exists(p) && new FileInfo(p).Length > 1000;
        if (saved) { File.Copy(shot.Data!, Path.Combine(outDir, "pc-screenshot.png"), true); File.Delete(shot.Data!); }
        notes.Add(shot.Fact);
        // Sleeping would end the checks, so only which way it would go.
        notes.Add($"sleeps {(Machine.SleepsTheOldWay() ? "the classic way" : "by switching the screen off")}");
        var unknown = await Do(shell, new Step.System("self destruct"));
        return ((up.Ok || up.Fact.Contains("speakers")) && media.Ok && saved && !unknown.Ok, string.Join("; ", notes));
    }

    /// <summary>Only what asks. No radio, no output and no power is touched: that would disturb whoever sits at this PC.</summary>
    public static async Task<(bool Ok, string Note)> SwitchesAreReadAndNothingIsSwitched(string outDir)
    {
        using var shell = NewShell(outDir);
        var clock = Stopwatch.StartNew();
        var battery = await Do(shell, new Step.System("battery"));
        var outputs = await Do(shell, new Step.System("output"));
        var nothing = await Do(shell, new Step.System("output Flibbertigibbet"));
        // A PC without these radios says so in a sentence.
        var wifi = await Do(shell, new Step.System("wifi"));
        var bluetooth = await Do(shell, new Step.System("bluetooth"));
        var fast = clock.ElapsedMilliseconds;
        var light = await Do(shell, new Step.System("nightlight"));
        var closed = false;
        for (var i = 0; i < 40 && !(closed = !light.Ok || Launcher.SettingsWindow() == 0); i++) await Task.Delay(50);
        if (!light.Ok && Launcher.SettingsWindow() is not 0 and var left) PcNative.PostMessageW(left, PcNative.WM_CLOSE, 0, 0);
        var ok = battery.Ok && (outputs.Ok || outputs.Fact.Contains("sound")) && !nothing.Ok && OutputSwitch.Knows() && shell.CallOff() is null && closed && fast < 20_000
            && new[] { wifi, bluetooth }.All(r => r.Ok || r.Fact.Contains("shows no") || r.Fact.Contains("Windows did not")) && (light.Ok || light.Fact.Contains("could not see"));
        return (ok, $"{battery.Fact}; {outputs.Data ?? outputs.Fact}; {nothing.Fact}; {wifi.Fact}; {bluetooth.Fact} in {fast} ms; {light.Fact}; hibernates: {Power.Hibernates()}");
    }

    public static async Task<(bool Ok, string Note)> UnknownThingsGetOnePlainSentence(string outDir)
    {
        using var shell = NewShell(outDir);
        await Names(shell);
        var clock = Stopwatch.StartNew();
        var notes = new List<string>();
        foreach (var step in new Step[]
        {
            new Step.Open("Flibbertigibbet Studio"), new Step.Open(@"C:\no\such\file.pdf"), new Step.Go("not an address"), new Step.Focus(99), new Step.Close(99), new Step.Snap(99, Slot.Left), new Step.Minimize(99), new Step.Done(),
        })
        {
            var r = await Do(shell, step);
            notes.Add(r.Fact);
            if (r.Ok) return (false, $"{step.GetType().Name} claimed: {r.Fact}");
        }
        return (clock.ElapsedMilliseconds < 12_000, $"{clock.ElapsedMilliseconds} ms: {string.Join("; ", notes)}");
    }
}
