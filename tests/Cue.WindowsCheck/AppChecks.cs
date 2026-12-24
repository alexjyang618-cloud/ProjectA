using System.Diagnostics;
using System.Text.RegularExpressions;
using Cue.App.Start;
using Cue.App.Ui;
using Cue.App.Voice;
using Cue.Core;

namespace Cue.WindowsCheck;

/// <summary>The parts together: the published program starts and leaves, and whole requests run on the real desktop with a pretend Claude.</summary>
public static class AppChecks
{
    private static string Exe => Path.GetFullPath(Environment.GetEnvironmentVariable("CUE_EXE") ?? "out/Cue/Cue.exe");

    /// <summary>The published Cue with its files in this folder.</summary>
    private static Process Start(string data, params string[] args)
    {
        var info = new ProcessStartInfo(Exe) { UseShellExecute = false };
        foreach (var a in args.Concat(["--data", data])) info.ArgumentList.Add(a);
        return Process.Start(info)!;
    }

    /// <summary>What that Cue wrote into its log so far.</summary>
    private static string LogOf(string data)
    {
        var folder = Path.Combine(data, "local", "logs");
        if (!Directory.Exists(folder)) return "";
        return string.Concat(Directory.GetFiles(folder).Select(f => { using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); return s.ReadToEnd(); }));
    }

    /// <summary>The published Cue.exe: first start, a second start, and "--quit".</summary>
    public static async Task<(bool Ok, string Note)> StartsAndLeaves(string outDir)
    {
        if (!File.Exists(Exe)) return (false, "there is no " + Exe);
        var data = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N"));
        Process Start(params string[] args) => AppChecks.Start(data, args);
        string Log() => LogOf(data);
        var clock = Stopwatch.StartNew();
        using var cue = Start();
        try
        {
            while (!Log().Contains("all parts are up") && clock.Elapsed.TotalSeconds < 40 && !cue.HasExited) await Task.Delay(100);
            var up = clock.ElapsedMilliseconds;
            if (cue.HasExited) return (false, $"it ended by itself with {cue.ExitCode}\n{Log()}");
            await Task.Delay(5000);
            Program.Shoot(Path.Combine(outDir, "app-first-start.png"));
            using (var second = Start()) if (!second.WaitForExit(10_000)) { second.Kill(); return (false, "the second start did not end"); }
            cue.Refresh();
            var memory = cue.WorkingSet64 / 1_000_000;
            await Task.Delay(1000);
            if (cue.HasExited) return (false, $"it ended by itself with {cue.ExitCode}\n{Log()}");
            clock.Restart();
            using (var quit = Start("--quit")) if (!quit.WaitForExit(15_000) || quit.ExitCode != 0) return (false, "--quit did not end it\n" + Log());
            var left = clock.ElapsedMilliseconds;
            var log = Log();
            File.WriteAllText(Path.Combine(outDir, "app-log.txt"), log);
            // A crash of one window is caught and logged, and must not go unseen here.
            var bad = log.Split('\n').Where(l => l.Contains(" window: ") || l.Contains(" crash: ") || l.Contains(" start: ") && l.Contains("0x") || l.Contains(" close: ")).ToList();
            return (cue.HasExited && bad.Count == 0 && log.Contains("closed"), $"up after {up} ms, {memory} MB, left in {left} ms{string.Concat(bad.Select(b => "\n" + b))}");
        }
        finally
        {
            if (!cue.HasExited) cue.Kill(true);
            try { Directory.Delete(data, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---- the typing box of a Cue that has just started -------------------------------------------------------------

    private const string Below = "Things to do";

    /// <summary>
    /// The published Cue, started fresh, and the type key is the very first thing that is asked of it: once soon after a start by
    /// hand, while "Cue is ready" is still up, and once after a quiet start, as with Windows. The words are typed at once, without
    /// waiting for the box. Every letter has to be in the box and none in the app below, and the box keeps the keyboard, also
    /// while "Cue is ready" leaves. Then the same again in the same Cue, which finds what was typed before. And a window that
    /// comes to the front by itself in the middle of the words gets none of them: the box takes the keyboard back.
    /// </summary>
    [Limit(300)]
    public static async Task<(bool Ok, string Note)> TheFirstBoxKeepsEveryKey(string outDir)
    {
        if (!File.Exists(Exe)) return (false, "there is no " + Exe);
        var all = new List<(bool Ok, string Note)>();
        foreach (var quiet in new[] { false, true })
        {
            var (ok, note) = await ScreenInputChecks.WithNotepad(outDir, Below, (notepad, _) => AFreshCue(outDir, notepad, quiet));
            all.Add((ok, $"{(quiet ? "started quietly, as with Windows" : "started by hand")}: {note}"));
        }
        return (all.All(a => a.Ok), string.Join("\n", all.Select(a => a.Note)));
    }

    private static async Task<(bool Ok, string Note)> AFreshCue(string outDir, nint notepad, bool quiet)
    {
        var data = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N"));
        new Settings { Onboarded = true }.Save(Path.Combine(data, "roaming"));
        var name = quiet ? "quiet" : "by-hand";
        using var cue = Start(data, quiet ? [Autostart.Switch] : []);
        try
        {
            var clock = Stopwatch.StartNew();
            while (!LogOf(data).Contains("all parts are up") && clock.Elapsed.TotalSeconds < 60 && !cue.HasExited) await Task.Delay(100);
            if (cue.HasExited) return (false, $"it ended by itself with {cue.ExitCode}\n{LogOf(data)}");
            if (!LogOf(data).Contains("all parts are up")) return (false, "it did not come up\n" + LogOf(data));
            // The time an owner needs from the click on Cue to the keys. After a start with Windows it is always more.
            await Task.Delay(quiet ? 4000 : 1500);
            if (!await ScreenInputChecks.Front(notepad)) return (false, "Notepad did not stay in front");
            var first = await TypeAtOnce(cue.Id, notepad, "", "add a line about the lamps");
            Program.Shoot(Path.Combine(outDir, $"app-first-box-{name}.png"));
            // "Cue is ready" has had its time by then and leaves, while the owner is still at the words.
            var stays = quiet ? first : await TypeAtOnce(cue.Id, notepad, first.InBox, " in the hall", waitMs: 11_000);
            var back = await PutAway(notepad);
            // Esc keeps the words for the next time.
            var second = await TypeAtOnce(cue.Id, notepad, stays.InBox, " and one about the garden");
            back &= await PutAway(notepad);
            var third = await TypeAtOnce(cue.Id, notepad, second.InBox, " while a window comes up", comesUp: true);
            back &= await PutAway(notepad);
            var log = LogOf(data).Split('\n').Where(l => l.Contains(" stage: ", StringComparison.Ordinal)).Select(l => "\n    " + l.Trim()).ToList();
            // Once, for the window that came up, and never for the box's own coming and going.
            var tookBack = log.Count(l => l.Contains("the box has it back", StringComparison.Ordinal));
            var ok = first.Ok && stays.Ok && second.Ok && third.Ok && back && tookBack == 1;
            return (ok, $"the first time {first.Note}{(quiet ? "" : $"; ten seconds later {stays.Note}")}; the second time {second.Note}; with a window that comes up by itself {third.Note}"
                + $"{(tookBack == 1 ? "" : $"; THE LOG HAS THE BOX TAKE THE KEYBOARD BACK {tookBack} TIMES")}{(back ? "" : "; AFTER ESC NOTEPAD WAS NOT IN FRONT AGAIN")}{(ok ? "" : string.Concat(log))}");
        }
        finally
        {
            try { using var quit = Start(data, "--quit"); quit.WaitForExit(15_000); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (!cue.HasExited) cue.Kill(true);
            try { File.WriteAllText(Path.Combine(outDir, $"app-first-box-{name}.txt"), LogOf(data)); } catch (IOException) { }
            try { Directory.Delete(data, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed record Typed(bool Ok, string Note, string InBox);

    /// <summary>The type key and, without a pause, the words. Who had the keyboard all the while, and where the letters are afterwards.</summary>
    /// <param name="had">What the box holds already, or brings back from the last time.</param>
    /// <param name="waitMs">The box is open: only this pause, and then more words.</param>
    /// <param name="comesUp">In the middle of the words the app below comes to the front by itself, as a program does that has just finished loading.</param>
    private static async Task<Typed> TypeAtOnce(int cue, nint notepad, string had, string words, int waitMs = 0, bool comesUp = false)
    {
        IReadOnlyList<(double Ms, nint Hwnd, uint Pid, string Who)> seen;
        var came = true;
        using (var fronts = new Fronts())
        {
            if (waitMs > 0) await Task.Delay(waitMs); else await Rig.PressAsync(30, Rig.Ctrl, Rig.Alt, Rig.Space);
            if (comesUp)
            {
                await Rig.TypeAsync(words[..(words.Length / 2)]);
                came = ComesUp(notepad);
                // Longer than Cue needs to notice, shorter than a slow typist's pause between two letters.
                await Task.Delay(150);
                await Rig.TypeAsync(words[(words.Length / 2)..]);
            }
            else await Rig.TypeAsync(words);
            await Task.Delay(400);
            seen = fronts.Seen;
        }
        var mine = seen.FirstOrDefault(s => s.Pid == cue);
        var got = mine.Hwnd != 0;
        // From the moment the box has the keyboard, nobody else may have it. A window that came up by itself had it for a moment, and no longer.
        // (Too short a moment to be sure of seeing it here: Cue's log says that it happened.)
        var kept = got && (comesUp ? seen[^1].Pid == cue : seen.SkipWhile(s => s.Pid != cue).All(s => s.Pid == cue));
        var inBox = got ? await Task.Run(() => ScreenInputChecks.TextOf(mine.Hwnd)) : "";
        var under = await Task.Run(() => ScreenInputChecks.TextOf(notepad));
        var (whole, clean) = (inBox == had + words, under == Below);
        if (got && kept && whole && clean && came)
            return new(true, waitMs > 0 ? $"the box still had the keyboard, with all {words.Length} letters" : $"the box had the keyboard after {mine.Ms:0} ms and {(comesUp ? "took it back" : "kept it")}, with all {words.Length} letters", inBox);
        var note = (got ? kept ? $"the box had the keyboard after {mine.Ms:0} ms" : comesUp ? "THE BOX DID NOT TAKE THE KEYBOARD BACK" : "THE BOX LOST THE KEYBOARD" : "THE BOX NEVER HAD THE KEYBOARD")
            + $"{(came ? "" : ", NOTEPAD COULD NOT COME TO THE FRONT")}; in the box: [{inBox}]{(whole ? "" : $" AND NOT [{had + words}]")}; {(clean ? "nothing went to the app below" : $"THE APP BELOW HAS [{under.ReplaceLineEndings(" / ")}]")}"
            + $"; in front were: {string.Join(", ", seen.Select(s => $"{s.Ms:0} ms {s.Who}"))}";
        return new(false, note, got && !inBox.StartsWith('<') ? inBox : had);
    }

    /// <summary>A window comes to the front the way a program brings its own there: once, with no click and no key of the owner's.</summary>
    private static bool ComesUp(nint hwnd)
    {
        var theirs = UiNative.GetWindowThreadProcessId(UiNative.GetForegroundWindow(), out _);
        var me = UiNative.GetCurrentThreadId();
        var joined = theirs != 0 && theirs != me && UiNative.AttachThreadInput(me, theirs, true);
        try { return UiNative.SetForegroundWindow(hwnd); }
        finally { if (joined) UiNative.AttachThreadInput(me, theirs, false); }
    }

    /// <summary>Esc puts the box away, and the app below has the keyboard again.</summary>
    private static async Task<bool> PutAway(nint notepad)
    {
        await Rig.PressAsync(30, 0x1B);
        var back = await Rig.UntilAsync(() => Win32.GetForegroundWindow() == notepad, 3);
        if (!back) await ScreenInputChecks.Front(notepad);
        // The overlay is gone from the screen a moment later.
        await Task.Delay(700);
        return back;
    }

    /// <summary>Which window has the keyboard, looked at every millisecond: each change with its time and the program it belongs to.</summary>
    private sealed class Fronts : IDisposable
    {
        private readonly List<(double Ms, nint Hwnd, uint Pid, string Who)> seen = [];
        private readonly long from = Stopwatch.GetTimestamp();
        private readonly Thread thread;
        private volatile bool over;

        public Fronts()
        {
            thread = new Thread(() =>
            {
                for (nint last = -1; !over; Thread.Sleep(1))
                {
                    var now = Win32.GetForegroundWindow();
                    if (now == last) continue;
                    last = now;
                    var change = (Stopwatch.GetElapsedTime(from).TotalMilliseconds, now, Win32.Pid(now), UiNative.Who(now));
                    lock (seen) seen.Add(change);
                }
            }) { IsBackground = true, Name = "front watch", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public IReadOnlyList<(double Ms, nint Hwnd, uint Pid, string Who)> Seen { get { lock (seen) return [.. seen]; } }

        public void Dispose() { over = true; thread.Join(1000); }
    }

    /// <summary>A Cue that was unzipped into Downloads finds a home: copied whole, replaced whole, and in the Start menu.</summary>
    public static Task<(bool Ok, string Note)> FindsAHome(string outDir)
    {
        var root = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N"));
        string from = Path.Combine(root, "unzipped"), to = Path.Combine(root, "Programs", "Cue"), link = Path.Combine(root, "Cue.lnk");
        try
        {
            Directory.CreateDirectory(Path.Combine(from, "runtimes"));
            File.WriteAllText(Path.Combine(from, "Cue.exe"), "one"); File.WriteAllText(Path.Combine(from, "runtimes", "a.dll"), "a");
            // As a browser leaves it.
            File.WriteAllText(Path.Combine(from, "Cue.exe:Zone.Identifier"), "[ZoneTransfer]\r\nZoneId=3\r\n");
            Place.Copy(from, to);
            var exe = Path.Combine(to, "Cue.exe");
            static bool Marked(string file) { try { return File.ReadAllText(file + ":Zone.Identifier").Length > 0; } catch (IOException) { return false; } }
            var kept = Marked(Path.Combine(from, "Cue.exe")) && Marked(exe);
            File.WriteAllText(Path.Combine(to, "unins000.exe"), "of the installer");
            File.WriteAllText(Path.Combine(from, "Cue.exe"), "two"); File.Delete(Path.Combine(from, "runtimes", "a.dll"));
            // The older Cue is still on its way out, or a virus scanner is looking.
            var held = File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
            _ = Task.Delay(1500).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);
            Place.Copy(from, to);
            var whole = File.ReadAllText(exe) == "two" && File.Exists(Path.Combine(to, "unins000.exe")) && !File.Exists(Path.Combine(to, "runtimes", "a.dll")) && !Directory.Exists(to + ".old") && !Directory.Exists(to + ".new");
            Place.Link(link, exe);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            string target = shell.CreateShortcut(link).TargetPath;
            var passing = Place.Passing(from) && Place.Passing(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Cue-win-x64")) && !Place.Passing(@"C:\Users\sam\Apps\Cue") && !Place.Passing(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads2"));
            return Task.FromResult((whole && kept && passing && Path.GetFileName(target) == "Cue.exe", $"copied and replaced, also while a file was held: {whole}; the copy keeps the note that it came from the internet: {kept}; passing places known: {passing}; the shortcut points to {Path.GetFileName(target)}"));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    /// <summary>"Open Notepad and write ...": two turns with the screen in between, and the text is really there.</summary>
    public static async Task<(bool Ok, string Note)> WritesInNotepad(string outDir)
    {
        await using var rig = await Rig.StartAsync((turn, _) => turn == 1 ? ["open \"Notepad\"", "look"] : ["write", "Dear Ana,", "the lamps are on. Is 5 o'clock fine?", "end write", "say \"It is written.\"", "done"]);
        var clock = Stopwatch.StartNew();
        await rig.Conductor.SubmitAsync("put a line about the lamps into a new note").WaitAsync(TimeSpan.FromSeconds(40));
        var took = clock.ElapsedMilliseconds;
        await Task.Delay(300);
        Program.Shoot(Path.Combine(outDir, "app-notepad.png"));
        var seen = await rig.Eyes.LookAsync(true, default);
        var has = (seen.Text ?? "").Contains("the lamps are on. Is 5 o'clock fine?") && (seen.Text ?? "").Contains("Dear Ana,");
        return (has && rig.Said.Contains("It is written."), $"{took} ms; front: {seen.App}; {(has ? "the text is there" : "text read back: " + (seen.Text ?? "none"))}; {rig.Turns} turns; said: {string.Join(" / ", rig.Said)}{rig.Errors}\n{rig.LastPrompt}");
    }

    /// <summary>
    /// An answer that stops after opening Notepad gets another turn; the whole letter written once more replaces the first one, after
    /// its text was read; and "copy that" right after an answer puts the answer on the clipboard.
    /// </summary>
    public static async Task<(bool Ok, string Note)> ChangesAWordAndCopiesAnAnswer(string outDir)
    {
        const string letter = "Dear Professor Lane,\\nI would like to ask for an extension until {0}, because the library was closed for two weeks.";
        var area = "1";
        string Letter(string day, string prompt)
        {
            if (Regex.Match(prompt, @"(?m)^(\d+) textarea") is { Success: true } m) area = m.Groups[1].Value;
            return $"type {area} \"{string.Format(System.Globalization.CultureInfo.InvariantCulture, letter, day)}\"";
        }
        var told = new List<string>();
        await using var rig = await Rig.StartAsync((turn, prompt) =>
        {
            if (Regex.Match(prompt, "(?m)^what happened: (.*)$") is { Success: true } m) told.Add($"{turn}: {m.Groups[1].Value}");
            return turn switch { 1 => ["open \"Notepad\""], 2 => [Letter("Friday", prompt), "done"], 3 or 4 => [Letter("Monday", prompt), "done"], _ => ["say \"It asks for more time.\"", "done"] };
        });
        var limit = TimeSpan.FromSeconds(40);
        var clock = Stopwatch.StartNew();
        await rig.Conductor.SubmitAsync("write the letter to professor lane").WaitAsync(limit);
        var first = clock.ElapsedMilliseconds;
        await rig.Conductor.SubmitAsync("change friday to monday in it").WaitAsync(limit);
        var second = clock.ElapsedMilliseconds - first;
        await Task.Delay(300);
        Program.Shoot(Path.Combine(outDir, "app-letter.png"));
        var text = (await rig.Eyes.LookAsync(true, default)).Text ?? "";
        var turns = rig.Turns;
        await rig.Conductor.SubmitAsync("what is this letter about").WaitAsync(limit);
        await rig.Conductor.SubmitAsync("copy that").WaitAsync(limit);
        var copied = (await rig.Shell.DoAsync(new Step.Clipboard(), ScreenState.None, default)).Data ?? "";
        var once = Regex.Count(text, "Dear Professor Lane") == 1 && text.Contains("until Monday") && !text.Contains("Friday");
        return (turns == 4 && once && copied.Contains("It asks for more time."),
            $"written in {first} ms, changed in {second} ms, {turns} turns (4 wanted); {(once ? "one letter, until Monday" : "text: " + text.ReplaceLineEndings(" / "))}; clipboard: {copied}\n{string.Join("\n", told)}");
    }

    /// <summary>A command that deletes asks first, shows exactly what, and Esc leaves the file alone.</summary>
    public static async Task<(bool Ok, string Note)> AsksBeforeDeleting(string outDir)
    {
        var file = Path.Combine(Path.GetTempPath(), $"cue-keep-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "keep me");
        try
        {
            await using var rig = await Rig.StartAsync((_, _) => [$"run \"Remove-Item '{file}'\"", "done"]);
            var work = rig.Conductor.SubmitAsync("remove the temporary note");
            var clock = Stopwatch.StartNew();
            while (!rig.Stage.Asking && clock.Elapsed.TotalSeconds < 15 && !work.IsCompleted) await Task.Delay(30);
            await Task.Delay(700);
            Program.Shoot(Path.Combine(outDir, "app-question.png"));
            var asked = !work.IsCompleted;
            rig.Conductor.Cancel();
            await work.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(500);
            return (asked && File.Exists(file), $"{(asked ? "it asked" : "it did not ask")}; the file is {(File.Exists(file) ? "still there" : "gone")}");
        }
        finally { File.Delete(file); }
    }

    /// <summary>A plain command needs no Claude and is quick.</summary>
    public static async Task<(bool Ok, string Note)> PlainCommand(string outDir)
    {
        await using var rig = await Rig.StartAsync((_, _) => ["say \"Claude was asked.\"", "done"]);
        var clock = Stopwatch.StartNew();
        await rig.Conductor.SubmitAsync("open calculator").WaitAsync(TimeSpan.FromSeconds(30));
        var took = clock.ElapsedMilliseconds;
        await Task.Delay(1500);
        var seen = await rig.Eyes.LookAsync(false, default);
        Program.Shoot(Path.Combine(outDir, "app-calculator.png"));
        return (rig.Turns == 0 && (seen.App + seen.Title).Contains("Calc", StringComparison.OrdinalIgnoreCase), $"{took} ms; {rig.Turns} turns; front: {seen.App}, {seen.Title}");
    }
}
