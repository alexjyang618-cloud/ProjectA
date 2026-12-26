namespace Cue.Core.Voice;

/// <summary>The microphone, open in several modes at once. The checks have one that plays a recording.</summary>
public interface ICheckMicrophone : IDisposable
{
    /// <summary>
    /// Lets go of what was open and opens one stream for each mode, all at the same time. Comes back when each of them gives
    /// sound or cannot, within seconds. It throws nothing but a cancellation.
    /// </summary>
    Task<CheckOpened> OpenAsync(IReadOnlyList<string> modes, CancellationToken stop);
    /// <summary>16 kHz mono sound of one mode, on a thread of its own per mode.</summary>
    event Action<string, ReadOnlySpan<float>>? Heard;
    /// <summary>A stream that worked is gone, with a sentence for the owner.</summary>
    event Action<string>? Broke;
    void Close();
}

/// <param name="Works">The modes that are open now, each as it was asked for and not as a stand-in.</param>
/// <param name="Problem">Why one of the others is not, as a sentence for the owner.</param>
public sealed record CheckOpened(IReadOnlyList<string> Works, string? Problem = null, bool Bluetooth = false);

public enum CheckStage { Opening, Reading, Working }

/// <summary>What the owner sees now. At counts from 1.</summary>
public sealed record CheckStep(CheckStage Stage, string Sentence = "", int At = 0, int Of = 0, string? Note = null);

/// <summary>A verdict, or a problem as a sentence, or neither when the owner stopped it.</summary>
/// <param name="Missing">Modes that this microphone would not open.</param>
public sealed record CheckResult(SoundVerdict? Verdict = null, string? Problem = null, IReadOnlyList<string>? Missing = null);

/// <summary>
/// Finds out in which of the three sounds Cue understands the owner best. The owner reads sentences aloud; each is recorded in
/// all sounds at once where Windows and the driver allow it, so that the very same voice is compared, and otherwise once for
/// each sound. Every recording goes through a <see cref="Listener"/> as a held request does. The sound is only in memory,
/// and only until its sentence has been recognised. Nothing is changed here.
/// </summary>
public sealed class SoundCheck : IDisposable
{
    /// <summary>
    /// Like real requests, and full of what goes wrong: a first word such as "Close" (heard as "Those" or "Pose") and names of
    /// apps. One reading for each sound takes the first three of them.
    /// </summary>
    public static readonly IReadOnlyList<string> Sentences =
    [
        "Close Outlook and open Spotify.",
        "Open Dia and search for flights to Denver.",
        "Close every window except Word.",
        "Set a timer for twenty minutes.",
        "Open Excel and put Chrome on the left.",
        "Close this tab and go back to my notes.",
    ];
    public const int InTurn = 3;

    /// <summary>A pause this long is the end of the sentence. More than in a request: people stop to look at the words.</summary>
    private const int SilenceMs = 1200;
    /// <summary>The key comes up this long after the last word, as it does for somebody who holds it.</summary>
    private const int KeyMs = 400;
    /// <summary>No sentence takes longer; a television never stops.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DecodeLimit = TimeSpan.FromSeconds(40);

    internal const string Nobody = "Cue heard nobody. Look whether the microphone is muted, or choose another one in Settings, then try again.";
    internal const string OneSound = "This microphone opens in one way only, so there is nothing to choose.";
    internal const string Headset = "This is a Bluetooth headset. It prepares the sound itself, so these settings hardly matter. To compare them, choose the laptop's own microphone first.";
    internal const string NotFinished = "The check could not be finished. Try it again. If that does not help, restart Cue.";
    internal const string OnceMore = "Cue heard nobody. Read it aloud once more.";
    internal const string SameAgain = "The same sentence again, for the next sound. Read it in the same way.";
    internal const string SomethingElse = "Cue heard something else. Read it aloud once more.";

    private readonly ICheckMicrophone mic;
    private readonly Func<float[], string> decode;
    private readonly IVoiceGate gate;
    private readonly string current;
    private readonly CancellationTokenSource closed = new();
    private volatile Reading? reading;
    private volatile string? broke;
    private volatile bool open;
    private int used;

    /// <summary>On a worker thread.</summary>
    public event Action<CheckStep>? Stepped;
    /// <summary>0 to 1 while a sentence is read, on a microphone thread.</summary>
    public event Action<double>? Level;

    /// <param name="mic">Belongs to the check from here on, as the gate does.</param>
    /// <param name="decode">The recogniser that requests use.</param>
    /// <param name="current">Settings.MicMode.</param>
    public SoundCheck(ICheckMicrophone mic, Func<float[], string> decode, IVoiceGate gate, string current)
    {
        (this.mic, this.decode, this.gate, this.current) = (mic, decode, gate, current);
        mic.Heard += OnHeard;
        mic.Broke += OnBroke;
    }

    private void OnHeard(string mode, ReadOnlySpan<float> sound) => reading?.Hear(mode, sound);

    private void OnBroke(string why)
    {
        if (!open) return;
        broke = why;
        reading?.End();
    }

    /// <summary>The whole check, once. It throws nothing: every trouble is a sentence in the result.</summary>
    public async Task<CheckResult> RunAsync(CancellationToken stop = default)
    {
        if (Interlocked.Exchange(ref used, 1) != 0) return new(Problem: NotFinished);
        try
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, closed.Token);
            return await Task.Run(() => GoAsync(both.Token), CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return new(); }
        catch (Exception e)
        {
            Log.Error("sound check", e);
            return new(Problem: NotFinished);
        }
        finally
        {
            (open, reading) = (false, null);
            try { mic.Close(); } catch (Exception e) { Log.Error("sound check", e); }
        }
    }

    private async Task<CheckResult> GoAsync(CancellationToken stop)
    {
        Stepped?.Invoke(new(CheckStage.Opening));
        var (modes, together, problem) = await OpenAsync(stop).ConfigureAwait(false);
        if (problem is not null) return new(Problem: problem);

        var heard = modes.ToDictionary(m => m, _ => new List<(string, string)>());
        var plan = Plan(modes, together);
        var anybody = false;
        for (var at = 0; at < plan.Count; at++)
        {
            var (sentence, these) = plan[at];
            if (!together)
            {
                Stepped?.Invoke(new(CheckStage.Opening, sentence, at + 1, plan.Count));
                if (await SwitchAsync(these, stop).ConfigureAwait(false) is { } gone) return new(Problem: gone);
            }
            var note = !together && at % modes.Count > 0 ? SameAgain : null;
            for (var again = false; ; again = true)
            {
                var takes = await RecordAsync(these, new(CheckStage.Reading, sentence, at + 1, plan.Count, note), stop).ConfigureAwait(false);
                if (broke is { } why) return new(Problem: why);
                Stepped?.Invoke(new(CheckStage.Working, sentence, at + 1, plan.Count));
                var words = new List<string>();
                foreach (var (sound, keyUp) in takes) words.Add(await HearAsync(sound, keyUp, stop).ConfigureAwait(false));
                var silent = words.All(w => w.Length == 0);
                if (!again && silent) { note = OnceMore; continue; }
                // Only with all sounds at once is it known that the reading was at fault, and not the sound.
                if (!again && together && words.All(w => Astray(sentence, w))) { note = SomethingElse; continue; }
                if (silent && !anybody) return new(Problem: Nobody);
                anybody |= !silent;
                for (var i = 0; i < these.Count; i++) heard[these[i]].Add((sentence, words[i]));
                break;
            }
        }
        (open, reading) = (false, null);
        mic.Close();
        var scores = modes.Select(m => SoundScore.Of(m, heard[m])).ToList();
        var verdict = SoundVerdict.Of(scores, current);
        Log.Info("sound check", $"{(together ? "all at once" : "one after another")}, words right: {string.Join(", ", scores.Select(s => $"{s.Mode} {s.Right} of {s.Words}"))}; {(verdict.Use is { } use ? "better: " + use : "keeps what it has")}");
        return new(verdict, Missing: [.. MicSounds.All.Except(modes)]);
    }

    /// <summary>Another sentence altogether, or a cough: more than six in ten words wrong.</summary>
    private static bool Astray(string sentence, string heard)
    {
        var want = WordScore.Words(sentence);
        return WordScore.Errors(want, WordScore.Words(heard)) > want.Count * 0.6;
    }

    /// <summary>
    /// Which sentences are read, and in which sounds each is recorded. One after another, all sounds get the same sentences,
    /// and each time another sound comes first: whoever reads a line for the third time reads it differently.
    /// </summary>
    internal static IReadOnlyList<(string Sentence, IReadOnlyList<string> Modes)> Plan(IReadOnlyList<string> modes, bool together) =>
        together ? [.. Sentences.Select(s => (s, modes))]
            : [.. Sentences.Take(InTurn).SelectMany((s, i) => Enumerable.Range(0, modes.Count).Select(n => (s, (IReadOnlyList<string>)[modes[(i + n) % modes.Count]])))];

    /// <summary>
    /// Whether a driver gives three differently prepared streams at the same time is up to the driver. So it is tried. What does
    /// not open beside the others is tried alone: then either the microphone does not have it, or they have to take turns.
    /// </summary>
    private async Task<(IReadOnlyList<string> Modes, bool Together, string? Problem)> OpenAsync(CancellationToken stop)
    {
        var first = await mic.OpenAsync(MicSounds.All, stop).ConfigureAwait(false);
        if (first.Bluetooth) return ([], false, Headset);
        if (first.Works.Count == MicSounds.All.Count) { open = true; return (MicSounds.All, true, null); }
        var works = new List<string>();
        var problem = first.Problem;
        foreach (var mode in MicSounds.All)
        {
            var alone = first.Works.Contains(mode) ? null : await mic.OpenAsync([mode], stop).ConfigureAwait(false);
            if (alone is null || alone.Works.Count > 0) works.Add(mode);
            else problem = alone.Problem ?? problem;
        }
        if (works.Count == 0) return ([], false, problem ?? NotFinished);
        if (works.Count == 1) return ([], false, OneSound);
        if (works.Count < MicSounds.All.Count && (await mic.OpenAsync(works, stop).ConfigureAwait(false)).Works.Count == works.Count) { open = true; return (works, true, null); }
        return (works, false, null);
    }

    /// <summary>One sound after another: the next one. Null when it is open.</summary>
    private async Task<string?> SwitchAsync(IReadOnlyList<string> modes, CancellationToken stop)
    {
        open = false;
        var now = await mic.OpenAsync(modes, stop).ConfigureAwait(false);
        if (now.Works.Count < modes.Count) return now.Problem ?? NotFinished;
        open = true;
        return null;
    }

    private async Task<IReadOnlyList<(float[] Sound, int KeyUp)>> RecordAsync(IReadOnlyList<string> modes, CheckStep step, CancellationToken stop)
    {
        using var now = new Reading(modes, gate, SilenceMs, level => Level?.Invoke(level));
        reading = now;
        try
        {
            Stepped?.Invoke(step);          // only now: whoever begins at once is recorded from the first sound on
            if (broke is null) await now.Over.WaitAsync(Longest, stop).ConfigureAwait(false);
        }
        catch (TimeoutException) { }
        finally { reading = null; }
        return now.Takes(KeyMs * Sound.Rate / 1000);
    }

    /// <summary>
    /// The words of one recording, by the way of a held request. All of the sound comes at once and not as it was spoken: the
    /// listener gives the same words for the same sound, however fast it comes.
    /// </summary>
    private async Task<string> HearAsync(float[] sound, int keyUp, CancellationToken stop)
    {
        try
        {
            Exception? failed = null;
            using var listener = new Listener(clip =>
            {
                // A listener makes do with the words it has. Here that would count against the sound.
                try { return decode(clip); }
                catch (Exception e) { Volatile.Write(ref failed, e); throw; }
            }, gate);
            listener.Hear(sound.AsSpan(0, keyUp));
            var words = listener.FinishAsync();
            listener.Hear(sound.AsSpan(keyUp));
            listener.Hear(new float[Sound.Rate / 2]);           // for a listener that wants more than there is
            var said = await words.WaitAsync(DecodeLimit, stop).ConfigureAwait(false);
            return Volatile.Read(ref failed) is { } e ? throw new InvalidOperationException("The recogniser failed.", e) : said;
        }
        finally { Array.Clear(sound); }
    }

    public void Dispose()
    {
        if (closed.IsCancellationRequested) return;
        closed.Cancel();
        mic.Heard -= OnHeard;
        mic.Broke -= OnBroke;
        mic.Dispose();
        (gate as IDisposable)?.Dispose();
    }

    /// <summary>One reading: the sound of each mode, and the moment at which the owner is done.</summary>
    private sealed class Reading : IDisposable
    {
        private readonly Lock key = new();
        private readonly Dictionary<string, List<float>> sounds;
        private readonly IReadOnlyList<string> modes;
        private readonly Listener watch;
        private readonly TaskCompletionSource over = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool done;

        public Task Over => over.Task;

        public Reading(IReadOnlyList<string> modes, IVoiceGate gate, int silenceMs, Action<double> level)
        {
            this.modes = modes;
            sounds = modes.ToDictionary(m => m, _ => new List<float>(6 * Sound.Rate));
            // The listener of a tap knows when somebody begins and is done. It writes nothing down here.
            watch = new Listener(_ => "", gate, silenceMs, true);
            watch.Level += level;
            watch.Ended += _ => End();
        }

        public void Hear(string mode, ReadOnlySpan<float> sound)
        {
            lock (key)
            {
                if (done || !sounds.TryGetValue(mode, out var all)) return;
                if (all.Count >= Longest.TotalSeconds * Sound.Rate) { End(); return; }
                all.AddRange(sound);
                // Under the lock: the gate goes to the next listener as soon as this one is done.
                if (mode == modes[0]) watch.Hear(sound);
            }
        }

        public void End() => over.TrySetResult();

        /// <summary>
        /// The sound of each mode, and where in it the key would have come up. All streams stop at one moment but do not begin at
        /// one, so places are carried over from the end.
        /// </summary>
        public IReadOnlyList<(float[] Sound, int KeyUp)> Takes(int after)
        {
            lock (key)
            {
                done = true;
                var fromEnd = watch.Voiced is { } v ? Math.Max(0, sounds[modes[0]].Count - v.Last - after) : 0;
                return [.. modes.Select(m => (sounds[m].ToArray(), Math.Max(0, sounds[m].Count - fromEnd)))];
            }
        }

        public void Dispose()
        {
            lock (key)
            {
                done = true;
                foreach (var s in sounds.Values) { System.Runtime.InteropServices.CollectionsMarshal.AsSpan(s).Clear(); s.Clear(); }
            }
            watch.Dispose();
        }
    }
}
