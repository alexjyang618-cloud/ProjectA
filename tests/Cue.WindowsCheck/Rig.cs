using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Cue.App.Screen;
using Cue.App.Start;
using Cue.App.Ui;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Claude;
using Cue.Core.Scenes;
using Cue.Core.Session;
using Cue.Core.Tests.Claude;
using Cue.Core.Voice;
using Shell = Cue.App.Pc.Shell;

namespace Cue.WindowsCheck;

/// <summary>
/// The whole of Cue, made and joined by CueApp as the owner gets it. Pretended are only Claude's program (it speaks the same
/// stream as the real one, after half a second), the microphone's sound and the owner's fingers. It keeps its files in a folder
/// of its own and deletes it at the end.
/// </summary>
internal sealed class Rig : IAsyncDisposable
{
    public const ushort RightCtrl = 0xA3, Ctrl = 0xA2, Alt = 0xA4, Space = 0x20, Enter = 0x0D;
    /// <summary>The quick model's first word comes after about this long.</summary>
    private const int ThinkMs = 500;

    private readonly World world = new();
    private readonly PretendMic mic = new();
    private readonly Func<int, string, string[]> answers;
    private readonly HashSet<int> before = [.. Process.GetProcesses().Select(p => p.Id)];
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N"));
    private readonly Action<string>? sink = Log.Sink;
    private readonly ConcurrentQueue<(object What, long At)> stage = new();
    private readonly ConcurrentQueue<(string Words, long At)> began = new();
    private readonly ConcurrentQueue<string> prompts = new(), errors = new();
    private LogFile log = null!;
    private CueApp app = null!;
    private int turns;
    /// <summary>Set when Claude is the real one: how its processes are started. Nothing in this file answers for it then.</summary>
    private Func<LaunchSpec, IChild>? real;
    private Func<Settings, Settings>? first;

    private Rig(Func<int, string, string[]> answers)
    {
        this.answers = answers;
        world.Otherwise = AnswerAsync;
    }

    /// <param name="answers">Claude: the lines for turn 1, 2, ... of this Cue, which also gets what it was told.</param>
    /// <param name="hears">With speech recognition, which the voice checks have downloaded.</param>
    /// <param name="first">The owner's settings before the start, when they are not the ones a new Cue has.</param>
    public static async Task<Rig> StartAsync(Func<int, string, string[]> answers, bool hears = false, Func<Settings, Settings>? first = null)
    {
        var rig = new Rig(answers) { first = first };
        try { await rig.StartAsync(hears); return rig; }
        catch { await rig.DisposeAsync(); throw; }
    }

    /// <summary>The same Cue with the owner's own Claude. Only the microphone is pretended; settings, facts and scenes are still those of an empty folder.</summary>
    /// <param name="start">Starts a process of Claude, and may listen in.</param>
    public static async Task<Rig> StartLiveAsync(Func<LaunchSpec, IChild> start)
    {
        var rig = new Rig((_, _) => []) { real = start };
        try { await rig.StartAsync(false); return rig; }
        catch { await rig.DisposeAsync(); throw; }
    }

    private async Task StartAsync(bool hears)
    {
        var folders = new DataFolders(Path.Combine(folder, "roaming"), Path.Combine(folder, "local"));
        if (hears) folders = folders with { Models = Path.GetDirectoryName(VoiceChecks.Models.Value.HearingFolder)! };
        (first?.Invoke(new Settings { Onboarded = true }) ?? new Settings { Onboarded = true }).Save(folders.Roaming);
        Cue.App.Ui.Stage.HideFromCapture = false;
        log = new LogFile(folders.Logs);
        var own = Log.Sink;
        Log.Sink = line => { own?.Invoke(line); sink?.Invoke(line); if (line.Contains(" 0x", StringComparison.Ordinal)) errors.Enqueue(line[13..]); };
        var pretend = new Pretend((settings, where, rules, ledger) =>
        {
            Ledger = ledger;
            return new ClaudeBrain(settings, where, rules, ledger, real is null ? world.ForBrain() : new BrainWorld { Start = real }, new BrainTimes());
        }, mic);
        // The first start on a test machine, two slow cores that also hold the speech models, took 2 to 50 seconds; the ones after it less
        // than one. How fast Cue is has checks of its own, this only ends a start that hangs.
        app = await Ui.Value.InvokeAsync(() => new CueApp(Ui.Value, folders, log, true, pretend)).Task.WaitAsync(TimeSpan.FromSeconds(120));
        app.Stage.Wanted += what => stage.Enqueue((what, Stopwatch.GetTimestamp()));
        app.Conductor.Began += words => began.Enqueue((words, Stopwatch.GetTimestamp()));
        // The very first start of all has to find the installed apps, and the recogniser takes a few seconds to load.
        if (!await UntilAsync(() => app.Shell.Apps.Count > 0 && (!hears || app.Ears is { Ready: true, Starting: false }), 60)) throw new InvalidOperationException($"Cue did not get ready: {app.Shell.Apps.Count} apps, ears: {app.Ears.Problem}");
        // What a start leaves to do in the background is over a moment later.
        await Task.Delay(700);
    }

    public UsageLedger Ledger { get; private set; } = null!;
    public Conductor Conductor => app.Conductor;
    public Eyes Eyes => app.Eyes;
    public Shell Shell => app.Shell;
    public Stage Stage => app.Stage;
    public SceneStore Scenes => app.Scenes;

    /// <summary>"Pause" in the menu of the icon by the clock.</summary>
    public Task PauseAsync(bool on) => Ui.Value.InvokeAsync(() => app.Pause(on)).Task.WaitAsync(TimeSpan.FromSeconds(5));

    /// <summary>Between two pieces of a dozen letters. One is about as fast as the quick model writes; the stronger ones take several times as long.</summary>
    public int PieceMs { get; set; } = 1;

    /// <summary>Turns that Claude was asked for, without the notes about scenes.</summary>
    public int Turns => Volatile.Read(ref turns);
    public string LastPrompt => prompts.LastOrDefault() ?? "";
    /// <summary>What Cue answered, as it stood on the stage.</summary>
    public IReadOnlyList<string> Said => [.. Seen<Show>().Where(s => s.What is { Mode: Mode.Answer or Mode.Error, Line.Length: > 0 }).Select(s => s.What.Line).Distinct()];
    /// <summary>What was asked of the stage since then, with the time.</summary>
    public IReadOnlyList<(T What, long At)> Seen<T>(long since = 0) => [.. stage.Where(s => s.At >= since && s.What is T).Select(s => ((T)s.What, s.At))];
    /// <summary>The requests that started since then, in the words they started with.</summary>
    public IReadOnlyList<(string Words, long At)> Began(long since = 0) => [.. began.Where(b => b.At >= since)];
    /// <summary>The words that stood on the stage while the owner talked last. A single short word is mostly recognised only at the end.</summary>
    public string Heard => Seen<Show>().LastOrDefault(s => s.What is { Mode: Mode.Listening, Heard.Length: > 0 }).What?.Heard ?? "";
    /// <summary>For the note of a check: exceptions that Cue caught and wrote into its log.</summary>
    public string Errors => errors.IsEmpty ? "" : "; errors in the log: " + string.Join(" / ", errors.Distinct().Take(5));

    /// <summary>The number of a control in the newest list that Claude got, or 0.</summary>
    public int Number(string label) =>
        prompts.Reverse().Select(p => Regex.Match(p, $"(?m)^(\\d+) [a-z ]+? {Regex.Escape(label)}")).FirstOrDefault(m => m.Success) is { } m ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

    private async Task AnswerAsync(FakeClaude claude, string text)
    {
        // The note for a scene that was put away.
        if (text.StartsWith("Write the note the owner sees", StringComparison.Ordinal)) { await Task.Delay(ThinkMs); await claude.Say("You were checking the notes against the figures.\n", 1, 12); return; }
        prompts.Enqueue(text);
        var lines = answers(Interlocked.Increment(ref turns), text);
        await Task.Delay(ThinkMs);
        await claude.Say(string.Join('\n', lines) + "\n", PieceMs, 12);
    }

    // ---- the owner's fingers and voice -----------------------------------------------------------------------------

    /// <summary>Keys go down in this order and come up in reverse, as if they were pressed on the keyboard.</summary>
    public static async Task PressAsync(int holdMs, params ushort[] keys)
    {
        var down = new Stack<ushort>();
        try
        {
            foreach (var k in keys) { Fence.Keys(); Win32.Key(k, false, 0); down.Push(k); await Task.Delay(15); }
            await Task.Delay(holdMs);
        }
        // Also when the fence has stopped it: no key may stay down.
        finally { while (down.TryPop(out var k)) { Win32.Key(k, true, 0); await Task.Delay(15); } }
    }

    /// <summary>Small letters and spaces, key by key.</summary>
    public static async Task TypeAsync(string text)
    {
        foreach (var c in text) await PressAsync(5, c == ' ' ? Space : (ushort)char.ToUpperInvariant(c));
    }

    /// <summary>The owner's own mouse: a move and a click of the left button.</summary>
    public static void Click(int x, int y)
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        static Win32.INPUT Mouse(uint flags, int dx = 0, int dy = 0) => new() { U = new Win32.INPUTUNION { Mouse = new Win32.MOUSEINPUT { Dx = dx, Dy = dy, Flags = flags } } };
        const uint move = 1, down = 2, up = 4, absolute = 0x8000;
        Win32.INPUT[] all = [Mouse(move | absolute, (int)((x + 0.5) * 65536 / screen.Width), (int)((y + 0.5) * 65536 / screen.Height)), Mouse(down), Mouse(up)];
        Fence.At(x, y);
        _ = Win32.SendInput((uint)all.Length, all, Marshal.SizeOf<Win32.INPUT>());
    }

    /// <summary>Made once: a voice that is made again and again would show up in the numbers of Cue.</summary>
    private static readonly ConcurrentDictionary<string, float[]> Spoken = [];

    private static async Task<float[]> SpeechAsync(string words)
    {
        if (!Spoken.TryGetValue(words, out var speech)) Spoken[words] = speech = (await VoiceChecks.Speak(words)).Speech;
        return speech;
    }

    /// <summary>Taps the talk key, says it, and keeps quiet. The time is that of the last word.</summary>
    public async Task<long> TapAndSayAsync(string words)
    {
        var speech = await SpeechAsync(words);
        await PressAsync(60, RightCtrl);
        await Task.Delay(300);
        await mic.SayAsync(speech);
        return Stopwatch.GetTimestamp();
    }

    /// <summary>Holds the talk key, says it into the microphone and lets go right after the last word. The times are those of the key.</summary>
    /// <param name="midway">Called on another thread when most of it is said.</param>
    public async Task<(long Down, long Up)> SayAsync(string words, Action? midway = null)
    {
        var speech = await SpeechAsync(words);
        long down = Stopwatch.GetTimestamp(), up;
        Fence.Keys();
        Win32.Key(RightCtrl, false, 0);
        try
        {
            await Task.Delay(250);
            if (midway is not null) _ = Task.Delay(speech.Length * 700 / Sound.Rate).ContinueWith(_ => midway(), TaskScheduler.Default);
            await mic.SayAsync(speech);
            await Task.Delay(150);
        }
        // Before the key goes up: on a busy machine Cue has begun with the request before this thread gets to look at the clock again.
        finally { up = Stopwatch.GetTimestamp(); Win32.Key(RightCtrl, true, 0); }
        return (down, up);
    }

    /// <summary>When the overlay is really there, or 0. Start it before the key goes down.</summary>
    public Task<long> LitAsync(int seconds = 10) => Task.Factory.StartNew(() =>
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; Thread.Sleep(1)) if (Stage.Visible) return Stopwatch.GetTimestamp();
        return 0L;
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>
    /// A small window of this check's own, in front. On a PC that somebody uses, the fence lets the pretended owner's keys go only to such a one.
    /// Close it with the action that comes back.
    /// </summary>
    public static async Task<Action> OwnWindowAsync(string title)
    {
        System.Windows.Window? window = null;
        var hwnd = await Ui.Value.InvokeAsync(() =>
        {
            window = new System.Windows.Window { Title = title, Width = 520, Height = 240, Left = 80, Top = 160, Content = new System.Windows.Controls.TextBlock { Text = title, Margin = new(24), FontSize = 16 } };
            window.Show();
            window.Activate();
            return new System.Windows.Interop.WindowInteropHelper(window).Handle;
        }).Task.WaitAsync(TimeSpan.FromSeconds(10));
        Fence.Opened(hwnd);
        await UntilAsync(() => Cue.App.Screen.ScreenNative.GetForegroundWindow() == hwnd, 3);
        return () => Ui.Value.BeginInvoke(() => window?.Close());
    }

    public static async Task<bool> UntilAsync(Func<bool> what, double seconds)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; await Task.Delay(15)) if (what()) return true;
        return what();
    }

    // ---- the end ---------------------------------------------------------------------------------------------------

    public async ValueTask DisposeAsync()
    {
        try { if (app is not null) await Ui.Value.InvokeAsync(app.Dispose).Task.WaitAsync(TimeSpan.FromSeconds(15)); }
        catch (TimeoutException) { Console.WriteLine("  Cue did not close in 15 seconds"); }
        mic.Dispose();
        log?.Dispose();
        Log.Sink = sink;
        // With the real Claude this is somebody's own PC, and an editor that came up meanwhile is theirs.
        if (real is null) foreach (var p in Process.GetProcesses())
        {
            try { if (!before.Contains(p.Id) && p.ProcessName is "notepad" or "Notepad" or "CalculatorApp" or "calc" or "win32calc") p.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            p.Dispose();
        }
        await Task.Delay(300);
        try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Cue's window thread. One for all rigs, as brushes and fonts belong to the thread that made them.</summary>
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        Dispatcher? made = null;
        using var ready = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            made = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(made));
            // As the app does it: one broken window must not end everything.
            made.UnhandledException += (_, e) => { Log.Error("window", e.Exception); Console.WriteLine("  window: " + e.Exception); e.Handled = true; };
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Cue ui" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); ready.Wait();
        return made!;
    });

    /// <summary>A microphone in a quiet room: sound comes in all the time, and in it what is said, in real time. Words before it was opened are lost.</summary>
    private sealed class PretendMic : IMic
    {
        private readonly Lock gate = new();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Action<ReadOnlySpan<float>>? hear;
        private float[] speech = [];
        private long from;
        private volatile bool over;

        public PretendMic() => new Thread(Run) { IsBackground = true, Name = "pretend microphone", Priority = ThreadPriority.Highest }.Start();

        public string? Problem => null;
        public event Action? Changed { add { } remove { } }
        public void Start(Action<ReadOnlySpan<float>> hear, Action<string> failed) { lock (gate) this.hear = hear; }
        public void Stop() { lock (gate) hear = null; }
        public void Refresh() { }
        public void Dispose() => over = true;

        private long Now => (long)(clock.Elapsed.TotalSeconds * Sound.Rate);

        /// <summary>Ends with the last word.</summary>
        public Task SayAsync(float[] words)
        {
            lock (gate) { speech = words; from = Now; }
            return Task.Delay(TimeSpan.FromSeconds((double)words.Length / Sound.Rate));
        }

        private void Run()
        {
            var random = new Random(1);
            var block = new float[Sound.Rate / 100];
            long at = 0;
            while (!over)
            {
                for (; at + block.Length <= Now; at += block.Length)
                {
                    Action<ReadOnlySpan<float>>? listener;
                    lock (gate)
                    {
                        listener = hear;
                        for (var i = 0; i < block.Length; i++)
                            block[i] = (at + i - from is >= 0 and var n && n < speech.Length ? speech[n] : 0) + (float)(random.NextDouble() - 0.5) * 0.003f;
                    }
                    listener?.Invoke(block);
                }
                Thread.Sleep(4);
            }
        }
    }
}
