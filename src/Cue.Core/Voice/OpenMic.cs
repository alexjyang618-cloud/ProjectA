using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>
/// The microphone in the seconds after an answer. Nobody pressed a key, so what it hears may be meant for somebody else, or come
/// out of a loudspeaker. The sound waits here, and only when the owner begins to talk does the <see cref="Listener"/> get it, from
/// a little before the first word. Until then nothing is recognised, shown or kept.
/// </summary>
/// <remarks>
/// It takes a voice for the owner's when it begins while this listens, is about as loud as the owner was the last time, and stands
/// out from whatever sounded before it. A stranger as near and as loud as the owner still passes, unless it is told how to ask whose
/// voice it is ("Only my voice", <see cref="OwnVoice"/>). Then a voice has to pass both.
/// All times are counted in samples, as in the listener.
/// </remarks>
/// <param name="gate">The gate that the listener has too. It has to know the owner (<see cref="DoubleGate.Owner"/>).</param>
/// <param name="owner">How loud the owner was in the last request.</param>
/// <param name="into">Gets the sound once the owner talks.</param>
/// <param name="tape">While takes are kept: gets the same sound as the listener, and nothing before it.</param>
/// <param name="near">How near the voice in a sound is to the owner's, worked out elsewhere: nothing waits for it here. Its answer is null when
/// it cannot tell; then loudness alone decides, as without this.</param>
public sealed class OpenMic(IVoiceGate gate, float owner, Listener into, TakeTape? tape = null, Func<float[], Task<float?>>? near = null)
{
    /// <summary>This long the owner may think about it. Longer would only be more time for others to talk in.</summary>
    public const int OpenMs = 6000;
    /// <summary>
    /// How loud a voice is on average, its pauses left out, against the loudest moment of the owner's last request. The owner is
    /// about 4.5 dB below that in every sentence. Within 6.5 dB it is them at once; within 8 dB when all of the first words say so.
    /// Measured (docs/MEASUREMENTS.md): 1 dB more lets in one of eight who are 10 dB below the owner.
    /// </summary>
    internal static readonly float Sure = Db(-6.5), Near = Db(-8);
    /// <summary>8 dB above what sounded before: over music that is nearly as loud as the owner nobody can tell who talks.</summary>
    internal static readonly float Above = Db(8);
    /// <summary>A voice in the first moment was there before, or is the last of Cue's own.</summary>
    internal const int EarlyMs = 300;
    /// <summary>So much silence, and the next voice is a new one. "And ... send it to Mia" is one, as long as it is not known who says it.</summary>
    internal const int PauseMs = 300, HesitateMs = 700;
    /// <summary>The gate needs this long to know a voice. What sounded meanwhile belongs to the voice and not to the room.</summary>
    private const int LateMs = 200;
    /// <summary>The first words. Whoever is not as loud as the owner by then is somebody else, until the next pause.</summary>
    internal const int WordsMs = 1500;
    /// <summary>Less voice than this says nothing about who it is. A door or a cup is shorter, too.</summary>
    internal const int LeastMs = 250;
    private const int LeadMs = 320;
    /// <summary>
    /// A voice this near to the owner's is the owner's. It is asked again as more was said, because more words tell more, and at the end of
    /// a short phrase. Who is not near enough by the last time is somebody else, until the next pause. Measured (docs/MEASUREMENTS.md).
    /// </summary>
    internal const float Own = 0.38f;
    internal static readonly int[] AskMs = [600, 1000, 1500, 2200];
    /// <summary>"Copy that" may be too short to tell. Said again within this long it belongs to the same voice, and both together tell more.</summary>
    internal const int AgainMs = 2000;
    /// <summary>A PC that is this late with the answer is too busy to be asked: loudness alone decides.</summary>
    internal const int PatienceMs = 1500;

    private static float Db(double db) => (float)Math.Pow(10, db / 20);
    private static int Frames(double ms) => (int)Math.Ceiling(ms / VoiceGate.FrameMs);

    private readonly float[] frame = new float[VoiceGate.Frame];
    private readonly List<float> sound = [], levels = [];
    private int inFrame, count;
    private int began = -1, last;           // the voice that sounds now: its first frame and its latest
    private readonly List<float> voice = []; // how loud it is, frame by frame
    private bool notOwner, open, over;
    private float room;                     // how loud it was before this voice
    private bool loudEnough;                // this voice passed the loudness rule; only with 'near' does it go on waiting
    private int spoken, asked, askedAt;     // frames with this voice in them, how many there were at the latest question, and when that was
    private readonly List<float> theirs = [];   // the sound of this voice
    private Task<float?>? answer;

    /// <summary>The owner talks: from now on the listener hears it. On the thread that calls <see cref="Hear"/>.</summary>
    public event Action? Began;
    /// <summary>Nobody did. On the thread that calls <see cref="Hear"/>.</summary>
    public event Action? Nobody;

    /// <summary>The next sound, in any amount.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Hear(ReadOnlySpan<float> samples)
    {
        while (!samples.IsEmpty)
        {
            if (over) return;
            if (open) { tape?.Hear(samples); into.Hear(samples); return; }
            var take = Math.Min(samples.Length, frame.Length - inFrame);
            samples[..take].CopyTo(frame.AsSpan(inFrame));
            inFrame += take;
            samples = samples[take..];
            if (inFrame < frame.Length) return;
            inFrame = 0;
            HearFrame();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void HearFrame()
    {
        var (level, speaks, now) = (Sound.Rms(frame), gate.Hear(frame), count++);
        sound.AddRange(frame);
        levels.Add(level);
        if (began >= 0 && answer is null && now - last > Frames(notOwner ? PauseMs : loudEnough ? AgainMs : HesitateMs)) (began, notOwner) = (-1, false);
        if (speaks)
        {
            if (began < 0)
            {
                (began, room, notOwner) = (now, Before(now), now < Frames(EarlyMs));
                (loudEnough, spoken, asked) = (false, 0, 0);
                theirs.Clear();
                if (near is not null) theirs.AddRange(sound.GetRange(Math.Max(0, now - Frames(LateMs)) * frame.Length, Math.Min(now, Frames(LateMs)) * frame.Length));
                voice.Clear();
                for (var i = Math.Max(0, now - Frames(LateMs)); i < now; i++) voice.Add(levels[i]);
            }
            last = now;
            spoken++;
            voice.Add(level);
        }
        // What is asked about holds the voice and not the silence in it.
        if (near is not null && began >= 0 && now - last <= Frames(PauseMs) / 2) theirs.AddRange(frame);
        if (loudEnough) { if (Theirs(now)) { Open(); return; } }
        else if (began >= 0 && !notOwner)
        {
            var late = now - began >= Frames(WordsMs);
            // A short one, such as "copy that", is over before that.
            var all = late || now - last == Frames(PauseMs) / 2;
            var (loud, frames) = Loudness();
            if (frames >= Frames(LeastMs) && loud >= room * Above && loud >= owner * (all ? Near : Sure))
            {
                if (near is null) { Open(); return; }
                loudEnough = true;
            }
            else notOwner = late;
        }
        // Whoever has just begun gets to the end of the first words.
        if (count >= Frames(OpenMs) && (began < 0 || notOwner || loudEnough && answer is null && now - last > Frames(HesitateMs))) { over = true; sound.Clear(); Nobody?.Invoke(); }
    }

    /// <summary>Whether this voice is the owner's, once it is loud enough. False as long as that is not known.</summary>
    private bool Theirs(int now)
    {
        if (answer is { } a)
        {
            if (!a.IsCompleted) return now - askedAt > Frames(PatienceMs);
            answer = null;
            var like = a.IsCompletedSuccessfully ? a.Result : null;
            if (like is not { } l || l >= Own) return true;
            notOwner = asked >= Frames(AskMs[^1]);
        }
        if (began < 0 || notOwner) return false;
        // As much was said as for the next question. Or this was a short phrase and is over: then what there is has to do.
        var over = now - last >= Frames(PauseMs) / 2 && spoken > asked;
        if (!over && !AskMs.Any(ms => asked < Frames(ms) && spoken >= Frames(ms))) return false;
        (asked, askedAt) = (spoken, now);
        answer = near!([.. theirs]);
        return false;
    }

    /// <summary>The average of this voice without its pauses, and how many frames that is.</summary>
    private (float Level, int Frames) Loudness()
    {
        var (floor, sum, many) = (voice.Max() * 0.1f, 0.0, 0);
        foreach (var v in voice) if (v > floor) { sum += v * v; many++; }
        return ((float)Math.Sqrt(sum / Math.Max(1, many)), many);
    }

    /// <summary>The loud moments of what sounded before this voice, as far as it was not that voice already.</summary>
    private float Before(int now)
    {
        var before = levels.Take(Math.Max(0, now - Frames(LateMs))).TakeLast(Frames(2000)).Order().ToArray();
        return before.Length == 0 ? 0 : before[(int)((before.Length - 1) * 0.9)];
    }

    private void Open()
    {
        open = true;
        var from = Math.Max(0, (began - Frames(LeadMs)) * frame.Length);
        // First the news, then the words. The listener asks the same gate once more, from the start. Not as after a tap:
        // who this is has been settled here, and the sound before the voice holds its own soft beginning.
        Began?.Invoke();
        gate.Reset();
        // Only from here on is it the owner's: a kept take holds what the listener got, never the room before it.
        tape?.Hear(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sound)[from..]);
        into.Hear(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sound)[from..]);
        sound.Clear();
    }
}
