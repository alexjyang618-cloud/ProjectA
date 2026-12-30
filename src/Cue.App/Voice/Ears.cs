using System.Diagnostics;
using System.IO;
using Cue.Core;
using Cue.Core.Voice;
using Microsoft.Win32;

namespace Cue.App.Voice;

/// <summary>
/// Hears the owner: microphone, voice detection and speech recognition, all on this PC. Sound lives in memory for the
/// length of one request. It is written to disk only while the owner keeps takes (<see cref="Takes"/>), and never leaves the PC.
/// The recogniser loads in the background (about 2 seconds). A request that starts before it is ready is recorded and
/// understood as soon as it is.
/// </summary>
/// <remarks>Partial, Settled, Level, Finished, Voiced, Broke and Changed come on worker threads.</remarks>
public sealed partial class Ears : IEars, IOpenEars, IKeyEars, IEarlyEars, IWakeEars, IDisposable
{
    private const string NotInstalled = "Speech is not set up yet. Right-click the Cue icon by the clock to finish that, or type instead.";
    private const string Loading = "Speech recognition is starting. Try again in a few seconds.";
    private const string Broken = "Speech recognition could not start. Right-click the Cue icon by the clock to set it up again.";
    private const string NoRuntime = "Speech recognition does not run on this PC: a part of Cue is missing. Install Cue again.";
    private const string Crashed = "Speech recognition stopped Cue several times, so it is off. Right-click the Cue icon by the clock to set it up again.";

    private sealed class Take(Listener listener, DoubleGate? voice)
    {
        public Listener Listener { get; } = listener;
        public DoubleGate? Voice { get; } = voice;
        /// <summary>Given once, by StopAsync or by Finished.</summary>
        public TakeWords Words { get; } = new();
        /// <summary>It ended by itself, and not with the key.</summary>
        public bool ByItself;
        public readonly long Began = Stopwatch.GetTimestamp();
        public string? Failure;
        /// <summary>Only while takes are kept.</summary>
        public TakeTape? Tape { get; init; }
        /// <summary>What goes beside the tape's sound, from the moment the words were out until the tape is written.</summary>
        public KeptTake? About;
        /// <summary>Opened after an answer, without a key.</summary>
        public bool Open;
        /// <summary>Begun by the wake word (Ears.Wake.cs).</summary>
        public bool Woken;
        /// <summary>Only while Cue learns the owner's voice, and only for a take with the key held.</summary>
        public VoiceSample? Sample { get; init; }
    }

    private readonly Func<Settings> settings;
    private readonly SpeechModels models;
    private readonly IMic mic;
    private readonly OtherSound? others;
    private readonly Lock gate = new();
    private readonly ManualResetEventSlim loaded = new();       // set when loading is over, well or not
    private volatile Parakeet? recognizer;
    private volatile SileroGate? voices;
    private Task loading = Task.CompletedTask;
    private string? modelProblem = Loading, takeProblem, chosenMic, micMode;
    private Take? current;
    private Take? lingering;            // its words are out, its tape still hears: see Linger
    private TakeWords? late;            // of a take that ended by itself a moment ago: the key may come up before anybody knows
    private volatile bool disposed;
    private long usedAt;
    private float ownerLevel;           // how loud the owner was in the last request, or 0

    public event Action<string>? Partial;
    public event Action<double>? Level;
    public event Action<string>? Finished;
    public event Action<string>? Settled;
    public event Action? Voiced;
    public event Action? Broke;
    /// <summary><see cref="Ready"/> or <see cref="Problem"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Names the owner is likely to say after "open": apps and scenes. A misheard one is put right.</summary>
    internal Func<IReadOnlyList<string>> Apps { get; init; } = () => [];
    internal Func<IReadOnlyList<string>> Scenes { get; init; } = () => [];
    /// <summary>Where the last takes are kept while the owner has that switched on.</summary>
    internal TakeStore? Takes { get; init; }
    /// <summary>What Cue knows of the owner's voice, for the open microphone; nothing while "Only my voice" is off.</summary>
    internal OwnVoice? Own { get; init; }

    internal Ears(Func<Settings> settings, SpeechModels models, OtherSound? others = null, IMic? mic = null)
    {
        (this.settings, this.models, this.others) = (settings, models, others);
        Win32.FullSpeed();
        (chosenMic, micMode) = (settings().Microphone, settings().MicMode);
        this.mic = mic ?? new Mic(() => chosenMic, () => micMode);
        this.mic.Changed += Tell;
        models.Changed += OnModels;
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        Load();
    }

    /// <summary>While the recogniser loads the answer is yes: it understands what is recorded meanwhile as soon as it is there.</summary>
    public bool Ready => (recognizer is not null || Starting) && mic.Problem is null;

    /// <summary>
    /// Why not ready. Also set, with Ready still true, after a request that gave no words because the microphone sent
    /// nothing at all: worth showing instead of "I didn't hear anything". The next request clears it.
    /// </summary>
    public string? Problem => (Starting ? null : OnItsWay ?? modelProblem) ?? mic.Problem ?? takeProblem ?? modelProblem;

    /// <summary>The key was pressed while the download still runs: there is nothing to finish, only to wait for.</summary>
    private string? OnItsWay => modelProblem == NotInstalled && models.Running(ModelKind.Hearing) is { Stage: ModelStage.Downloading or ModelStage.Checking or ModelStage.Unpacking } r
        ? $"Cue cannot hear you yet. {r.Text}. Type instead until that is done." : null;

    /// <summary>The recogniser is still loading, as it does for about two seconds at every start.</summary>
    public bool Starting => modelProblem == Loading;
    /// <summary>The model is there but does not work: only a new download helps.</summary>
    public bool Damaged => modelProblem is Broken or Crashed;

    /// <summary>True while a request is being recorded or its last words are being worked out.</summary>
    public bool Listening { get { lock (gate) return current is not null; } }

    /// <summary>The microphones for the settings window. Takes a moment: not on the UI thread.</summary>
    public static IReadOnlyList<MicDevice> Microphones() => Mic.List();

    /// <summary>The settings changed: uses the chosen microphone from the next request on.</summary>
    public void Reload()
    {
        var (now, mode) = (settings().Microphone, settings().MicMode);
        if (now == chosenMic && mode == micMode) return;
        (chosenMic, micMode) = (now, mode);
        ownerLevel = 0;
        mic.Refresh();
    }

    // ---- a request ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Starts listening; returns at once. Start(true) while a held request is running turns that request into a hands-free
    /// one: a tap begins like a hold, and nothing the owner said meanwhile is lost.
    /// </summary>
    public void Start(bool handsFree)
    {
        if (disposed) return;
        lock (gate)
        {
            if (handsFree && current is { Failure: null, Listener.HandsFree: false } running) { running.Listener.HandsFree = true; running.Tape?.WentHandsFree(); return; }
            Forget(current);
            late = null;
            // The microphone is this take's from here on, so a tape that still heard the last one ends now.
            Write(Interlocked.Exchange(ref lingering, null));
            takeProblem = null;
            Reload();
            var take = New(handsFree);
            door?.Dispose(); door = null;
            current = take;
            mic.Start(Sampled(take, take.Tape is { } tape ? sound => { tape.Hear(sound); take.Listener.Hear(sound); } : take.Listener.Hear), why =>
            {
                // Under the lock: a tap may be turning this very take into a hands-free one.
                bool alone;
                lock (gate) { take.Failure = why; alone = take.Listener.HandsFree; }
                take.Tape?.Ended(TakeEnd.Failed);
                // The key is up already and only the end of the last word was missing: what was said until then counts.
                if (!take.Words.Claimed) take.Listener.Cancel();
                _ = Task.Run(() => { if (alone) _ = EndByItself(take, ListenEnd.Failed); else BrokeOff(take); });
            });
            if (others is not null) others.Listening = true;
        }
        Wake();
    }

    /// <summary>
    /// The microphone after an answer. The sound waits in <see cref="OpenMic"/> until the owner talks, and then the take goes on like
    /// any hands-free one. Music is only turned down from that moment, not after every answer.
    /// </summary>
    public bool Open()
    {
        lock (gate)
        {
            Reload();
            // Without the voice model or a loudness to compare with, this could be anybody.
            if (disposed || current is not null || recognizer is null || voices is null || mic.Problem is not null || ownerLevel <= 0) return false;
            // The microphone is this window's from here on, so a tape that still heard the last take ends now.
            Write(Interlocked.Exchange(ref lingering, null));
            late = null;
            var take = New(true);
            take.Open = true;
            var door = new OpenMic(take.Voice!, ownerLevel, take.Listener, take.Tape, Own?.Ask());
            door.Began += () =>
            {
                lock (gate) { if (!ReferenceEquals(current, take)) return; if (others is not null) others.Listening = true; }
                Wake();
                Voiced?.Invoke();
            };
            door.Nobody += () => _ = Task.Run(() => Leave(take));
            this.door?.Dispose(); this.door = null;
            current = take;
            mic.Start(door.Hear, why => { take.Failure = why; _ = Task.Run(() => EndByItself(take, ListenEnd.Failed)); });
        }
        return true;
    }

    /// <summary>Nobody spoke. What is known of the owner's loudness stays.</summary>
    private void Leave(Take take)
    {
        lock (gate)
        {
            if (!ReferenceEquals(current, take) || !take.Words.Claim()) return;
            take.Words.Give("");
            take.Listener.Cancel();
            current = null;
            StopMic();
        }
        try { Finished?.Invoke(""); } catch (Exception e) { Log.Error("ears", e); }
    }

    /// <summary>
    /// After a while without use Windows moves the 0.9 GB of the recogniser out of memory, and the first decode has to fetch
    /// them back. That happens now, while the owner speaks the first word, and not after the last one.
    /// </summary>
    private void Wake()
    {
        if (recognizer is not { } r || Environment.TickCount64 - Interlocked.Read(ref usedAt) < 60_000) return;
        Interlocked.Exchange(ref usedAt, Environment.TickCount64);
        _ = Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            r.Decode(new float[Sound.Rate]);
            if (clock.ElapsedMilliseconds > 400) Log.Info("ears", $"woke up in {clock.ElapsedMilliseconds} ms");
        });
    }

    // Right after sleep or the lock screen a request is likely, and nobody waits yet.
    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        Asleep(e.Mode);
        if (e.Mode != PowerModes.Resume) return;
        Wake();
        // A microphone that was kept prepared before the sleep may give no sound after it, and the first words would be lost finding that out.
        mic.Refresh();
    }
    private void OnSession(object sender, SessionSwitchEventArgs e) { Locked(e.Reason); if (e.Reason == SessionSwitchReason.SessionUnlock) Wake(); }

    /// <summary>The same, and beside it what is needed to learn the owner's voice, if the owner wants that.</summary>
    private static Action<ReadOnlySpan<float>> Sampled(Take take, Action<ReadOnlySpan<float>> hear) =>
        take.Sample is { } sample ? sound => { sample.Hear(sound); hear(sound); } : hear;

    /// <param name="reads">For the wake word, which knows what came before the take.</param>
    private Take New(bool handsFree, Func<float[], string>? reads = null)
    {
        var s = settings();
        var voice = voices is { } model ? new DoubleGate(model, ownerLevel) : null;
        var listener = new Listener(reads ?? Decode, voice is null ? new EnergyGate() : voice, s.SilenceMs, handsFree, Cutting.For(s));
        var take = new Take(listener, voice) { Tape = s.KeepTakes && Takes is not null ? new(handsFree, s.SilenceMs, s.MicMode, voice is null ? 0 : ownerLevel, voice is null) : null,
            Sample = !handsFree && OwnVoice.Wanted(s) && Own is not null ? new() : null };
        if (take.Tape is { } tape) { listener.Partial += tape.Showed; listener.Ended += tape.Ended; }
        listener.Partial += words => { if (IsCurrent(take)) Partial?.Invoke(Asked(take, words)); };
        // An open microphone gives the listener nothing before the owner is let in, so nothing settles before that either.
        listener.Settled += words => { if (IsCurrent(take) && Settled is { } tell && Repaired(Asked(take, words)) is { Length: > 0 } left) tell(left); };
        listener.Level += level => { if (IsCurrent(take)) Level?.Invoke(level); };
        listener.Ended += why => { if (listener.HandsFree || why == ListenEnd.TooLong) _ = Task.Run(() => EndByItself(take, why)); };
        return take;
    }

    public async Task<string> StopAsync()
    {
        Take? take; TakeWords? words;
        lock (gate) (take, words, late) = (current, current?.Words ?? late, null);
        if (words is null) return "";
        // It has just ended by itself: these are its words, and Finished may come too late to be listened to.
        if (take is null || !words.Claim()) return await words.Given;
        take.Tape?.KeyUp();
        return await End(take) ?? "";
    }

    /// <summary>The owner holds the key in a hands-free take, or was only tapping it.</summary>
    public void Held(bool down)
    {
        lock (gate)
        {
            if (current is not { Failure: null } take || take.Words.Claimed || take.Listener.HandsFree != down) return;
            take.Listener.HandsFree = !down;
            take.Tape?.Held(down);
            if (down) take.Tape?.GoesOn();
        }
    }

    public void Hurry() { lock (gate) current?.Listener.Hurry(); }

    /// <summary>The key is held and the microphone does not work.</summary>
    private void BrokeOff(Take take)
    {
        if (!IsCurrent(take) || take.Words.Claimed) return;
        try { Broke?.Invoke(); } catch (Exception e) { Log.Error("ears", e); }
    }

    /// <summary>Nobody wants the words of this one any more. Under the gate.</summary>
    private void Forget(Take? take)
    {
        if (take is null) return;
        take.Words.Claim();
        take.Words.Give("");
        take.Listener.Cancel();
        Drop(take);
    }

    public void Cancel()
    {
        lock (gate)
        {
            Forget(current);
            (current, late) = (null, null);
            door?.Dispose(); door = null;
            StopMic();
            Write(Interlocked.Exchange(ref lingering, null));
        }
    }

    private void StopMic(Take take) { lock (gate) if (ReferenceEquals(current, take)) StopMic(); }

    private void StopMic()
    {
        mic.Stop();
        if (others is not null) others.Listening = false;
    }

    private bool IsCurrent(Take take) => ReferenceEquals(Volatile.Read(ref current), take);

    private async Task EndByItself(Take take, ListenEnd why)
    {
        bool held;
        lock (gate)
        {
            held = !take.Listener.HandsFree;
            // Under the gate, so that a key that goes down now is either in time or knows that it is not: see Held.
            if (!held && (!ReferenceEquals(current, take) || !take.Words.Claim())) return;
            take.ByItself = !held;
        }
        if (held)
        {
            if (take.Failure is not null) BrokeOff(take);
            // Two minutes with the key held: enough sound. The words come when the owner lets go. After a silence the take goes on.
            else if (why == ListenEnd.TooLong) StopMic(take);
            return;
        }
        if (await End(take) is not { } words) return;
        if (why == ListenEnd.NoSpeech) Log.Info("ears", "nobody spoke");
        try { Finished?.Invoke(words); } catch (Exception e) { Log.Error("ears", e); }
    }

    /// <summary>The words, or null when the take was cancelled or replaced meanwhile: then nobody wants to hear of it.</summary>
    private async Task<string?> End(Take take)
    {
        string? given = null;
        try { return given = await Understand(take); }
        finally { take.Words.Give(given ?? ""); }
    }

    private async Task<string?> Understand(Take take)
    {
        var words = "";
        var (asked, sound) = (Stopwatch.GetElapsedTime(take.Began).TotalMilliseconds, take.Listener.Length.TotalMilliseconds);
        var finish = take.Listener.FinishAsync();
        // The microphone goes off as soon as the last word has come in, also when the recogniser needs longer.
        var heardAll = Task.WhenAny(take.Listener.HeardAll, Task.Delay(Listener.LongestTailMs));
        _ = heardAll.ContinueWith(_ => Rest(take), TaskScheduler.Default);
        if (take.Tape is not null) _ = heardAll.ContinueWith(_ => Task.Delay(TapeTailMs), TaskScheduler.Default).Unwrap().ContinueWith(_ => Enough(take), TaskScheduler.Default);
        try { words = await finish.WaitAsync(TimeSpan.FromSeconds(take.Listener.Length.TotalSeconds + 25)); }
        catch (TimeoutException) { Log.Info("ears", "the recogniser did not answer"); take.Tape?.Ended(TakeEnd.Failed); take.Listener.Cancel(); }
        lock (gate)
        {
            if (!ReferenceEquals(current, take)) return null;
            (current, late) = (null, take.ByItself ? take.Words : null);
            if (words.Length == 0 && take.Failure is null && !take.Open && !take.Woken) takeProblem = NoSound.Why(asked, sound, take.Listener.Loudest, mic.Facts.Bluetooth, Mic.MutedText);
            // Without words the owner may just have been too soft, or have moved away: then nothing is expected next time.
            // What came in without a key never makes the bar lower, or a voice further off could get in after a few.
            var level = words.Length > 0 ? take.Voice?.Owner ?? 0 : 0;
            ownerLevel = take.Open ? Math.Max(ownerLevel, level) : level;
            Quiet(take);
            if (take.Tape is not null && take.Failure is null) lingering = take;
        }
        if (takeProblem is not null) Tell();
        // Whoever holds the key is the owner. A tap may have been one word, and after it anybody could be talking.
        if (words.Length > 0 && !take.Open && !take.Listener.HandsFree) _ = Own?.Learn(take.Sample?.Said(take.Listener.Voiced));
        var given = Repaired(Asked(take, words));
        Linger(take, words, given);
        return given;
    }

    /// <summary>The words as they are given. Those of a pause and those of the end go through here, so that both are the same.</summary>
    private string Repaired(string words)
    {
        try { return NameRepair.Fix(words, Apps(), Scenes(), settings().Words); }
        catch (Exception e) { Log.Error("ears", e); return words; }
    }

    /// <summary>
    /// While takes are kept, the tape hears this much more after Cue stopped listening. A last word that was cut off is then
    /// in the file, and a listener that waits longer can be tried on it. The microphone is on for that second, and only then.
    /// </summary>
    private const int TapeTailMs = 1200;

    private void Rest(Take take) { lock (gate) if (ReferenceEquals(current, take)) Quiet(take); }

    /// <summary>
    /// The tape has had its second, and the recogniser is still not done, as while it loads. The owner was promised a second
    /// and no more, so the tape and the microphone stop here; the words are written beside the sound when they are out.
    /// </summary>
    private void Enough(Take take)
    {
        lock (gate)
        {
            if (!ReferenceEquals(current, take)) return;
            take.Tape?.Seal();
            StopMic();
        }
    }

    /// <summary>
    /// Listening is over. Other programs get their sound back, and the microphone goes off unless a tape wants its tail.
    /// Under the gate.
    /// </summary>
    private void Quiet(Take take)
    {
        if (take.Tape is null || take.Failure is not null) { StopMic(); return; }
        if (others is not null) others.Listening = false;
    }

    /// <summary>The words are out. What goes beside the sound is settled now; the sound is written when its tail is over.</summary>
    private void Linger(Take take, string heard, string given)
    {
        if (take.Tape is not { } tape) return;
        take.About = tape.Note(heard, given, mic.Facts);
        bool waits;
        lock (gate) waits = ReferenceEquals(lingering, take);
        // Not waiting: the microphone failed, or the next take has it already.
        if (!waits) { Write(take); return; }
        _ = Task.Delay(TapeTailMs).ContinueWith(_ =>
        {
            lock (gate)
            {
                if (!ReferenceEquals(lingering, take)) return;
                lingering = null;
                if (current is null) StopMic();
            }
            Settle();
            Write(take);
        }, TaskScheduler.Default);
    }

    /// <summary>The tape takes no more sound and goes to the disk in the background, once.</summary>
    private void Write(Take? take)
    {
        if (take?.Tape is not { } tape) return;
        tape.Seal();
        // Without any sound there is nothing to play again.
        if (Interlocked.Exchange(ref take.About, null) is { } about && !tape.Empty) _ = Takes?.KeepAsync(tape, about);
    }

    private void Drop(Take? take)
    {
        take?.Tape?.Ended(TakeEnd.Cancelled);
        Keep(take, "", "");
    }

    /// <summary>The take is over: its sound goes to the disk in the background, if it was kept at all.</summary>
    private void Keep(Take? take, string heard, string given)
    {
        // Without any sound there is nothing to play again: a window after an answer that the key or Esc closed before anybody was let in.
        if (take?.Tape is { } tape && tape.Close(heard, given, mic.Facts) is { } about && !tape.Empty) _ = Takes?.KeepAsync(tape, about);
    }

    /// <summary>On the listener's thread. Waits for the recogniser when the owner was faster than its loading.</summary>
    private string Decode(float[] sound)
    {
        loaded.Wait(TimeSpan.FromSeconds(20));
        var words = recognizer?.Decode(sound) ?? "";
        Interlocked.Exchange(ref usedAt, Environment.TickCount64);
        return words;
    }

    /// <summary>A check of the microphone's three sounds, with the recogniser of requests and a voice model of its own. Null with the reason. Not on the UI thread.</summary>
    internal (SoundCheck? Check, string? Problem) NewSoundCheck()
    {
        if (Starting) return (null, Loading);
        if (recognizer is null) return (null, Problem ?? NotInstalled);
        if (Listening) return (null, "Cue is listening to a request. Try again when it is done.");
        IVoiceGate gateOfItsOwn = new EnergyGate();
        try { gateOfItsOwn = new OwnGate(new SileroGate(Path.Combine(models.HearingFolder, ModelFiles.Gate))); }
        catch (Exception e) { Log.Error("ears", e); }           // loudness alone does as well, as for a request
        return (new SoundCheck(new CheckMicrophone(() => settings().Microphone), Decode, gateOfItsOwn, settings().MicMode), null);
    }

    /// <summary>The gate of a request together with the model it was made for.</summary>
    private sealed class OwnGate(SileroGate model) : IVoiceGate, IDisposable
    {
        private readonly DoubleGate both = new(model);
        public bool Hear(ReadOnlySpan<float> frame) => both.Hear(frame);
        public void Reset() => both.Reset();
        public void Tapped() => both.Tapped();
        public void Dispose() => model.Dispose();
    }

    // ---- the recogniser -------------------------------------------------------------------------------------------

    private void OnModels()
    {
        if (disposed) return;
        // Removed in the settings, or just downloaded.
        if (recognizer is null || !models.Installed) Load();
    }

    private void Load()
    {
        lock (gate)
        {
            if (!loading.IsCompleted) { loading = loading.ContinueWith(_ => LoadNow(), TaskScheduler.Default); return; }
            loading = Task.Run(LoadNow);
        }
    }

    private void LoadNow()
    {
        if (disposed) return;
        if (!models.Installed)
        {
            Unload();
            loaded.Set();
            Say(NotInstalled);
            return;
        }
        if (recognizer is not null) return;
        loaded.Reset();
        Say(Loading);
        // The native library ends the program when a file is damaged. A note on disk tells the next start that this happened.
        var note = Path.Combine(models.HearingFolder, "loading.txt");
        try
        {
            var before = File.Exists(note) ? File.ReadAllText(note).Length : 0;
            if (before >= 3) { Say(Crashed); loaded.Set(); return; }
            if (before > 0 && !models.Verify(ModelKind.Hearing)) { Say(Broken); loaded.Set(); return; }
            File.WriteAllText(note, new string('x', before + 1));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("ears", e); }

        var clock = Stopwatch.StartNew();
        try
        {
            var made = new Parakeet(models.HearingFolder, Parakeet.Threads(Environment.ProcessorCount));
            made.Decode(new float[2 * Sound.Rate]);         // the first run is slow: better now than on the first request
            try
            {
                var gateModel = new SileroGate(Path.Combine(models.HearingFolder, ModelFiles.Gate));
                // A pretend request, so that the first real one finds everything compiled and warm.
                using (var rehearsal = new Listener(made.Decode, new DoubleGate(gateModel))) rehearsal.Hear(new float[Sound.Rate / 2]);
                NameRepair.Fix("Open cloud. Open my scene scene.", ["Claude"], ["Scene"], settings().Words);
                voices = gateModel;
            }
            catch (Exception e) when (!Native.Missing(e)) { Log.Error("ears", e); }      // loudness alone does as well
            usedAt = Environment.TickCount64;
            recognizer = made;
            Log.Info("ears", $"ready after {clock.ElapsedMilliseconds} ms");
            Say(null);
        }
        catch (Exception e)
        {
            Log.Error("ears", e);
            Say(Native.Missing(e) ? NoRuntime : Broken);
        }
        finally
        {
            loaded.Set();
            try { File.Delete(note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("ears", e); }
        }
    }

    private void Unload()
    {
        var (r, v) = (recognizer, voices);
        (recognizer, voices) = (null, null);
        r?.Dispose();
        v?.Dispose();
    }

    private void Say(string? problem)
    {
        modelProblem = problem;
        Tell();
    }

    private void Tell() { Settle(); try { Changed?.Invoke(); } catch (Exception e) { Log.Error("ears", e); } }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Unwake();
        models.Changed -= OnModels;
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.SessionSwitch -= OnSession;
        Cancel();
        Own?.Dispose();
        mic.Dispose();
        // A decode or the loading may still run on another thread; Dispose of the engines waits for a decode, not longer.
        Task.Run(() => { try { loading.Wait(3000); } catch (AggregateException) { } Unload(); }).Wait(4000);
    }
}
