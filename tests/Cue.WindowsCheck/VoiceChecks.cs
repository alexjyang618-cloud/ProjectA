using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Voice;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Cue.WindowsCheck;

/// <summary>
/// Keys, speech recognition and spoken answers on a real Windows desktop. There is no microphone in CI, so speech comes
/// from a synthetic voice and goes through the same listener and recogniser as the microphone's sound.
/// Models go to %TEMP%\cue-check (or CUE_CHECK_MODELS), never into outDir: they are 660 MB.
/// </summary>
public static class VoiceChecks
{
    private const uint RightCtrl = 0xA3, LeftCtrl = 0xA2, LeftWin = 0x5B, LeftAlt = 0xA4, LeftShift = 0xA0, Space = 0x20, Caps = 0x14, Escape = 0x1B, F13 = 0x7C, F14 = 0x7D, F19 = 0x82, F23 = 0x86;
    private const string Request = "Open Spotify and set the volume to forty percent.";

    // ---- keys -----------------------------------------------------------------------------------------------------

    /// <summary>A UI thread and the keys, with everything they say in order.</summary>
    private sealed class Rig : IDisposable
    {
        public Keys Keys { get; }
        public readonly ConcurrentQueue<(string What, long At)> Heard = [];
        public volatile bool Off;
        private readonly Dispatcher ui;

        public Rig(Settings settings)
        {
            var ready = new TaskCompletionSource<Dispatcher>();
            var thread = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ui = ready.Task.Result;
            Keys = new Keys(ui, () => settings, () => Off);
            void Note(string what) => Heard.Enqueue((what, Stopwatch.GetTimestamp()));
            Keys.TalkDown += () => Note("down");
            Keys.TalkUp += () => Note("up");
            Keys.TalkTapped += () => Note("tap");
            Keys.TalkAborted += () => Note("abort");
            Keys.TypeBox += () => Note("type");
            Keys.Escape += () => Note("esc");
            Keys.TookOver += () => Note("took");
            Keys.DictateDown += () => Note("dictate");
            Keys.DictateUp += () => Note("dictated");
            Keys.DictateTapped += () => Note("dictate-tap");
            Keys.DictateAborted += () => Note("dictate-abort");
        }

        public async Task<string> Got(int settleMs = 250)
        {
            await Task.Delay(settleMs);
            var s = string.Join(' ', Heard.Select(h => h.What));
            Heard.Clear();
            return s;
        }

        public void Dispose() { Keys.Dispose(); ui.InvokeShutdown(); }
    }

    private static void Down(uint vk, nuint tag = 0) { Fence.Keys(); Win32.Key((ushort)vk, false, tag); }
    private static void Up(uint vk, nuint tag = 0) => Win32.Key((ushort)vk, true, tag);

    private static async Task Press(int holdMs, params uint[] keys)
    {
        foreach (var k in keys) { Down(k); await Task.Delay(15); }
        await Task.Delay(holdMs);
        foreach (var k in keys.Reverse()) { Up(k); await Task.Delay(15); }
    }

    private static (bool, string) Same(string want, string got, string more = "") => (want == got, (want == got ? got : $"wanted [{want}], got [{got}]") + (more.Length > 0 ? "; " + more : ""));

    private static string FrontProcess()
    {
        try { using var p = Process.GetProcessById((int)Win32.Pid(Win32.GetForegroundWindow())); return p.ProcessName; }
        catch (ArgumentException) { return "none"; }
    }

    private static bool StartIsOpen() => FrontProcess() is "StartMenuExperienceHost" or "SearchHost" or "SearchApp" or "ShellExperienceHost";

    public static async Task<(bool Ok, string Note)> KeysHoldAndTap(string outDir)
    {
        using var rig = new Rig(new Settings());
        if (rig.Keys.Problem is { } why) return (false, why);
        var sent = Stopwatch.GetTimestamp();
        Down(RightCtrl);
        await Task.Delay(500);
        var delay = rig.Heard.TryPeek(out var first) ? Stopwatch.GetElapsedTime(sent, first.At).TotalMilliseconds : -1;
        Up(RightCtrl);
        var hold = await rig.Got();
        await Press(80, RightCtrl);
        return Same("down up | down tap", hold + " | " + await rig.Got(), $"key to event {delay:0.0} ms");
    }

    /// <summary>"Pause" in the menu: the talk key and the type key do nothing until "Resume".</summary>
    public static async Task<(bool Ok, string Note)> KeysPausedDoNothing(string outDir)
    {
        using var rig = new Rig(new Settings()) { Off = true };
        rig.Keys.Reload();
        await Task.Delay(100);
        await Press(500, RightCtrl);
        await Press(40, LeftCtrl, LeftAlt, Space);
        var paused = await rig.Got();
        rig.Off = false;
        rig.Keys.Reload();
        await Task.Delay(100);
        await Press(500, RightCtrl);
        return Same(" | down up", $"{paused} | {await rig.Got()}");
    }

    public static async Task<(bool Ok, string Note)> KeysShortcutAborts(string outDir)
    {
        using var rig = new Rig(new Settings());
        await Press(60, RightCtrl, F14);
        var right = await rig.Got();
        // Not F14: with Ctrl and Win that brings up Narrator, see below.
        await Press(60, LeftCtrl, LeftWin, F19);
        return Same("down abort | down abort", right + " | " + await rig.Got());
    }

    /// <summary>
    /// Which keys bring up Windows' screen reader? In one run it was there after the key checks. It was Ctrl+Win+F14, which only a
    /// check had pressed. What Windows does without Cue as well is not Cue's doing.
    /// </summary>
    public static async Task<(bool Ok, string Note)> KeysNeverStartNarrator(string outDir)
    {
        Program.NarratorCame();
        var said = new List<string>();
        var ok = true;
        async Task Try(string what, bool cue, Func<Task> press)
        {
            using (var rig = cue ? new Rig(new Settings()) : null) { await press(); await Task.Delay(1500); }
            var came = Program.NarratorCame();
            ok &= !came || !cue;
            said.Add($"{what}: {(came ? "NARRATOR" : "no")}");
            if (StartIsOpen()) await Press(30, Escape);
            await Task.Delay(300);
        }
        await Try("Ctrl+Win without Cue", false, () => Press(600, LeftCtrl, LeftWin));
        await Try("Ctrl+Win and a key without a meaning, without Cue", false, async () => { Down(LeftCtrl); Down(LeftWin); await Task.Delay(100); Win32.MeaninglessKey(); await Task.Delay(300); Up(LeftWin); Up(LeftCtrl); });
        await Try("hold right Ctrl", true, () => Press(600, RightCtrl));
        await Try("hold Ctrl+Win", true, () => Press(600, LeftCtrl, LeftWin));
        await Try("tap Ctrl+Win", true, () => Press(80, LeftWin, LeftCtrl));
        await Try("Ctrl+Win with repeats", true, async () => { Down(LeftCtrl); for (var i = 0; i < 20; i++) { Down(LeftWin); await Task.Delay(33); } Up(LeftWin); Up(LeftCtrl); });
        await Try("Ctrl+Win+F19", true, () => Press(60, LeftCtrl, LeftWin, F19));
        await Try("Ctrl+Win+F14 without Cue", false, () => Press(60, LeftCtrl, LeftWin, F14));
        await Try("Copilot key", true, () => Press(600, LeftWin, LeftShift, F23));
        await Try("Ctrl+Alt+Space", true, () => Press(60, LeftCtrl, LeftAlt, Space));
        await Try("Esc while holding", true, async () => { Down(RightCtrl); await Task.Delay(400); await Press(40, Escape); Up(RightCtrl); });
        using (var rig = new Rig(new Settings()))
        {
            using var stop = new CancellationTokenSource(4000);
            var recording = rig.Keys.RecordAsync(stop.Token);
            await Task.Delay(100);
            await Press(200, LeftCtrl, LeftWin);
            await recording;
            await Task.Delay(1500);
            var came = Program.NarratorCame();
            ok &= !came;
            said.Add($"recording Ctrl+Win: {(came ? "NARRATOR" : "no")}");
        }
        return (ok, string.Join("; ", said));
    }

    public static async Task<(bool Ok, string Note)> KeysCtrlWinKeepsStartClosed(string outDir)
    {
        // First without Cue: does Start open here at all? Otherwise the check below proves nothing.
        await Press(60, LeftWin);
        await Task.Delay(1200);
        var opens = StartIsOpen();
        await Press(30, Escape);
        await Task.Delay(600);
        using var rig = new Rig(new Settings());
        await Press(600, LeftCtrl, LeftWin);
        var held = await rig.Got(1200);
        var afterHold = StartIsOpen();
        await Press(80, LeftWin, LeftCtrl);
        var tapped = await rig.Got(1200);
        var afterTap = StartIsOpen();
        if (afterHold || afterTap) await Press(30, Escape);
        // As a real keyboard does it: the last key repeats for as long as it is held.
        Down(LeftCtrl);
        for (var i = 0; i < 20; i++) { Down(LeftWin); await Task.Delay(33); }
        Up(LeftWin); Up(LeftCtrl);
        var repeated = await rig.Got(1200);
        var afterRepeats = StartIsOpen();
        if (afterRepeats) await Press(30, Escape);
        var (same, note) = Same("down up | down tap | down up", $"{held} | {tapped} | {repeated}");
        return (same && !afterHold && !afterTap && !afterRepeats, $"{note}; Start opened after the hold: {afterHold}, after the tap: {afterTap}, after a hold with key repeat: {afterRepeats} (Win alone opens it here: {opens}), front: {FrontProcess()}");
    }

    /// <summary>
    /// Alt+Win dictates. Alt alone would open the menu bar and Win alone Start, and then the words would go there: so they are written
    /// right after the keys came up, and must stand in Notepad.
    /// </summary>
    public static Task<(bool Ok, string Note)> KeysAltWinDictates(string outDir) => ScreenInputChecks.WithNotepad(outDir, "I think", async (hwnd, _) =>
    {
        using var rig = new Rig(new Settings());
        await ScreenInputChecks.Hands.DoAsync(new Step.Key(["ctrl", "end"]), await ScreenInputChecks.Eyes.LookAsync(false, default), null, default);
        async Task<StepResult> Write(string heard) => await ScreenInputChecks.Hands.DoAsync(new Step.Write(DictatedText.From(heard)) { Dictated = true }, ScreenState.None, null, default);
        await Press(600, LeftAlt, LeftWin);
        var first = await Write("That we should go.");
        var held = await rig.Got();
        await Press(80, LeftWin, LeftAlt);
        var second = await Write("Is that right? New line.");
        var tapped = await rig.Got();
        // As a real keyboard does it: the last key repeats for as long as it is held, here longer than the other one.
        Down(LeftAlt);
        for (var i = 0; i < 20; i++) { Down(LeftWin); await Task.Delay(33); if (i == 15) Up(LeftAlt); }
        Up(LeftWin);
        var third = await Write("The end.");
        var repeated = await rig.Got(1200);
        var start = StartIsOpen();
        if (start) await Press(30, Escape);
        const string text = "I think that we should go. Is that right?\nThe end.";
        await Cue.WindowsCheck.Rig.UntilAsync(() => ScreenInputChecks.TextOf(hwnd).ReplaceLineEndings("\n").TrimEnd() == text, 3);
        var got = ScreenInputChecks.TextOf(hwnd).ReplaceLineEndings("\n").TrimEnd();
        var (same, note) = Same("dictate dictated | dictate dictate-tap | dictate dictated", $"{held} | {tapped} | {repeated}");
        return (same && !start && got == text, $"{note}; Start opened: {start}; {first.Fact}; {second.Fact}; {third.Fact}; Notepad has [{got.Replace("\n", " / ")}]");
    });

    /// <summary>Esc with Ctrl held opens Start. Whoever changes their mind while holding the talk key must not get that.</summary>
    public static async Task<(bool Ok, string Note)> KeysEscapeWhileHolding(string outDir)
    {
        await Press(30, RightCtrl, Escape);
        await Task.Delay(1200);
        var opens = StartIsOpen();
        if (opens) { await Press(30, Escape); await Task.Delay(600); }
        using var rig = new Rig(new Settings());
        Down(RightCtrl);
        await Task.Delay(500);
        await Press(40, Escape);
        Up(RightCtrl);
        var got = await rig.Got(1200);
        var start = StartIsOpen();
        if (start) await Press(30, Escape);
        var stuck = (Win32.GetAsyncKeyState((int)RightCtrl) & 0x8000) != 0 || (Win32.GetAsyncKeyState((int)Escape) & 0x8000) != 0;
        var (same, note) = Same("down esc", got);
        return (same && !start && !stuck, $"{note}; Start opened: {start} (without Cue: {opens}), a key stuck: {stuck}");
    }

    /// <summary>The talk key is still a Ctrl key: right Ctrl+C copies, and Cue lets go of the request it had begun.</summary>
    public static async Task<(bool Ok, string Note)> KeysRightCtrlStillCopies(string outDir)
    {
        const string words = "Quokka 4711";
        using var rig = new Rig(new Settings());
        var done = new TaskCompletionSource<(bool Front, string Clip)>();
        var thread = new Thread(() =>
        {
            var box = new System.Windows.Controls.TextBox { Text = words };
            var window = new System.Windows.Window { Title = "Cue copy check", Width = 400, Height = 200, Topmost = true, Content = box, WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen };
            window.Loaded += async (_, _) =>
            {
                try
                {
                    System.Windows.Clipboard.SetDataObject("before", true);
                    window.Activate(); box.Focus(); box.SelectAll();
                    await Task.Delay(500);
                    var front = window.IsActive && box.IsKeyboardFocused;
                    await Press(60, RightCtrl, 0x43);
                    await Task.Delay(400);
                    done.TrySetResult((front, System.Windows.Clipboard.GetText()));
                }
                catch (Exception e) { done.TrySetException(e); }
                window.Close();
            };
            window.Closed += (_, _) => Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            window.Show();
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var (front, clip) = await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var (same, note) = Same("down abort", await rig.Got());
        return (same && clip == words, $"{note}; clipboard [{clip}], the window was in front: {front}");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern nint LoadKeyboardLayoutW(string id, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool UnloadKeyboardLayout(nint layout);

    /// <summary>AltGr types characters on most keyboards outside the US. There Ctrl+Alt+Space must not be a registered hotkey, which AltGr+Space would set off.</summary>
    public static Task<(bool Ok, string Note)> KeysKnowAltGr(string outDir)
    {
        var said = new List<string>();
        var ok = true;
        foreach (var (name, id, has) in new[] { ("US", "00000409", false), ("German", "00000407", true), ("Polish", "00000415", true), ("US international", "00020409", true) })
        {
            var layout = LoadKeyboardLayoutW(id, 0x80);
            if (layout == 0) { said.Add(name + " is not there"); continue; }
            var got = Win32.HasAltGr(layout);
            ok &= got == has;
            said.Add($"{name}: {got}");
            if (id != "00000409") UnloadKeyboardLayout(layout);
        }
        return Task.FromResult((ok && said.Count(s => s.Contains(':')) >= 2, string.Join(", ", said)));
    }

    public static async Task<(bool Ok, string Note)> KeysOwnInputIsIgnored(string outDir)
    {
        using var rig = new Rig(new Settings());
        rig.Keys.Acting = true;
        await Task.Delay(100);
        foreach (var k in new[] { RightCtrl, F14, Escape }) { Down(k, Win32.OwnInput); await Task.Delay(40); Up(k, Win32.OwnInput); }
        var own = await rig.Got();
        await Press(20, F14);
        var owner = await rig.Got();
        await Press(20, Escape);
        var escape = await rig.Got();
        rig.Keys.Acting = false;
        await Task.Delay(100);
        await Press(20, F14);
        return Same(" | took | esc | ", $"{own} | {owner} | {escape} | {await rig.Got()}");
    }

    public static async Task<(bool Ok, string Note)> KeysKeptFromOtherPrograms(string outDir)
    {
        bool CapsOn() => Console.CapsLock;
        using var rig = new Rig(new Settings { TalkKeys = ["capslock", "f13", "copilot"], TypeKey = "ctrl+alt+space" });
        var before = CapsOn();
        await Press(400, Caps);
        var caps = await rig.Got();
        await Press(400, F13);
        var f13 = await rig.Got();
        await Press(400, LeftWin, LeftShift, F23);
        var copilot = await rig.Got(1000);
        var start = StartIsOpen();
        if (start) await Press(30, Escape);
        await rig.Got();
        await Press(40, LeftCtrl, LeftAlt, Space);
        var type = await rig.Got();
        var (same, note) = Same("down up | down up | down up | type", $"{caps} | {f13} | {copilot} | {type}");
        return (same && before == CapsOn() && !start, $"{note}; Caps Lock changed: {before != CapsOn()}, Start after the Copilot key: {start}");
    }

    public static async Task<(bool Ok, string Note)> KeysReloadAndRecord(string outDir)
    {
        var settings = new Settings();
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true };
        thread.Start();
        var ui = await ready.Task;
        using var keys = new Keys(ui, () => settings);
        var downs = 0;
        keys.TalkDown += () => Interlocked.Increment(ref downs);
        var record = keys.RecordAsync(CancellationToken.None);
        await Task.Delay(100);
        await Press(60, LeftCtrl, LeftWin);
        var chord = await record.WaitAsync(TimeSpan.FromSeconds(3));
        var again = keys.RecordAsync(CancellationToken.None);
        await Task.Delay(100);
        await Press(60, F13);
        var single = await again.WaitAsync(TimeSpan.FromSeconds(3));
        using var stop = new CancellationTokenSource(100);
        var none = await keys.RecordAsync(stop.Token).WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(100);
        var quiet = downs;
        settings = new Settings { TalkKeys = ["f13"] };
        keys.Reload();
        await Task.Delay(100);
        await Press(400, F13);
        await Task.Delay(200);
        ui.InvokeShutdown();
        return (chord == "ctrl+win" && single == "f13" && none is null && quiet == 0 && downs == 1, $"recorded [{chord}] and [{single}], cancelled gives [{none}], talk while recording {quiet}, after reload {downs}");
    }

    // ---- speech ---------------------------------------------------------------------------------------------------

    internal static readonly Lazy<SpeechModels> Models = new(() =>
    {
        var folder = Environment.GetEnvironmentVariable("CUE_CHECK_MODELS") is { Length: > 0 } f ? f : Path.Combine(Path.GetTempPath(), "cue-check");
        return new SpeechModels(new DataFolders(folder, folder));
    });

    public static async Task<(bool Ok, string Note)> ModelsDownload(string outDir)
    {
        var clock = Stopwatch.StartNew();
        var seen = 0;
        void Count(ModelProgress p) => Interlocked.Increment(ref seen);
        Models.Value.Progress += Count;
        var hearing = await Models.Value.InstallAsync(ModelKind.Hearing).WaitAsync(TimeSpan.FromMinutes(15));
        var voice = await Models.Value.InstallAsync(ModelKind.Voice).WaitAsync(TimeSpan.FromMinutes(5));
        Models.Value.Progress -= Count;
        return (hearing && voice, $"{clock.Elapsed.TotalSeconds:0} s, {seen} progress events, {Models.Value.Problem(ModelKind.Hearing) ?? Models.Value.Problem(ModelKind.Voice) ?? "no problem"}");
    }

    public static async Task<(bool Ok, string Note)> WindowsVoiceMakesSound(string outDir)
    {
        using var mouth = new Mouth(() => new Settings { Voice = "windows" }, Models.Value);
        var voices = string.Join(", ", Mouth.Voices().Where(v => !v.Natural).Select(v => v.Name));
        await mouth.WindowsSound("Ready.", new Settings());
        // The best of three: a voice that is too slow is slow each time, a server that stands still for two seconds is not.
        var times = new List<long>();
        double seconds;
        bool heard;
        do
        {
            var clock = Stopwatch.StartNew();
            if (await mouth.WindowsSound(SpokenText.For("Opening Spotify. Volume is at 40%."), new Settings()) is not { } sound) return (false, "no sound; voices: " + voices);
            times.Add(clock.ElapsedMilliseconds);
            Save(Path.Combine(outDir, "voice-windows.wav"), sound.Samples, sound.Rate);
            seconds = (double)sound.Samples.Length / sound.Rate;
            heard = seconds is > 1.5 and < 8 && Sound.Rms(sound.Samples) > 0.01;
        }
        while (heard && times[^1] >= seconds * 500 && times.Count < 3);
        return (heard && times.Min() < seconds * 500, $"{seconds:0.0} s of sound made in {string.Join(", ", times)} ms; voices: {voices}");
    }

    public static async Task<(bool Ok, string Note)> NaturalVoiceMakesSound(string outDir)
    {
        if (!await Models.Value.InstallAsync(ModelKind.Voice)) return (false, "the voice is not there");
        var load = Stopwatch.StartNew();
        using var voice = new NaturalVoice(Models.Value.VoiceFolder, 2);
        voice.Make("Hello there.", 0, 1);
        var loadMs = load.ElapsedMilliseconds;
        var clock = Stopwatch.StartNew();
        var first = voice.Make("Opening Spotify.", 0, 1.1f);
        var ms = clock.ElapsedMilliseconds;
        Save(Path.Combine(outDir, "voice-natural.wav"), first, voice.Rate);
        return (first.Length > voice.Rate && Sound.Rms(first) > 0.01, $"loaded in {loadMs} ms, first {(double)first.Length / voice.Rate:0.0} s of sound made in {ms} ms");
    }

    /// <summary>Speech of a synthetic voice, 16 kHz, with a little room noise around it.</summary>
    internal static async Task<(float[] Speech, string Voice)> Speak(string text)
    {
        (float[] Samples, int Rate)? made = null;
        try
        {
            using var mouth = new Mouth(() => new Settings { Voice = "windows" }, Models.Value);
            made = await mouth.WindowsSound(text, new Settings { VoiceSpeed = 1 });
        }
        catch (Exception e) { Trace.WriteLine(e); }
        var name = "Windows voice";
        if (made is null)
        {
            using var natural = new NaturalVoice(Models.Value.VoiceFolder, 2);
            made = (natural.Make(text, 6, 1, 8), natural.Rate);
            name = "natural voice";
        }
        return (Wav.Trim(Resampler.All(made.Value.Samples, made.Value.Rate), Sound.Rate, 0, 0), name);
    }

    public static async Task<(bool Ok, string Note)> SpeechBecomesWords(string outDir)
    {
        if (!await Models.Value.InstallAsync(ModelKind.Hearing) || !await Models.Value.InstallAsync(ModelKind.Voice)) return (false, "the models are not there");
        var (speech, who) = await Speak(Request);
        var load = Stopwatch.StartNew();
        using var recognizer = new Parakeet(Models.Value.HearingFolder, Parakeet.Threads(Environment.ProcessorCount));
        recognizer.Decode(new float[2 * Sound.Rate]);
        var loadMs = load.ElapsedMilliseconds;
        using var voices = new SileroGate(Path.Combine(Models.Value.HearingFolder, ModelFiles.Gate));
        var whole = Stopwatch.StartNew();
        recognizer.Decode(speech);
        var wholeMs = whole.ElapsedMilliseconds;

        // In real time, as from a microphone: once held (let go 150 ms after the last word), once hands-free.
        var notes = new List<string>();
        var ok = true;
        foreach (var handsFree in new[] { false, true })
        {
            using var listener = new Listener(recognizer.Decode, new DoubleGate(voices), 900, handsFree);
            var partials = 0;
            Task<string>? words = null;
            long ended = 0;
            listener.Partial += _ => partials++;
            listener.Ended += _ => { ended = Stopwatch.GetTimestamp(); words = listener.FinishAsync(); };
            var random = new Random(1);
            float[] sound = [.. new float[Sound.Rate * 3 / 10], .. speech, .. new float[Sound.Rate * 2]];
            for (var i = 0; i < sound.Length; i++) sound[i] += (float)(random.NextDouble() - 0.5) * 0.003f;
            var up = Sound.Rate * 3 / 10 + speech.Length + Sound.Rate * 15 / 100;
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < sound.Length && words is not { IsCompleted: true }; i += 160)
            {
                var early = (i + 160) / 16.0 - clock.Elapsed.TotalMilliseconds;
                if (early > 1) await Task.Delay((int)early);
                if (!handsFree && words is null && i >= up) { ended = Stopwatch.GetTimestamp(); words = listener.FinishAsync(); }
                listener.Hear(sound.AsSpan(i, Math.Min(160, sound.Length - i)));
            }
            var text = words is null ? "(never ended)" : await words.WaitAsync(TimeSpan.FromSeconds(30));
            var ms = Stopwatch.GetElapsedTime(ended).TotalMilliseconds;
            string Plain(string s) => new string([.. SpokenText.For(s).ToLowerInvariant().Where(c => char.IsLetter(c) || c == ' ')]);
            ok &= Plain(text) == Plain(Request) && partials > 0;
            notes.Add($"{(handsFree ? "hands-free" : "held")}: [{text}], {partials} partial, ready {ms:0} ms after the end");
        }
        return (ok, $"{who}, {(double)speech.Length / Sound.Rate:0.0} s of speech, model loaded in {loadMs} ms, whole decode {wholeMs} ms on {Environment.ProcessorCount} threads; {string.Join("; ", notes)}");
    }

    /// <summary>"Only my voice" with the real model: learned from one speaker of the natural voice, asked about that one and another.</summary>
    public static async Task<(bool Ok, string Note)> OwnVoiceIsKnownFromAnother(string outDir)
    {
        if (!await Models.Value.InstallAsync(ModelKind.Voice)) return (false, "the voice is not there");
        var file = Path.Combine(outDir, "voice-check.bin");
        using var voice = new NaturalVoice(Models.Value.VoiceFolder, 4);
        float[] Say(string text, int who) => Resampler.All(voice.Make(text, who, 1), voice.Rate);
        var on = true;
        using var own = new OwnVoice(file, () => on, new SpeakerSource(Models.Value));
        await own.Settle().WaitAsync(TimeSpan.FromMinutes(3));
        foreach (var words in new[] { "Open my thesis and put it on the left side.", "What's the weather like in Boston tomorrow?", "Archive the email from Dana and open the next one.", "Remind me to call the dentist in twenty minutes." })
            await own.Learn(Say(words, 0));
        var status = own.Status;
        if (own.Ask() is not { } ask) return (false, $"not known: [{status}]");
        var clock = Stopwatch.StartNew();
        var same = await ask(Say("And send it to Mia too, please.", 0)[..(int)(1.2 * Sound.Rate)]);
        var other = await ask(Say("And send it to Mia too, please.", 5)[..(int)(1.2 * Sound.Rate)]);
        on = false;
        await own.Settle().WaitAsync(TimeSpan.FromSeconds(30));
        var gone = !File.Exists(file) && !Directory.Exists(Models.Value.FolderOf(ModelKind.Speaker));
        return (same >= OpenMic.Own && other < OpenMic.Own && gone, $"the same {same:0.00}, another {other:0.00}, [{status}], all gone afterwards: {gone}, {clock.ElapsedMilliseconds} ms with speaking");
    }

    public static async Task<(bool Ok, string Note)> SilenceGivesNoWords(string outDir)
    {
        if (!await Models.Value.InstallAsync(ModelKind.Hearing)) return (false, "the model is not there");
        using var recognizer = new Parakeet(Models.Value.HearingFolder, 4);
        using var voices = new SileroGate(Path.Combine(Models.Value.HearingFolder, ModelFiles.Gate));
        var random = new Random(2);
        var all = "";
        foreach (var seconds in new[] { 0.3, 0.5, 1.0, 3.0 })
        {
            using var listener = new Listener(recognizer.Decode, new DoubleGate(voices));
            var noise = new float[(int)(Sound.Rate * seconds)];
            for (var i = 0; i < noise.Length; i++) noise[i] = (float)(random.NextDouble() - 0.5) * 0.02f;
            listener.Hear(noise);
            all += await listener.FinishAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        return (all.Length == 0, all.Length == 0 ? "nothing invented" : $"invented [{all}]");
    }

    /// <summary>The whole ears on this PC. In CI there is no microphone: they must say so and never leave a request hanging.</summary>
    public static async Task<(bool Ok, string Note)> EarsWithoutMicrophone(string outDir)
    {
        await Models.Value.InstallAsync(ModelKind.Hearing);
        var mics = Ears.Microphones();
        using var ears = new Ears(() => new Settings { SilenceMs = 600 }, Models.Value);
        var clock = Stopwatch.StartNew();
        while ((ears.Starting || !ears.Ready && mics.Count > 0) && clock.Elapsed.TotalSeconds < 40) await Task.Delay(50);
        var readyMs = clock.ElapsedMilliseconds;
        var finished = new TaskCompletionSource<string>();
        var levels = 0;
        ears.Finished += s => finished.TrySetResult(s);
        ears.Level += _ => Interlocked.Increment(ref levels);
        clock.Restart();
        ears.Start(true);
        var returned = clock.Elapsed.TotalMilliseconds;
        var words = await finished.Task.WaitAsync(TimeSpan.FromSeconds(12));
        var endMs = clock.ElapsedMilliseconds;
        ears.Start(false);
        await Task.Delay(300);
        clock.Restart();
        var held = await ears.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var stopMs = clock.ElapsedMilliseconds;
        ears.Start(false);
        ears.Cancel();
        var ok = returned < 80 && (mics.Count > 0 ? ears.Ready && levels > 10 : !ears.Ready && ears.Problem is not null && endMs < 2500);
        return (ok, $"microphones: {mics.Count}, ready {ears.Ready} after {readyMs} ms, problem [{ears.Problem}], Start returned in {returned:0.0} ms, hands-free gave [{words}] after {endMs} ms, held gave [{held}] in {stopMs} ms, {levels} levels");
    }

    /// <summary>A microphone that does what the check says. It is a headset, and no sound card is touched.</summary>
    private sealed class ScriptedMic : IMic
    {
        public Action<ReadOnlySpan<float>>? Hear;
        public Action<string>? Fail;
        public string? Problem { get; set; }
        public event Action? Changed { add { } remove { } }
        public void Start(Action<ReadOnlySpan<float>> hear, Action<string> failed) => (Hear, Fail) = (hear, failed);
        public void Stop() => (Hear, Fail) = (null, null);
        public void Refresh() { }
        public void Dispose() { }
        public MicFacts Facts => new("headset", true);
    }

    /// <summary>
    /// A microphone in a quiet room, in real time. When it is opened for the first time it plays a recording from its beginning, so whoever listens gets the same
    /// samples on every PC, however long the PC took to get there. After that, and whenever it is opened again, there is only the room.
    /// </summary>
    private sealed class RoomMic(float[] plays) : IMic
    {
        private readonly Lock gate = new();
        private Action<ReadOnlySpan<float>>? hear;
        private Random room = new(1);
        private int at;
        private volatile bool over;
        /// <summary>So much was played since it was opened, in samples.</summary>
        public int Played => Volatile.Read(ref at);
        /// <summary>How often it was opened, and the longest that somebody kept its thread waiting.</summary>
        public int Opened;
        public double LongestMs;
        public bool Open { get { lock (gate) return hear is not null; } }
        public MicFacts Facts { get; set; } = new("a room", false);
        public string? Problem => null;
        public event Action? Changed { add { } remove { } }

        public void Begin() => new Thread(Run) { IsBackground = true, Name = "a room", Priority = ThreadPriority.Highest }.Start();
        public void Start(Action<ReadOnlySpan<float>> h, Action<string> failed) { lock (gate) { if (Opened++ == 0) (room, at) = (new(1), 0); else at = plays.Length; hear = h; } }
        public void Stop() { lock (gate) hear = null; }
        public void Refresh() { }
        public void Dispose() => over = true;

        private void Run()
        {
            var block = new float[Sound.Rate / 100];
            var clock = Stopwatch.StartNew();
            for (long sent = 0; !over; sent++)
            {
                while (clock.ElapsedMilliseconds < sent * 10) Thread.Sleep(1);
                Action<ReadOnlySpan<float>>? h;
                lock (gate)
                {
                    if ((h = hear) is null) continue;
                    for (var i = 0; i < block.Length; i++, at++) block[i] = (at < plays.Length ? plays[at] : 0) + (room.NextSingle() - 0.5f) * 0.001f;
                }
                var from = Stopwatch.GetTimestamp();
                h(block);
                LongestMs = Math.Max(LongestMs, Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            }
        }
    }

    /// <summary>
    /// "Hey Cue" with the real models and a pretended room: the request is what comes after it, on the microphone that was open already, and it has the same words on
    /// a slow PC. In a call, and through a headset, nothing listens. The sentences are recordings: the voice of Cue makes another sound each time it is asked,
    /// and only about half of its "Hey Cue"s are ones that wake it.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheWakeWordBeginsATake(string outDir)
    {
        if (!await Models.Value.InstallAsync(ModelKind.Hearing)) return (false, "the model is not there");
        static float[] Said(string name)
        {
            using var from = typeof(VoiceChecks).Assembly.GetManifestResourceStream(name + ".wav")!;
            using var to = new MemoryStream();
            from.CopyTo(to);
            return Wav.Read(to.ToArray())!.Value.Samples;
        }
        float[] before = [.. new float[Sound.Rate], .. Said("they-queued-for-hours"), .. new float[Sound.Rate * 3 / 2]], request = Said("hey-cue-what-time-is-it");
        var settings = new Settings { WakeWord = true, SilenceMs = 600 };
        var call = false;
        var mic = new RoomMic([.. before, .. request]);
        using var ears = new Ears(() => settings, Models.Value, null, mic) { Phrase = new WakeWord(() => settings.WakeWord, new WakeSource(Models.Value)), Calling = () => Volatile.Read(ref call) };
        mic.Begin();
        ears.StartWaking();
        async Task<bool> Until(Func<bool> done, double seconds) { for (var c = Stopwatch.StartNew(); c.Elapsed.TotalSeconds < seconds; await Task.Delay(20)) if (done()) return true; return done(); }
        if (!await Until(() => ears.Phrase!.Model is not null && !ears.Starting, 90)) return (false, $"not ready: [{ears.WakeStatus}]");

        var early = mic.Open;
        var (woke, wokeAt) = (0, 0);
        var finished = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        ears.Woke += () => { if (Interlocked.Increment(ref woke) == 1) wokeAt = mic.Played - before.Length; };
        ears.Finished += s => finished.TrySetResult(s);
        ears.Arm(true);
        var waits = await Until(() => mic.Open, 8);
        var words = await Task.WhenAny(finished.Task, Task.Delay(40_000)) == finished.Task ? await finished.Task : "(nothing)";
        // Not by the sentence before it, and then exactly the words of the request.
        var quiet = wokeAt > 0;
        var right = WordScore.Words(words).SequenceEqual(["what", "time", "is", "it"]);
        var once = mic.Opened == 1;
        var off = await Until(() => !mic.Open, 5);

        // A call begins while it waits: the microphone goes off. After it, on again.
        Volatile.Write(ref call, true);
        ears.Arm(true);
        await Task.Delay(1500);
        var inCall = mic.Open;
        Volatile.Write(ref call, false);
        var again = await Until(() => mic.Open, 8);
        mic.Facts = new("a headset", true);
        var headset = await Until(() => !mic.Open, 8) && ears.WakeStatus == Ears.Headset;
        settings = settings with { WakeWord = false };
        await ears.Phrase!.Settle().WaitAsync(TimeSpan.FromSeconds(30));
        var gone = !Directory.Exists(Models.Value.FolderOf(ModelKind.Wake));

        // A real microphone keeps 200 ms for a thread that is late.
        var ok = !early && waits && quiet && woke == 1 && right && once && off && !inCall && again && headset && gone && mic.LongestMs < 200;
        return (ok, $"heard [{words}], the right words: {right}, woke {woke} times, {wokeAt * 1000L / Sound.Rate} ms after the phrase began, open before it was armed: {early}, waits: {waits}, silent for another sentence: {quiet}, one opening for both: {once}, off afterwards: {off}, open in a call: {inCall}, again after it: {again}, not through a headset: {headset}, the model is gone when it is off: {gone}, the microphone's thread waited {mic.LongestMs:0.0} ms at most");
    }

    /// <summary>What the owner hears of a microphone that gives nothing: at once when it fails with the key held, and after a short take with a headset that sleeps.</summary>
    public static async Task<(bool Ok, string Note)> EarsSayWhatIsWrongWithTheMicrophone(string outDir)
    {
        var mic = new ScriptedMic();
        using var ears = new Ears(() => new Settings { SilenceMs = 600 }, Models.Value, null, mic);
        var broke = new TaskCompletionSource();
        ears.Broke += () => broke.TrySetResult();

        ears.Start(false);
        await Task.Delay(1000);
        var silent = await ears.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var asleep = ears.Problem;
        await Task.Delay(Listener.LongestTailMs + 200);
        var off = mic.Hear is null;

        ears.Start(false);
        await Task.Delay(100);
        await ears.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var touched = ears.Problem;                 // only touched: not a word about the microphone

        // A key held down in a hands-free take: a failure is told as in any held one.
        ears.Start(true);
        ears.Held(true);
        mic.Problem = "gone";
        mic.Fail!("gone");
        var told = await Task.WhenAny(broke.Task, Task.Delay(2000)) == broke.Task;
        ears.Cancel();
        mic.Problem = null;

        var ok = silent == "" && asleep == NoSound.HeadsetText && off && touched != NoSound.HeadsetText && told;
        return (ok, $"a sleeping headset: [{asleep}], microphone off after it: {off}; a touch of the key: [{touched}]; a failure with the key held is told at once: {told}");
    }

    public static async Task<(bool Ok, string Note)> MouthSpeaksAndStops(string outDir)
    {
        using var mouth = new Mouth(() => new Settings { Voice = "windows" }, Models.Value);
        await Task.Delay(1500);
        var events = new ConcurrentQueue<(bool On, long At)>();
        var levels = 0;
        mouth.Speaking += on => events.Enqueue((on, Stopwatch.GetTimestamp()));
        mouth.Level += v => { if (v > 0) Interlocked.Increment(ref levels); };
        var start = Stopwatch.GetTimestamp();
        mouth.Say("This is a longer sentence that somebody interrupts before it is over, because they have heard enough of it.");
        await Task.Delay(1200);
        var stop = Stopwatch.GetTimestamp();
        mouth.Stop();
        await Task.Delay(400);
        var all = events.ToArray();
        // No speakers on this machine: silence, no events and no exception is what is asked for.
        if (all.Length == 0) return (true, "no speakers here: stayed silent without trouble");
        var first = Stopwatch.GetElapsedTime(start, all[0].At).TotalMilliseconds;
        var quiet = all.Length > 1 ? Stopwatch.GetElapsedTime(stop, all[1].At).TotalMilliseconds : -1;
        mouth.Say("One.");
        mouth.Say("Two.");
        await Task.Delay(2500);
        // Each line tells its first sound, and the end is told once all is silent.
        var ended = !events.Last().On && events.Count(e => e.On) >= events.Count(e => !e.On);
        return (all is [(true, _), (false, _)] && first < 500 && quiet < 100 && levels > 10 && ended, $"first sound after {first:0} ms, silent {quiet:0} ms after Stop, {levels} levels, the end came last: {ended}");
    }

    /// <summary>A text of several pieces is read in order, stops at once, starts again in the middle, and tells its end.</summary>
    public static async Task<(bool Ok, string Note)> MouthReadsAloud(string outDir)
    {
        using var mouth = new Mouth(() => new Settings { Voice = "windows" }, Models.Value);
        await Task.Delay(1500);
        var text = ReadingText.Of("The first line is short.\nThe second one is short too.\nAnd here is the third of them.\nThis is the end.");
        async Task<(string Began, ReadEnd? End)> Read(int from, int stopMs)
        {
            var began = new ConcurrentQueue<int>();
            var end = new TaskCompletionSource<ReadEnd>(TaskCreationOptions.RunContinuationsAsynchronously);
            mouth.Read(text.Pieces, from, 1.5, began.Enqueue, how => end.TrySetResult(how));
            if (stopMs > 0) { await Task.Delay(stopMs); mouth.Stop(); }
            var over = await Task.WhenAny(end.Task, Task.Delay(30_000)) == end.Task ? end.Task.Result : (ReadEnd?)null;
            return (string.Join(' ', began), over);
        }
        var all = await Read(0, 0);
        if (!HasSpeakers()) return (all.End == ReadEnd.Failed, $"no speakers here: {all.End}");
        var cut = await Read(0, 900);
        var rest = await Read(2, 0);
        return (all == ("0 1 2 3", ReadEnd.Done) && cut.End == ReadEnd.Cut && rest == ("2 3", ReadEnd.Done), $"all {all}, cut {cut}, from the third {rest}");
    }

    /// <summary>The marks that the eyes write into a text are the ones that reading aloud leaves out.</summary>
    public static Task<(bool Ok, string Note)> VoiceKnowsTheMarksOfAPage(string outDir)
    {
        const string line = "This is a sentence that has enough words to be one.";
        string Of(string text) => MainText.Page(new ScreenState { App = "Edge", Text = text }).Text;
        var got = Of(Cue.App.Screen.PageText.OnlyDrawn + line + Cue.App.Screen.PageText.Below + "It goes on down here for a while." + Cue.App.Screen.PageText.Above + "And this was before.") + " | " + Of(Cue.App.Screen.PageText.Recognised + line);
        return Task.FromResult((got == line + "\nIt goes on down here for a while. | " + line, got));
    }

    private static bool HasSpeakers() { using var all = new MMDeviceEnumerator(); return all.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); }

    /// <summary>The volume of another program's sound on the speakers, or null when it plays nothing.</summary>
    private static float? VolumeOf(int process, float? set = null)
    {
        using var all = new MMDeviceEnumerator();
        using var device = all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var sessions = device.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            using var s = sessions[i];
            if (s.GetProcessID != process || s.State != AudioSessionState.AudioSessionStateActive) continue;
            if (set is { } v) s.SimpleAudioVolume.Volume = v;
            return s.SimpleAudioVolume.Volume;
        }
        return null;
    }

    /// <summary>
    /// A program that plays gets quieter while the owner talks and is as loud as before afterwards, also after a crash of
    /// Cue. Needs speakers, or a virtual sound card: without one it only shows that nothing goes wrong.
    /// </summary>
    public static async Task<(bool Ok, string Note)> OtherSoundGoesDownAndComesBack(string outDir)
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-other-" + Environment.ProcessId);
        var file = Path.Combine(folder, "turned-down.txt");
        if (!HasSpeakers())
        {
            using var idle = new OtherSound(folder, () => true);
            idle.Listening = true;
            await Task.Delay(500);
            var none = !File.Exists(file);
            idle.Listening = false;
            await Task.Delay(200);
            return (none, "NOT CHECKED, there are no speakers here; nothing went wrong and nothing was written down");
        }
        var wav = Path.Combine(outDir, "tone.wav");
        Save(wav, [.. Enumerable.Range(0, 16000 * 20).Select(i => (float)(0.05 * Math.Sin(i * 0.17)))], 16000);
        using var player = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"(New-Object Media.SoundPlayer '{wav}').PlaySync()\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var clock = Stopwatch.StartNew();
            while (VolumeOf(player.Id) is null && clock.Elapsed.TotalSeconds < 10) await Task.Delay(50);
            if (VolumeOf(player.Id, 0.8f) is null) return (false, "the other program makes no sound");
            float? brief, low, back, crashed, mended;
            double downMs;
            using (var others = new OtherSound(folder, () => true))
            {
                // A shortcut with right Ctrl.
                others.Listening = true; await Task.Delay(80); others.Listening = false; await Task.Delay(300);
                brief = VolumeOf(player.Id);
                clock.Restart();
                others.Listening = true;
                while (VolumeOf(player.Id) > 0.7f && clock.Elapsed.TotalSeconds < 5) await Task.Delay(5);
                downMs = clock.ElapsedMilliseconds;
                low = VolumeOf(player.Id);
                // What a crash now would leave behind.
                File.Copy(file, file + ".crash", true);
                others.Listening = false; await Task.Delay(500);
                back = VolumeOf(player.Id);
            }
            var clean = !File.Exists(file);
            crashed = VolumeOf(player.Id, low);
            File.Move(file + ".crash", file, true);
            using (new OtherSound(folder, () => true)) await Task.Delay(700);
            mended = VolumeOf(player.Id);
            bool Is(float? v, float want) => v is { } x && Math.Abs(x - want) < 0.01;
            return (Is(brief, 0.8f) && Is(low, 0.8f * Lowered.WhileListening) && Is(back, 0.8f) && Is(crashed, 0.8f * Lowered.WhileListening) && Is(mended, 0.8f) && clean,
                $"0.8 at first, {brief:0.00} after a short press, {low:0.00} while listening (after {downMs:0} ms), {back:0.00} afterwards, {crashed:0.00} after a crash, {mended:0.00} once Cue is back; notes left on disk: {!clean}");
        }
        finally { try { player.Kill(); } catch (InvalidOperationException) { } }
    }

    /// <summary>
    /// The real way through a sound card: Cue's own voice says a request into a virtual cable, and the microphone at its other
    /// end hears it. Needs such a cable (its output is then the microphone); without one it says so.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheMicrophoneHearsTheSpeakers(string outDir)
    {
        var mics = Ears.Microphones();
        if (mics.Count == 0 || !HasSpeakers()) return (true, $"NOT CHECKED, there is no sound card here: {mics.Count} microphones");
        if (!mics.Any(m => m.IsDefault && m.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase))) return (true, "NOT CHECKED, the microphone here is a real one");
        await Models.Value.InstallAsync(ModelKind.Hearing);
        using var ears = new Ears(() => new Settings(), Models.Value) { Apps = () => ["Spotify"] };
        var clock = Stopwatch.StartNew();
        while (ears.Starting && clock.Elapsed.TotalSeconds < 40) await Task.Delay(50);
        using var mouth = new Mouth(() => new Settings { Voice = "windows", VoiceSpeed = 1 }, Models.Value);
        await Task.Delay(1500);
        var over = new TaskCompletionSource();
        mouth.Speaking += on => { if (!on) over.TrySetResult(); };
        ears.Start(false);
        mouth.Say(Request);
        await over.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(150);
        clock.Restart();
        var words = await ears.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
        return (words == "Open Spotify and set the volume to 40%.", $"heard [{words}] {clock.ElapsedMilliseconds} ms after the end, problem [{ears.Problem}]");
    }

    private static void Save(string path, float[] x, int rate)
    {
        using var f = new BinaryWriter(File.Create(path));
        f.Write("RIFF"u8); f.Write(36 + x.Length * 2); f.Write("WAVEfmt "u8); f.Write(16); f.Write((short)1); f.Write((short)1);
        f.Write(rate); f.Write(rate * 2); f.Write((short)2); f.Write((short)16); f.Write("data"u8); f.Write(x.Length * 2);
        foreach (var v in x) f.Write((short)(Math.Clamp(v, -1, 1) * 32767));
    }
}
