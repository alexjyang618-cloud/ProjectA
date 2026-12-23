using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Cue.App.Input;
using Cue.App.Pc;
using Cue.App.Screen;
using Cue.App.Start;
using Cue.App.Ui;
using Cue.Core;
using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.WindowsCheck;

/// <summary>The parts together: the published program starts and leaves, and whole requests run on the real desktop with a pretend Claude.</summary>
public static class AppChecks
{
    private static string Exe => Path.GetFullPath(Environment.GetEnvironmentVariable("CUE_EXE") ?? "out/Cue/Cue.exe");

    /// <summary>The published Cue.exe: first start, a second start, and "--quit".</summary>
    public static async Task<(bool Ok, string Note)> StartsAndLeaves(string outDir)
    {
        if (!File.Exists(Exe)) return (false, "there is no " + Exe);
        var data = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N"));
        Process Start(params string[] args)
        {
            var info = new ProcessStartInfo(Exe) { UseShellExecute = false };
            foreach (var a in args.Concat(["--data", data])) info.ArgumentList.Add(a);
            return Process.Start(info)!;
        }
        var clock = Stopwatch.StartNew();
        using var cue = Start();
        try
        {
            string Log()
            {
                var folder = Path.Combine(data, "local", "logs");
                if (!Directory.Exists(folder)) return "";
                return string.Concat(Directory.GetFiles(folder).Select(f => { using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); return s.ReadToEnd(); }));
            }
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
            File.WriteAllText(Path.Combine(from, "Cue.exe"), "two"); File.Delete(Path.Combine(from, "runtimes", "a.dll"));
            // The older Cue is still on its way out, or a virus scanner is looking.
            var held = File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
            _ = Task.Delay(1500).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);
            Place.Copy(from, to);
            var whole = File.ReadAllText(exe) == "two" && !File.Exists(Path.Combine(to, "runtimes", "a.dll")) && !Directory.Exists(to + ".old") && !Directory.Exists(to + ".new");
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
        await using var rig = new Rig(outDir, turn => turn == 1 ? ["open \"Notepad\"", "look"] : ["write", "Dear Ana,", "the lamps are on. Is 5 o'clock fine?", "end write", "say \"It is written.\"", "done"]);
        var clock = Stopwatch.StartNew();
        await rig.Conductor.SubmitAsync("put a line about the lamps into a new note").WaitAsync(TimeSpan.FromSeconds(40));
        var took = clock.ElapsedMilliseconds;
        await Task.Delay(300);
        Program.Shoot(Path.Combine(outDir, "app-notepad.png"));
        var seen = await rig.Eyes.LookAsync(true, default);
        var has = (seen.Text ?? "").Contains("the lamps are on. Is 5 o'clock fine?") && (seen.Text ?? "").Contains("Dear Ana,");
        return (has && rig.Voice.Contains("It is written."), $"{took} ms; front: {seen.App}; {(has ? "the text is there" : "text read back: " + (seen.Text ?? "none"))}; {rig.Turns} turns; said: {string.Join(" / ", rig.Voice)}\n{rig.LastPrompt}");
    }

    /// <summary>
    /// An answer that stops after opening Notepad gets another turn; the whole letter written once more replaces the first one, after
    /// its text was read; and "copy that" right after an answer puts the answer on the clipboard.
    /// </summary>
    public static async Task<(bool Ok, string Note)> ChangesAWordAndCopiesAnAnswer(string outDir)
    {
        const string letter = "Dear Professor Lane,\\nI would like to ask for an extension until {0}, because the library was closed for two weeks.";
        Rig? rig = null;
        var area = "1";
        string Letter(string day)
        {
            if (Regex.Match(rig!.LastPrompt, @"(?m)^(\d+) textarea") is { Success: true } m) area = m.Groups[1].Value;
            return $"type {area} \"{string.Format(System.Globalization.CultureInfo.InvariantCulture, letter, day)}\"";
        }
        var told = new List<string>();
        rig = new Rig(outDir, turn =>
        {
            if (Regex.Match(rig!.LastPrompt, "(?m)^what happened: (.*)$") is { Success: true } m) told.Add($"{turn}: {m.Groups[1].Value}");
            return turn switch { 1 => ["open \"Notepad\""], 2 => [Letter("Friday"), "done"], 3 or 4 => [Letter("Monday"), "done"], _ => ["say \"It asks for more time.\"", "done"] };
        });
        await using var end = rig;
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
            await using var rig = new Rig(outDir, _ => [$"run \"Remove-Item '{file}'\"", "done"]);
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
        await using var rig = new Rig(outDir, _ => ["say \"Claude was asked.\"", "done"]);
        // The very first start of all has to find the installed apps; every later one has the list on disk.
        var clock = Stopwatch.StartNew();
        while (rig.Apps.Count == 0 && clock.Elapsed.TotalSeconds < 15) await Task.Delay(50);
        clock.Restart();
        await rig.Conductor.SubmitAsync("open calculator").WaitAsync(TimeSpan.FromSeconds(30));
        var took = clock.ElapsedMilliseconds;
        await Task.Delay(1500);
        var seen = await rig.Eyes.LookAsync(false, default);
        Program.Shoot(Path.Combine(outDir, "app-calculator.png"));
        return (rig.Turns == 0 && (seen.App + seen.Title).Contains("Calc", StringComparison.OrdinalIgnoreCase), $"{took} ms; {rig.Turns} turns; front: {seen.App}, {seen.Title}");
    }

    /// <summary>Everything real except the keys, the microphone, the voice and Claude.</summary>
    private sealed class Rig : IAsyncDisposable, IBrain, IVoiceOut
    {
        private readonly Func<int, string[]> answers;
        private readonly HashSet<int> before = [.. Process.GetProcesses().Select(p => p.Id)];
        private readonly string folder = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N"));
        private readonly Shell shell;
        private int turns;

        public IReadOnlyList<string> Apps => shell.Apps;
        public Shell Shell => shell;
        public Eyes Eyes { get; }
        public Stage Stage { get; }
        public Conductor Conductor { get; }
        public List<string> Voice { get; } = [];
        public string LastPrompt { get; private set; } = "";
        public int Turns => Volatile.Read(ref turns);

        public Rig(string outDir, Func<int, string[]> answers)
        {
            this.answers = answers;
            Cue.App.Ui.Stage.HideFromCapture = false;
            var settings = new Settings { Onboarded = true };
            var folders = new DataFolders(Path.Combine(folder, "roaming"), Path.Combine(folder, "local"));
            Eyes = new Eyes(settings);
            shell = new Shell(() => settings, folders);
            Stage = new Stage(UiThread.Value, () => settings);
            Conductor = new Conductor(new NoKeys(), new NoEars(), Eyes, new Hands(Eyes), shell, this, new Prompt(), new StepReader(), new Safety(), new Quick(), null, this, Stage, Stage,
                new SystemClock(), () => settings, folders);
        }

        private static readonly Lazy<Dispatcher> UiThread = new(() =>
        {
            Dispatcher? made = null;
            using var ready = new ManualResetEventSlim();
            var t = new Thread(() =>
            {
                made = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(made));
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true, Name = "app checks ui" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); ready.Wait();
            return made!;
        });

        public async ValueTask DisposeAsync()
        {
            Conductor.Dispose(); Stage.Dispose(); shell.Dispose(); Eyes.Dispose();
            foreach (var p in Process.GetProcesses().Where(p => !before.Contains(p.Id) && p.ProcessName is "notepad" or "Notepad" or "CalculatorApp" or "calc" or "win32calc")) try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await Task.Delay(300);
            try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        void IVoiceOut.Say(string text) { lock (Voice) Voice.Add(text); }
        void IVoiceOut.Stop() { }

        IBrainTalk IBrain.Begin(Tier tier) => new Talk(this, tier);
        void IBrain.Warm(Tier tier) { }
        BrainHealth IBrain.Health => new(BrainState.Ready);
        event Action<BrainHealth>? IBrain.HealthChanged { add { } remove { } }
        event Action<TurnUsage>? IBrain.Used { add { } remove { } }

        private sealed class Talk(Rig rig, Tier tier) : IBrainTalk
        {
            public Tier Tier => tier;
            public TurnUsage? LastUsage => null;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
            public async IAsyncEnumerable<string> SendAsync(BrainTurn turn, [EnumeratorCancellation] CancellationToken ct)
            {
                rig.LastPrompt = turn.Text;
                foreach (var line in rig.answers(Interlocked.Increment(ref rig.turns))) { await Task.Delay(40, ct); yield return line; }
            }
        }

        private sealed class Quick : ITierPolicy
        {
            public Tier Start(string request, ScreenState screen) => Tier.Quick;
            public Tier? Escalate(Tier from) => null;
        }

        private sealed class NoKeys : IKeys
        {
            public event Action? TalkDown { add { } remove { } }
            public event Action? TalkUp { add { } remove { } }
            public event Action? TalkTapped { add { } remove { } }
            public event Action? TalkAborted { add { } remove { } }
            public event Action? TypeBox { add { } remove { } }
            public event Action? Escape { add { } remove { } }
            public event Action? TookOver { add { } remove { } }
            public bool Acting { get; set; }
        }

        private sealed class NoEars : IEars
        {
            public bool Ready => false;
            public string? Problem => null;
            public void Start(bool handsFree) { }
            public Task<string> StopAsync() => Task.FromResult("");
            public void Cancel() { }
            public event Action<string>? Partial { add { } remove { } }
            public event Action<double>? Level { add { } remove { } }
            public event Action<string>? Finished { add { } remove { } }
        }
    }
}
