using System.Diagnostics;
using System.IO;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Voice;

/// <summary>
/// Hears the owner: microphone, voice detection and speech recognition, all on this PC. Sound lives in memory for the
/// length of one request and is never written to disk.
/// The recogniser loads in the background (about 2 seconds). A request that starts before it is ready is recorded and
/// understood as soon as it is.
/// </summary>
/// <remarks>Partial, Level, Finished and Changed come on worker threads.</remarks>
public sealed class Ears : IEars, IDisposable
{
    private const string NotInstalled = "Speech is not set up yet. Right-click the Cue icon by the clock to finish that, or type instead.";
    private const string Loading = "Speech recognition is starting. Try again in a few seconds.";
    private const string Broken = "Speech recognition could not start. Right-click the Cue icon by the clock to set it up again.";
    private const string NoRuntime = "Speech recognition does not run on this PC: a part of Cue is missing. Install Cue again.";
    private const string Crashed = "Speech recognition stopped Cue several times, so it is off. Right-click the Cue icon by the clock to set it up again.";

    private sealed class Take(Listener listener)
    {
        public Listener Listener { get; } = listener;
        private int given;
        /// <summary>True for the first one who asks: the words of a take are given once, by StopAsync or by Finished.</summary>
        public bool Claim() => Interlocked.Exchange(ref given, 1) == 0;
        public string? Failure;
    }

    private readonly Func<Settings> settings;
    private readonly SpeechModels models;
    private readonly Mic mic;
    private readonly Lock gate = new();
    private readonly ManualResetEventSlim loaded = new();       // set when loading is over, well or not
    private volatile Parakeet? recognizer;
    private volatile SileroGate? voices;
    private Task loading = Task.CompletedTask;
    private string? modelProblem = Loading, takeProblem, chosenMic;
    private Take? current;
    private volatile bool disposed;

    public event Action<string>? Partial;
    public event Action<double>? Level;
    public event Action<string>? Finished;
    /// <summary><see cref="Ready"/> or <see cref="Problem"/> changed.</summary>
    public event Action? Changed;

    public Ears(Func<Settings> settings, SpeechModels models)
    {
        (this.settings, this.models) = (settings, models);
        Win32.FullSpeed();
        chosenMic = settings().Microphone;
        mic = new Mic(() => chosenMic);
        mic.Changed += Tell;
        models.Changed += OnModels;
        Load();
    }

    public bool Ready => recognizer is not null && mic.Problem is null;

    /// <summary>
    /// Why not ready. Also set, with Ready still true, after a request that gave no words because the microphone sent
    /// nothing at all: worth showing instead of "I didn't hear anything". The next request clears it.
    /// </summary>
    public string? Problem => modelProblem ?? mic.Problem ?? takeProblem;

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
        }
    }

    private Take New(bool handsFree)
    {
        IVoiceGate hearing = voices is { } model ? new DoubleGate(model) : new EnergyGate();
        var listener = new Listener(Decode, hearing, settings().SilenceMs, handsFree);
        var take = new Take(listener);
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
            mic.Stop();
        }
    }

    private void StopMic(Take take) { lock (gate) if (ReferenceEquals(current, take)) mic.Stop(); }

    private bool IsCurrent(Take take) => ReferenceEquals(Volatile.Read(ref current), take);

    private async Task EndByItself(Take take, ListenEnd why)
    {
        if (!take.Listener.HandsFree)
        {
            // A minute with the key held: enough sound. The words come when the owner lets go.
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
            mic.Stop();
        }
        if (takeProblem is not null) Tell();
        return words;
    }

    /// <summary>On the listener's thread. Waits for the recogniser when the owner was faster than its loading.</summary>
    private string Decode(float[] sound)
    {
        loaded.Wait(TimeSpan.FromSeconds(20));
        return recognizer?.Decode(sound) ?? "";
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
                voices = gateModel;
            }
            catch (Exception e) when (!Native.Missing(e)) { Log.Error("ears", e); }      // loudness alone does as well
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
        Cancel();
        mic.Dispose();
        // A decode or the loading may still run on another thread; Dispose of the engines waits for a decode, not longer.
        Task.Run(() => { try { loading.Wait(3000); } catch (AggregateException) { } Unload(); }).Wait(4000);
    }
}
