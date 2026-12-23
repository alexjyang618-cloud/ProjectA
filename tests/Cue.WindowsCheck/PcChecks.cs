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
        var ok = first.Apps.Any(a => a.Contains("Notepad", StringComparison.OrdinalIgnoreCase)) && first.Apps.Contains("File Explorer") && cached == first.Apps.Count;
        return (ok, $"{first.Apps.Count} names in {scan} ms, {cached} from the cache in {load} ms; first: {string.Join(", ", first.Apps.Take(8))}");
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
            return (r.Ok && named && Desk.InFront(w), $"noticed after {seen} ms; {r.Fact}; window {(w != 0 ? PcNative.Title(w) : "not there")}");
        }
        finally { File.Delete(link); await Close(w); }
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

    /// <summary>Not a failure when the index is off (it is on servers); the note tells which way files are found on this machine.</summary>
    public static async Task<(bool Ok, string Note)> SearchIndexAnswers(string outDir)
    {
        var lines = new List<string>();
        var sink = Log.Sink;
        Log.Sink = l => { lock (lines) lines.Add(l); sink?.Invoke(l); };
        try
        {
            using var shell = NewShell(outDir);
            var clock = Stopwatch.StartNew();
            var r = await Do(shell, new Step.Find("newest document"));
            string[] trouble; lock (lines) trouble = lines.Where(l => l.Contains("find.index")).ToArray();
            await File.WriteAllTextAsync(Path.Combine(outDir, "pc-find.txt"), $"{r.Fact}\n{r.Data}\n\n{string.Join('\n', trouble)}");
            return (true, trouble.Length == 0 ? $"the index answered; {r.Fact} in {clock.ElapsedMilliseconds} ms" : "skipped, only the folder walk works here: " + trouble[0]);
        }
        finally { Log.Sink = sink; }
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
        var before = await Do(shell, new Step.Clipboard());
        var text = "Cue ✓ line one\nline two\t\"quoted\" 🙂";
        var copy = await Do(shell, new Step.Copy(text));
        var read = await Do(shell, new Step.Clipboard());
        if (before is { Ok: true, Data: { } old } && !old.StartsWith("Copied files:", StringComparison.Ordinal)) await Do(shell, new Step.Copy(old));
        return (copy.Ok && read.Data == text, $"{copy.Fact}; {read.Fact}{(read.Data == text ? "" : $", but got \"{read.Data}\"")}");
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
            var clock = Stopwatch.StartNew();
            var page = await Do(shell, new Step.Open("settings:display"));
            long first = clock.ElapsedMilliseconds; var inFront = Desk.ExeOf(Front());
            clock.Restart();
            var web = await Do(shell, new Step.Go("example.com"));
            var second = clock.ElapsedMilliseconds;
            await Task.Delay(500);
            var browser = PcNative.HandlerOf("https");
            // Servers have no Settings window for some accounts, so only the answer and the time count there.
            return (page.Ok && web.Ok && (browser.Length == 0 || Desk.ExeOf(Front()) == browser), $"{page.Fact} in {first} ms (in front: {inFront}); {web.Fact} in {second} ms with {browser} (in front: {Desk.ExeOf(Front())})");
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
        var unknown = await Do(shell, new Step.System("self destruct"));
        return ((up.Ok || up.Fact.Contains("speakers")) && media.Ok && saved && !unknown.Ok, string.Join("; ", notes));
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
