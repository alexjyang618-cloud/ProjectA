using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>The small model that listens for the phrase, loaded.</summary>
public interface IPhraseModel : IDisposable
{
    /// <summary>One pair of ears on it, for one stretch of sound. Several do not disturb each other.</summary>
    IPhraseEar Listen();
}

public interface IPhraseEar : IDisposable
{
    /// <summary>The next sound, 16 kHz mono. True when the phrase was in what came lately. Takes a while: never on the microphone's thread.</summary>
    bool Hear(float[] sound);
}

/// <summary>
/// The microphone while Cue waits for "Hey Cue". The sound stays here, a few seconds of it and in memory only. The small model listens to
/// all of it; when it thinks that it heard the phrase, the big recogniser reads the last moment again, and only when that says so too does the sound
/// go on, from the end of the phrase, as if the owner had tapped the key right after it.
/// </summary>
/// <remarks>
/// <see cref="Hear"/> only copies: it runs on the microphone's thread. <see cref="Work"/> does what takes time and runs on a thread of its own. Where the
/// phrase ends and which sound comes next is counted in samples, and each look of the big recogniser gets the same piece of the sound however late it comes,
/// never "all there is by now". So a slow PC wakes later, at the same place, and loses nothing. When it is so late that the sound of the phrase is gone, it
/// does not wake at all.
/// </remarks>
/// <param name="read">The big recogniser: the pieces of the words in a sound.</param>
/// <param name="open">The phrase was heard. Gives the one who gets the sound from here on, or null when nobody wants it any more. On the microphone's thread.</param>
/// <param name="near">"Only my voice": how near the voice in a sound is to the owner's, or null when it cannot tell. See <see cref="OwnVoice.Ask"/>.</param>
/// <param name="calm">Asked once more before anything happens: false in a call, for example. On the thread of <see cref="Work"/>.</param>
public sealed class WakeDoor(IPhraseModel model, Func<float[], IReadOnlyList<HeardPiece>> read, Func<WakeDoor, Action<ReadOnlySpan<float>>?> open,
    Func<float[], Task<float?>>? near = null, Func<bool>? calm = null) : IDisposable
{
    private static int Ms(double ms) => (int)(ms * Sound.Rate / 1000);

    /// <summary>What is kept: the longest look back, and what comes in while a slow PC thinks about it. Three looks of 2 s each and three questions about the voice fit.</summary>
    internal const int KeptMs = 15_000;
    /// <summary>The small model gets the sound in pieces of this length.</summary>
    internal const int PieceMs = 100;
    /// <summary>When it is this far behind, it leaves out what it did not get to. Old sound is not worth a late answer.</summary>
    internal const int BehindMs = 8000;
    /// <summary>What the big recogniser reads: the phrase is about 0.8 s long, and the small model says so 0.3 to 0.6 s after it.</summary>
    internal const int LookMs = 1800;
    /// <summary>When the big recogniser says no, it is asked once more, with this much more sound.</summary>
    internal const int AgainMs = 400;
    /// <summary>The phrase is not longer than this.</summary>
    internal const int AloneMs = 1300;
    /// <summary>The first moment does not count: it may be the end of a sound of Cue's own.</summary>
    internal const int EarlyMs = 300;
    /// <summary>In a silent room the small model sleeps. When something sounds it gets this much from before it.</summary>
    internal const int LeadMs = 1000;
    /// <summary>What the voice gate of the take and the recogniser get from before the phrase.</summary>
    internal const int RunInMs = 600;
    /// <summary>So long after the last sound it goes on listening: it says what it heard a little later.</summary>
    internal const int AfterMs = 1200;
    /// <summary>Whose voice it is: the phrase alone is short, so whoever is refused is asked about again when they go on talking.</summary>
    internal static readonly int[] MoreMs = [0, 700, 1400];
    internal const int PatienceMs = 1500;

    private readonly Lock gate = new();
    private readonly float[] kept = new float[Ms(KeptMs)];
    private long heard;                     // samples so far; under the gate
    private long? from;                     // the phrase was heard, and the sound goes on from here; under the gate
    private volatile bool over;
    private Action<ReadOnlySpan<float>>? into;      // only the microphone's thread

    // Only Work touches these.
    private readonly EnergyGate loud = new(eager: true);
    private IPhraseEar? ear;
    private long fed, sounded = long.MinValue / 2;
    private float quietest = 1;
    /// <summary>The small model spoke up at the first, and at the second the big one is asked once more. The third: it was the phrase, but where it ends is not sure.</summary>
    private (long Hit, long Again, Found? Phrase)? unsure;
    private volatile float[] phrase = [], opening = [];

    /// <summary>In samples. Settled: the end is known. Doubt: see <see cref="PhraseAt"/>; it counts only when a second look says it again.</summary>
    private readonly record struct Found(long From, long To, bool Settled, bool Doubt = false);

    /// <summary>There is new sound for <see cref="Work"/>.</summary>
    public AutoResetEvent News { get; } = new(false);
    /// <summary>Closed, or opened: <see cref="Work"/> has nothing more to do.</summary>
    public bool Done => over;
    /// <summary>For the log: how often the small model spoke up, and how often the second check said no.</summary>
    public int Hits { get; private set; }
    public int Refused { get; private set; }
    /// <summary>How loud the phrase was, measured as <see cref="DoubleGate.Owner"/> is: who said it also says the request, from the same place.</summary>
    public float Loudness { get; private set; }

    /// <summary>The next sound, in any amount. Never waits for a model.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Hear(ReadOnlySpan<float> samples)
    {
        if (into is { } on) { on(samples); return; }
        if (over) return;
        long? start;
        bool news;
        lock (gate)
        {
            var before = heard / Ms(PieceMs);
            Keep(samples);
            (start, news) = (from, heard / Ms(PieceMs) != before);
        }
        // Not for every buffer of the microphone: a hundred times a second would keep the processor from resting.
        if (start is not { } s) { if (news) News.Set(); return; }
        over = true;
        News.Set();
        into = open(this);
        if (into is not { } next) { phrase = []; return; }
        // A second or two in one go: about ten milliseconds of the voice gate, and the microphone holds two hundred.
        var sound = Copy(s, heard);
        opening = sound[..Math.Min(sound.Length, 160)];
        next(sound);
        Array.Clear(kept);
    }

    /// <summary>Under the gate.</summary>
    private void Keep(ReadOnlySpan<float> samples)
    {
        while (!samples.IsEmpty)
        {
            var at = (int)(heard % kept.Length);
            var many = Math.Min(samples.Length, kept.Length - at);
            samples[..many].CopyTo(kept.AsSpan(at));
            heard += many;
            samples = samples[many..];
        }
    }

    /// <summary>The oldest sound that is still there. Under the gate.</summary>
    private long Oldest => Math.Max(0, heard - kept.Length);

    /// <summary>The sound from one place to another, or null when some of it is gone: the rest would be taken for something it is not.</summary>
    private float[]? Whole(long a, long b) { lock (gate) return a < Oldest || b > heard ? null : Copy(a, b); }

    /// <summary>The sound from one place to another, as far as it is still there.</summary>
    private float[] Copy(long a, long b)
    {
        lock (gate)
        {
            a = Math.Max(Oldest, a);
            b = Math.Max(a, Math.Min(b, heard));
            var sound = new float[b - a];
            var at = (int)(a % kept.Length);
            var first = Math.Min(sound.Length, kept.Length - at);
            kept.AsSpan(at, first).CopyTo(sound);
            kept.AsSpan(0, sound.Length - first).CopyTo(sound.AsSpan(first));
            return sound;
        }
    }

    private long Heard { get { lock (gate) return heard; } }

    /// <summary>Listens to what has come in since the last time. On a thread of its own, never two at once.</summary>
    public void Work()
    {
        while (!over)
        {
            var now = Heard;
            if (now - fed > Ms(BehindMs)) { Deafen(); unsure = null; fed = (now - Ms(LeadMs)) / Ms(PieceMs) * Ms(PieceMs); }
            if (now - fed < Ms(PieceMs)) return;
            var piece = Copy(fed, fed + Ms(PieceMs));
            fed += piece.Length;
            if (fed <= Ms(EarlyMs)) continue;
            if (Sounds(piece)) sounded = fed;
            if (unsure is { } u && fed >= u.Again)
            {
                unsure = null;
                if (Take(Check(u.Hit, u.Again) ?? u.Phrase ?? Twice(u.Hit, u.Again))) return;
                if (over) return;
                Refused++;
            }
            // Nothing sounds, as in a room with nobody in it: the model rests, and that is most of the day.
            if (fed - sounded > Ms(AfterMs)) { Deafen(); continue; }
            if (ear is null)
            {
                ear = model.Listen();
                piece = Copy(Math.Max(Ms(EarlyMs), fed - Ms(PieceMs + LeadMs)), fed);
            }
            if (!ear.Hear(piece)) continue;
            Hits++;
            var found = Check(fed, fed);
            if (found is { Settled: true, Doubt: false } && Take(found) || over) return;
            // It often speaks up before the name is quite over, and with a little more of it the big one knows better.
            if (found is not { Settled: true, Doubt: false }) unsure ??= (fed, fed + Ms(AgainMs), found is { Doubt: true } ? null : found);
            else Refused++;
        }
    }

    /// <summary>The words were the phrase. True: nothing else is against it, and the sound goes on from its end.</summary>
    private bool Take(Found? found)
    {
        if (found is not { } f || calm?.Invoke() == false || !Owners(f)) return false;
        lock (gate)
        {
            // Too late: the beginning is gone, and the next to go is the request.
            if (Whole(Math.Max(0, f.From - Ms(RunInMs)), f.To) is not { } before) return false;
            (Loudness, phrase) = (Loudest(Copy(f.From, f.To)), before);
            from = f.To;
        }
        return true;
    }

    /// <summary>
    /// The gate of the take hears the phrase first. Who goes on without a pause is known as a voice from the first word on then; a gate that starts in the
    /// middle of a voice takes it for the sound of the room, and can miss a short request.
    /// </summary>
    public void Prime(IVoiceGate gate)
    {
        for (var i = 0; i + VoiceGate.Frame <= phrase.Length; i += VoiceGate.Frame) gate.Hear(phrase.AsSpan(i, VoiceGate.Frame));
    }

    /// <summary>
    /// The words of a clip of the take. When the clip begins where the phrase ended, the recogniser hears the phrase too, and it is taken off the words: cut
    /// out of the middle of a voice, "what time is it" loses its first word, and "open" gets a "you" from the end of the name.
    /// </summary>
    public string Words(float[] clip)
    {
        var from = Ms(FrontMs);
        if (opening.Length == 0 || clip.Length < from + opening.Length || !clip.AsSpan(from, opening.Length).SequenceEqual(opening)) return Text(read(clip));
        var whole = new float[clip.Length + phrase.Length];
        phrase.CopyTo(whole, from);
        clip.AsSpan(from).CopyTo(whole.AsSpan(from + phrase.Length));
        var pieces = read(whole);
        if (WakePhrase.After(pieces) is { } words) return words;
        // It is there, only written in a way nobody has seen yet.
        return WakePhrase.From(pieces, (from + phrase.Length) / (float)Sound.Rate - WakePhrase.Before) is { Length: > 0 } late ? late : Text(read(clip));
    }

    private static string Text(IReadOnlyList<HeardPiece> pieces) => string.Concat(pieces.Select(p => p.Text)).Trim();

    /// <summary>Anything at all above the quiet of the room. The gate that looks for voices would miss a soft beginning, and here a mistake costs only a little work.</summary>
    private bool Sounds(float[] piece)
    {
        var yes = false;
        for (var i = 0; i + VoiceGate.Frame <= piece.Length; i += VoiceGate.Frame) yes |= loud.Hear(piece.AsSpan(i, VoiceGate.Frame));
        // In steady noise the gate gets used to a voice that never pauses. As loud as that and it still counts.
        var level = Sound.Rms(piece);
        quietest = Math.Min(Math.Max(level, 0.0001f), quietest * 1.01f);
        return yes || level > Math.Max(0.0004f, quietest * 2);
    }

    private void Deafen() { ear?.Dispose(); ear = null; }

    /// <summary>The second check: the phrase in the sound up to a place, as far as the big recogniser knows it, or null when that was something else.</summary>
    private Found? Check(long hit, long end)
    {
        var first = Math.Max(0, Math.Max(hit - Ms(LookMs), Ms(EarlyMs)));
        if (Whole(first, end) is not { } look) return null;
        if (WakePhrase.Find(read(Between(look))) is not { } at) return null;
        int In(float seconds) => Math.Clamp((int)(seconds * Sound.Rate) - Ms(FrontMs), 0, look.Length);
        var (from, name, to) = (In(at.From - 0.1f), In(at.Name), In(at.To));
        if (at.Followed) return new(first + from, first + to, true, at.Doubt);
        // Nothing came after it, or not yet. Then it ends where the voice falls silent, and the rest of a long "Cuuue" is no request.
        var quiet = Quiet(look, from, name + Ms(WakePhrase.ShortestName * 1000));
        return new(first + from, first + (quiet ?? to), quiet is not null, at.Doubt);
    }

    /// <summary>
    /// The last word on a phrase that was said alone. The recogniser is made for sentences, and of these two short words it often makes nothing, or "Thank
    /// you". The same sound twice, one after the other, is more to go by.
    /// </summary>
    private Found? Twice(long hit, long end)
    {
        var first = Math.Max(0, Math.Max(hit - Ms(LookMs), Ms(EarlyMs)));
        if (Whole(first, end) is not { } look) return null;
        const int step = VoiceGate.Frame / 2;
        // A voice is what stands out of the room, and the room is not always silent.
        var levels = new float[look.Length / step];
        for (var i = 0; i < levels.Length; i++) levels[i] = Sound.Rms(look.AsSpan(i * step, step));
        if (levels.Length == 0) return null;
        var (most, room) = (Loudest(look), levels.Order().ElementAt(levels.Length / 5));
        var line = Math.Max(most * 0.12f, Math.Min(room * 2, most * 0.4f));
        int from = -1, to = 0;
        for (var i = 0; i < levels.Length; i++) if (levels[i] > line) { if (from < 0) from = i * step; to = (i + 1) * step; }
        // More than the phrase was said, or it goes on.
        if (from < 0 || to - from > Ms(AloneMs) || look.Length - to < Ms(100)) return null;
        var said = look[Math.Max(0, from - Ms(50))..Math.Min(look.Length, to + Ms(100))];
        float[] twice = [.. said, .. new float[Ms(250)], .. said];
        // Only the phrase and nothing behind it: "hey, cute dog" said twice can read like "hake you dog".
        return WakePhrase.After(read(Between(twice))) is { } rest && WakePhrase.Echo(rest) ? new(first + from, first + to, true) : null;
    }

    /// <summary>Where a voice falls silent, or null when it does not.</summary>
    private static int? Quiet(float[] sound, int from, int after)
    {
        const int step = VoiceGate.Frame / 2;
        var line = Loudest(sound[from..Math.Min(sound.Length, after)]) * 0.12f;
        var low = 0;
        for (var i = after; i + step <= sound.Length; i += step)
        {
            low = Sound.Rms(sound.AsSpan(i, step)) <= line ? low + 1 : 0;
            if (low == 4) return i - 2 * step;
        }
        return null;
    }

    private static float Loudest(float[] sound)
    {
        float most = 0, a = 0, b = 0;
        for (var i = 0; i + VoiceGate.Frame <= sound.Length; i += VoiceGate.Frame)
        {
            var level = Sound.Rms(sound.AsSpan(i, VoiceGate.Frame));
            most = Math.Max(most, Math.Min(level, Math.Min(a, b)));
            (a, b) = (b, level);
        }
        return most;
    }

    private const int FrontMs = 500, TailMs = 320;

    /// <summary>With silence on both sides, as every clip of the listener has it: the recogniser needs a run-in.</summary>
    private static float[] Between(float[] sound)
    {
        var clip = new float[Ms(FrontMs) + sound.Length + Ms(TailMs)];
        sound.CopyTo(clip, Ms(FrontMs));
        return clip;
    }

    private bool Owners(Found found)
    {
        if (near is null) return true;
        var (first, end) = (found.From, found.To);
        foreach (var more in MoreMs)
        {
            var until = end + Ms(more);
            // On the clock as well: a microphone that stopped sending must not hold this up.
            for (var waited = 0; Heard < until && waited < more + 500 && !over; waited += 50) Thread.Sleep(50);
            if (over || Heard < until) return false;
            // They said nothing more, so there is nothing more to ask about.
            if (more > 0 && Sound.Rms(Copy(until - Ms(500), until)) < Sound.Rms(Copy(first, end)) * 0.2f) return false;
            var asked = near(Copy(first, until));
            // A PC that is too busy, or a voice that cannot be told: as without this.
            if (!asked.Wait(PatienceMs) || asked.Result is not { } like || like >= OpenMic.Own) return true;
        }
        return false;
    }

    public void Dispose()
    {
        over = true;
        News.Set();
    }

    /// <summary>The thread of <see cref="Work"/> has ended. Nothing of the sound stays, unless it is about to go on.</summary>
    public void Clear() { Deafen(); lock (gate) if (from is null) Array.Clear(kept); }
}
