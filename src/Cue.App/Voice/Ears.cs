using System.Diagnostics;
using System.IO;
using Cue.Core;
using Cue.Core.Voice;
using Microsoft.Win32;

namespace Cue.App.Voice;

/// <summary>
/// Hears the owner: microphone, voice detection and speech recognition, all on this PC. Sound lives in memory for the
/// length of one request and is never written to disk.
/// The recogniser loads in the background (about 2 seconds). A request that starts before it is ready is recorded and
/// understood as soon as it is.
/// </summary>
/// <remarks>Partial, Level, Finished, Voiced and Changed come on worker threads.</remarks>
public sealed class Ears : IEars, IOpenEars, IDisposable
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
        private int given;
        /// <summary>True for the first one who asks: the words of a take are given once, by StopAsync or by Finished.</summary>
        public bool Claim() => Interlocked.Exchange(ref given, 1) == 0;
        public string? Failure;
        /// <summary>Opened after an answer, without a key.</summary>
        public bool Open;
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
    private string? modelProblem = Loading, takeProblem, chosenMic;
    private Take? current;
    private volatile bool disposed;
    private long usedAt;
    private float ownerLevel;           // how loud the owner was in the last request, or 0

    public event Action<string>? Partial;
    public event Action<double>? Level;
    public event Action<string>? Finished;
    public event Action? Voiced;
    /// <summary><see cref="Ready"/> or <see cref="Problem"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Names the owner is likely to say after "open": apps and scenes. A misheard one is put right.</summary>
    internal Func<IReadOnlyList<string>> Apps { get; init; } = () => [];
    internal Func<IReadOnlyList<string>> Scenes { get; init; } = () => [];

    internal Ears(Func<Settings> settings, SpeechModels models, OtherSound? others = null, IMic? mic = null)
    {
        (this.settings, this.models, this.others) = (settings, models, others);
        Win32.FullSpeed();
        chosenMic = settings().Microphone;
        this.mic = mic ?? new Mic(() => chosenMic);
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
        var now = settings().Microphone;
        if (now == chosenMic) return;
        chosenMic = now;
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
            if (handsFree && current is { Failure: null, Listener.HandsFree: false } running) { running.Listener.HandsFree = true; return; }
            current?.Listener.Cancel();
            takeProblem = null;
            Reload();
            var take = New(handsFree);
            current = take;
            mic.Start(take.Listener.Hear, why =>
            {
                // Under the lock: a tap may be turning this very take into a hands-free one.
                bool alone;
                lock (gate) { take.Failure = why; alone = take.Listener.HandsFree; }
                take.Listener.Cancel();
                if (alone) _ = Task.Run(() => EndByItself(take, ListenEnd.Failed));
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
            var take = New(true);
            take.Open = true;
            var door = new OpenMic(take.Voice!, ownerLevel, take.Listener);
            door.Began += () =>
            {
                lock (gate) { if (!ReferenceEquals(current, take)) return; if (others is not null) others.Listening = true; }
                Wake();
                Voiced?.Invoke();
            };
            door.Nobody += () => _ = Task.Run(() => Leave(take));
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
            if (!ReferenceEquals(current, take) || !take.Claim()) return;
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
    private void OnPower(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) Wake(); }
    private void OnSession(object sender, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) Wake(); }

    private Take New(bool handsFree)
    {
        var voice = voices is { } model ? new DoubleGate(model, ownerLevel) : null;
        var listener = new Listener(Decode, voice is null ? new EnergyGate() : voice, settings().SilenceMs, handsFree);
        var take = new Take(listener, voice);
        listener.Partial += words => { if (IsCurrent(take)) Partial?.Invoke(words); };
        listener.Level += level => { if (IsCurrent(take)) Level?.Invoke(level); };
        listener.Ended += why => { if (listener.HandsFree || why == ListenEnd.TooLong) _ = Task.Run(() => EndByItself(take, why)); };
        return take;
    }

    public async Task<string> StopAsync()
    {
        Take? take;
        lock (gate) take = current;
        return take is null || !take.Claim() ? "" : await End(take) ?? "";
    }

    public void Cancel()
    {
        lock (gate)
        {
            current?.Claim();
            current?.Listener.Cancel();
            current = null;
            StopMic();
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
        if (!take.Listener.HandsFree)
        {
            // Two minutes with the key held: enough sound. The words come when the owner lets go.
            StopMic(take);
            return;
        }
        if (!IsCurrent(take) || !take.Claim()) return;
        if (await End(take) is not { } words) return;
        if (why == ListenEnd.NoSpeech) Log.Info("ears", "nobody spoke");
        try { Finished?.Invoke(words); } catch (Exception e) { Log.Error("ears", e); }
    }

    /// <summary>The words, or null when the take was cancelled or replaced meanwhile: then nobody wants to hear of it.</summary>
    private async Task<string?> End(Take take)
    {
        var words = "";
        // The microphone goes off as soon as the last word can have come in, also when the recogniser needs longer.
        _ = Task.Delay(Listener.TailMs + 200).ContinueWith(_ => StopMic(take), TaskScheduler.Default);
        try { words = await take.Listener.FinishAsync().WaitAsync(TimeSpan.FromSeconds(take.Listener.Length.TotalSeconds + 25)); }
        catch (TimeoutException) { Log.Info("ears", "the recogniser did not answer"); take.Listener.Cancel(); }
        lock (gate)
        {
            if (!ReferenceEquals(current, take)) return null;
            current = null;
            if (words.Length == 0 && take.Failure is null && take.Listener.Length.TotalSeconds > 0.6 && take.Listener.Loudest < 1e-5) takeProblem = Mic.MutedText;
            // Without words the owner may just have been too soft, or have moved away: then nothing is expected next time.
            // What came in without a key never makes the bar lower, or a voice further off could get in after a few.
            var level = words.Length > 0 ? take.Voice?.Owner ?? 0 : 0;
            ownerLevel = take.Open ? Math.Max(ownerLevel, level) : level;
            StopMic();
        }
        if (takeProblem is not null) Tell();
        try { return NameRepair.Fix(words, Apps(), Scenes()); }
        catch (Exception e) { Log.Error("ears", e); return words; }
    }

    /// <summary>On the listener's thread. Waits for the recogniser when the owner was faster than its loading.</summary>
    private string Decode(float[] sound)
    {
        loaded.Wait(TimeSpan.FromSeconds(20));
        var words = recognizer?.Decode(sound) ?? "";
        Interlocked.Exchange(ref usedAt, Environment.TickCount64);
        return words;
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
                NameRepair.Fix("Open cloud. Open my scene scene.", ["Claude"], ["Scene"]);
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

    private void Tell() { try { Changed?.Invoke(); } catch (Exception e) { Log.Error("ears", e); } }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        models.Changed -= OnModels;
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.SessionSwitch -= OnSession;
        Cancel();
        mic.Dispose();
        // A decode or the loading may still run on another thread; Dispose of the engines waits for a decode, not longer.
        Task.Run(() => { try { loading.Wait(3000); } catch (AggregateException) { } Unload(); }).Wait(4000);
    }
}
