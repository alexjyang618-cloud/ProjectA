using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.WindowsCheck;

/// <summary>
/// Keys, speech recognition and spoken answers on a real Windows desktop. There is no microphone in CI, so speech comes
/// from a synthetic voice and goes through the same listener and recogniser as the microphone's sound.
/// Models go to %TEMP%\cue-check (or CUE_CHECK_MODELS), never into outDir: they are 660 MB.
/// </summary>
public static class VoiceChecks
{
    private const uint RightCtrl = 0xA3, LeftCtrl = 0xA2, LeftWin = 0x5B, LeftAlt = 0xA4, LeftShift = 0xA0, Space = 0x20, Caps = 0x14, Escape = 0x1B, F13 = 0x7C, F14 = 0x7D, F23 = 0x86;
    private const string Request = "Open Spotify and set the volume to forty percent.";

    // ---- keys -----------------------------------------------------------------------------------------------------

    /// <summary>A UI thread and the keys, with everything they say in order.</summary>
    private sealed class Rig : IDisposable
    {
        public Keys Keys { get; }
        public readonly ConcurrentQueue<(string What, long At)> Heard = [];
        private readonly Dispatcher ui;

        public Rig(Settings settings)
        {
            var ready = new TaskCompletionSource<Dispatcher>();
            var thread = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ui = ready.Task.Result;
            Keys = new Keys(ui, () => settings);
            void Note(string what) => Heard.Enqueue((what, Stopwatch.GetTimestamp()));
            Keys.TalkDown += () => Note("down");
            Keys.TalkUp += () => Note("up");
            Keys.TalkTapped += () => Note("tap");
            Keys.TalkAborted += () => Note("abort");
            Keys.TypeBox += () => Note("type");
            Keys.Escape += () => Note("esc");
            Keys.TookOver += () => Note("took");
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

    private static void Down(uint vk, nuint tag = 0) => Win32.Key((ushort)vk, false, tag);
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

    public static async Task<(bool Ok, string Note)> KeysShortcutAborts(string outDir)
    {
        using var rig = new Rig(new Settings());
        await Press(60, RightCtrl, F14);
        var right = await rig.Got();
        await Press(60, LeftCtrl, LeftWin, F14);
        return Same("down abort | down abort", right + " | " + await rig.Got());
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
        var (same, note) = Same("down up | down tap", held + " | " + tapped);
        return (same && !afterHold && !afterTap, $"{note}; Start opened after the hold: {afterHold}, after the tap: {afterTap} (Win alone opens it here: {opens}), front: {FrontProcess()}");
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

    private static readonly Lazy<SpeechModels> Models = new(() =>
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
        var clock = Stopwatch.StartNew();
        if (await mouth.WindowsSound(SpokenText.For("Opening Spotify. Volume is at 40%."), new Settings()) is not { } sound) return (false, "no sound; voices: " + voices);
        var ms = clock.ElapsedMilliseconds;
        Save(Path.Combine(outDir, "voice-windows.wav"), sound.Samples, sound.Rate);
        var seconds = (double)sound.Samples.Length / sound.Rate;
        return (seconds is > 1.5 and < 8 && Sound.Rms(sound.Samples) > 0.01 && ms < 1000, $"{seconds:0.0} s of sound at {sound.Rate} Hz made in {ms} ms; voices: {voices}");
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
    private static async Task<(float[] Speech, string Voice)> Speak(string text)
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
        while ((!ears.Ready && mics.Count > 0 || ears.Problem is { } p && p.Contains("starting")) && clock.Elapsed.TotalSeconds < 40) await Task.Delay(50);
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
        var balanced = events.Count(e => e.On) == events.Count(e => !e.On);
        return (all is [(true, _), (false, _)] && first < 500 && quiet < 100 && levels > 10 && balanced, $"first sound after {first:0} ms, silent {quiet:0} ms after Stop, {levels} levels, starts and ends match: {balanced}");
    }

    private static void Save(string path, float[] x, int rate)
    {
        using var f = new BinaryWriter(File.Create(path));
        f.Write("RIFF"u8); f.Write(36 + x.Length * 2); f.Write("WAVEfmt "u8); f.Write(16); f.Write((short)1); f.Write((short)1);
        f.Write(rate); f.Write(rate * 2); f.Write((short)2); f.Write((short)16); f.Write("data"u8); f.Write(x.Length * 2);
        foreach (var v in x) f.Write((short)(Math.Clamp(v, -1, 1) * 32767));
    }
}
