using System.Diagnostics;

namespace Cue.Core.Voice;

/// <summary>A recording to play again. Without <paramref name="About"/> it is any wave file; Trouble says why there is no sound.</summary>
public sealed record Recording(string Name, float[] Sound, KeptTake? About = null, string? Trouble = null)
{
    /// <summary>What was really said, when somebody wrote it into a .txt beside the sound.</summary>
    public string? Said { get; init; }
}

/// <summary>What came out this time. Places are samples.</summary>
/// <param name="First">Where the first voice began, and where the last one ended; null when nobody was heard.</param>
/// <param name="EndAt">Where the take ended: the key, or the listener's own decision.</param>
/// <param name="Short">The listener wanted more sound than there is and got silence.</param>
/// <param name="LastMs">The decode the last words came from, and how much sound it was given.</param>
public sealed record Replayed(Recording Take, string Heard, TakeEnd End, int EndAt, bool Short, int? First, int? Last, double LastMs, double LastSeconds)
{
    /// <summary>How much sound the listener took after the end of the take, in samples.</summary>
    public int After { get; init; }
    public string? Whole { get; init; }
    public double WholeMs { get; init; }
    public double WholeSeconds { get; init; }
}

/// <summary>
/// Plays a recording through a <see cref="Listener"/> with the same gate as live, so that a change of the listener, the gate or
/// the model can be judged on sound that was really spoken.
/// </summary>
public static class Replay
{
    /// <summary>10 ms, as most microphones hand it over.</summary>
    private const int Piece = Sound.Rate / 100;
    /// <summary>Silence that follows a recording for a listener that wants more. After it the take is ended.</summary>
    private const int HeldMore = 2 * Sound.Rate, HandsFreeMore = 12 * Sound.Rate;
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

    /// <summary>One file, or every .wav in a folder by name. Words, places and rate as they were kept.</summary>
    public static IReadOnlyList<Recording> Load(string path) =>
        [.. (Directory.Exists(path) ? Directory.GetFiles(path, "*.wav").Order(StringComparer.OrdinalIgnoreCase) : (IEnumerable<string>)[path]).Select(One)];

    private static Recording One(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        try
        {
            if (Wav.Read(File.ReadAllBytes(file)) is not { } wav) return new(name, [], Trouble: "not a wave file that Cue can read");
            var sound = wav.Rate == Sound.Rate ? wav.Samples : Resampler.All(wav.Samples, wav.Rate);
            var json = Path.ChangeExtension(file, ".json");
            var said = Path.ChangeExtension(file, ".txt");
            return new(name, sound, File.Exists(json) ? KeptTake.FromJson(File.ReadAllText(json)) : null) { Said = File.Exists(said) ? File.ReadAllText(said).Trim() : null };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(name, [], Trouble: e.Message); }
    }

    /// <summary>
    /// The listener counts sound and not time, except that a decode takes real time, during which more sound comes in, and that
    /// it stops waiting for the tail by the clock when no more sound comes. So time runs as it does live while a decode runs, and
    /// is only skipped while the listener has nothing to do. Then it has at every moment heard as much as it would have, and
    /// the tail comes in faster than the clock allows for: the rules that count samples decide, as they do live.
    /// </summary>
    /// <param name="model">The voice model, or null for loudness alone.</param>
    /// <param name="cutting">Null for the settings of live Cue.</param>
    public static async Task<Replayed> PlayAsync(Recording take, Func<float[], string> decode, IVoiceGate? model, Cutting? cutting = null)
    {
        var about = take.About ?? new KeptTake { KeyUpAt = take.Sound.Length };
        int busy = 0, begun = 0, last = 0;
        double lastMs = 0, lastSeconds = 0;
        var times = new Lock();
        string Decode(float[] clip)
        {
            Interlocked.Increment(ref busy);
            var number = Interlocked.Increment(ref begun);
            var clock = Stopwatch.StartNew();
            try { return decode(clip); }
            finally
            {
                // The last words come from the decode that began last; one for the live words may still run beside it.
                lock (times) if (number > last) (last, lastMs, lastSeconds) = (number, clock.Elapsed.TotalMilliseconds, (double)clip.Length / Sound.Rate);
                Interlocked.Decrement(ref busy);
            }
        }

        IVoiceGate gate = model is null || about.LoudnessOnly ? new EnergyGate() : new DoubleGate(model, about.OwnerLevel);
        using var listener = new Listener(Decode, gate, about.SilenceMs, about.HandsFree, cutting);
        var ended = -1;                                 // a ListenEnd
        listener.Ended += why => Interlocked.CompareExchange(ref ended, (int)why, -1);

        var sound = take.Sound;
        var handsFree = about.HandsFree || about.HandsFreeAt is not null;
        // A take that no key ended and that was not hands-free was cancelled or broke off: its end is as good as the key.
        var keyAt = about.KeyUpAt is { } up ? Math.Min(up, sound.Length) : handsFree ? int.MaxValue : sound.Length;
        var most = sound.Length + (handsFree ? HandsFreeMore : HeldMore);
        var silence = new float[Piece];
        Task<string>? words = null;
        int at = 0, endAt = 0, after = 0, frame = 0;
        var held = false;
        var end = TakeEnd.Key;
        while (true)
        {
            if (about.HandsFreeAt is { } tap && at >= tap && !held && !listener.HandsFree) listener.HandsFree = true;
            if (about.HeldAt is { } hold && at >= hold && !held) { held = true; listener.HandsFree = false; }
            var own = (ListenEnd)Volatile.Read(ref ended);
            if (words is null && ((int)own >= 0 || at >= keyAt || at >= most))
            {
                endAt = at;
                end = own switch { ListenEnd.Silence => TakeEnd.Silence, ListenEnd.NoSpeech => TakeEnd.NoSpeech, ListenEnd.TooLong => TakeEnd.TooLong, ListenEnd.Failed => TakeEnd.Failed, _ => TakeEnd.Key };
                words = listener.FinishAsync();
            }
            if (words is not null && !listener.HeardAll.IsCompleted) after = at - endAt;
            // Live the microphone stays on until the words are there.
            if (words is { IsCompleted: true } || at >= most) break;
            // The key and the tap have to come at their very sample.
            var next = Math.Min(at + Piece, most);
            if (at < sound.Length) next = Math.Min(next, sound.Length);
            if (keyAt > at) next = Math.Min(next, keyAt);
            if (about.HandsFreeAt is { } then && then > at) next = Math.Min(next, then);
            if (about.HeldAt is { } press && press > at) next = Math.Min(next, press);
            listener.Hear(at < sound.Length ? sound.AsSpan(at, next - at) : silence.AsSpan(0, next - at));
            at = next;
            if (at / VoiceGate.Frame == frame) continue;
            frame = at / VoiceGate.Frame;
            // A moment for the listener's thread to see the frame; while it decodes, as long as the frame lasts.
            var clock = Stopwatch.StartNew();
            do Thread.Sleep(1); while (Volatile.Read(ref busy) > 0 && clock.Elapsed.TotalMilliseconds < VoiceGate.FrameMs);
        }
        string heard;
        try { heard = await words!.WaitAsync(Longest).ConfigureAwait(false); }
        catch (TimeoutException) { (heard, end) = ("", TakeEnd.Failed); }
        if ((ListenEnd)Volatile.Read(ref ended) == ListenEnd.Failed) end = TakeEnd.Failed;
        var voiced = listener.Voiced;
        return new(take, heard, end, endAt, endAt > sound.Length, voiced?.First, voiced?.Last, lastMs, lastSeconds) { After = after };
    }

    /// <summary>
    /// All of the sound in one piece with a second of silence on both sides: what the recogniser makes of it when nothing is cut.
    /// Right here and wrong above means that the listener cut badly; wrong in both means that the model does not know better.
    /// </summary>
    public static Replayed WithWhole(Replayed r, Func<float[], string> decode)
    {
        var clip = new float[r.Take.Sound.Length + 2 * Sound.Rate];
        r.Take.Sound.CopyTo(clip, Sound.Rate);
        var clock = Stopwatch.StartNew();
        var words = HeardText.Clean(decode(clip));
        return r with { Whole = words, WholeMs = clock.Elapsed.TotalMilliseconds, WholeSeconds = (double)clip.Length / Sound.Rate };
    }
}
