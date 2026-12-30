using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Cue.Core.Voice;

/// <summary>Why a take ended by itself. Failed: the recogniser stopped working; the words so far are still given.</summary>
public enum ListenEnd { Silence, NoSpeech, TooLong, Failed }

/// <summary>
/// One take: hears 16 kHz mono sound and turns it into words while it is still coming in.
/// The recogniser works on whole recordings, so the sound so far is decoded again and again: about every 400 ms for the
/// live words, and at once in every short pause. So the words are usually ready when the owner lets the key go or the
/// silence after a tap has passed, and only the last bit is ever waited for. A pause never waits for a decode for the live
/// words that is still running: those have a thread of their own, and what comes back too late is thrown away.
/// All times are counted in samples, not on a clock, so a slow computer never ends a take early.
/// Where a take begins, ends and is cut is decided as the sound comes in, never by how far the decoding is. So the last
/// decode always gets the same clip, and one recording always gives the same words, on a slow computer too.
/// </summary>
public sealed class Listener : IDisposable
{
    private const int Frame = VoiceGate.Frame;
    private static int Ms(double ms) => (int)(ms * Sound.Rate / 1000);

    /// <summary>At most this much sound between two decodes for the live words; more on a slow computer.</summary>
    public const int PartialMs = 400;
    /// <summary>A pause this long is decoded at once: it may be the end.</summary>
    public const int PauseMs = 128;
    /// <summary>After the last sound of a voice this much still belongs to it: a soft "s", or the gap before a last "t". Every clip that covers the end stops here.</summary>
    public const int EdgeMs = 128;
    /// <summary>The key often comes up before the last word is over. Recording goes on this long at most, less when it is quiet; longer only for a word that is being said (<see cref="Cutting.RunOnMs"/>).</summary>
    public const int TailMs = 280;
    /// <summary>After <see cref="FinishAsync"/> no take hears longer than this, whatever the microphone does.</summary>
    public const int LongestTailMs = Cutting.UsualRunOnMs + 200;
    /// <summary>
    /// After <see cref="TailMs"/> only the owner keeps the take going, and not a television or a song: as loud as this share of the
    /// owner's loudest in this take, this share of the loudest moment just before the key came up, and this much above the quietest
    /// moments of the take. The gate itself lets in 18 dB below the owner.
    /// </summary>
    private const float OwnerShare = 0.25f, LatelyShare = 0.4f, AboveRoom = 2.5f;
    /// <summary>"Just before": 0.4 s, a word or two.</summary>
    private const int LatelyFrames = 12;
    public const int GiveUpMs = 6000, MostMs = 120_000;
    /// <summary>Hands-free: extra silence after words that want more, such as "what's the weather in".</summary>
    public const int ThinkMs = 900;
    /// <summary>Sound before the first voice that is given to the recogniser. With the key held all of it is the owner's, a soft first word too; more than this is only silence.</summary>
    private const int LeadMs = 640, HeldLeadMs = 1500;
    /// <summary>Longer takes are cut at a pause and the finished part is not decoded again: keeps time and memory level.</summary>
    private const int LongMs = 10_000, LongestMs = 16_000;
    /// <summary>A silence this long in the middle of a take is left out of every clip: the owner was thinking, with the key held.</summary>
    private const int GapMs = 5000;
    /// <summary>The model invents "Yeah." and "Okay." for clips under half a second, so short ones get silence behind them.</summary>
    private const int ShortestMs = 1000;
    /// <summary>Hands-free: whether a silence ends the take depends on the words before it. So long at most the sound after it waits for them, on a slow computer.</summary>
    private const int HoldMs = 10_000;

    private readonly Func<float[], string> decode;
    private readonly IVoiceGate gate;
    private readonly int silenceMs;
    private readonly Cutting cutting;
    private readonly object key = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly TaskCompletionSource<string> final = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource heardAll = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object hearing = new();        // one at a time in Hear and FinishAsync; taken before 'key'
    private readonly float[] frame = new float[Frame];
    private readonly Queue<float[]> waiting = new();    // sound that came before it was known whether the take is over; see Waits
    private bool heldLong;                              // it waited for HoldMs, and does not do so again
    private int inFrame;
    private float loudest = 0.02f;          // for the meter: quiet microphones still move the waveform

    private float[] sound = new float[Ms(8000)];
    private int heard;                      // samples so far
    private readonly List<float> loudness = new();   // per frame
    private uint flags;                     // the gate's answers, newest in bit 0
    private bool speaking, spoke;
    private int voiced;                     // frames with a voice
    private int start = -1;                 // where the first voice began
    private int lastVoice;                  // where the latest voice ended
    private readonly List<int> pauses = new();       // where the clip of each pause ends, for cutting long takes
    private readonly Dictionary<int, string> ready = new();     // the words up to such an end: a cut there needs no decode of its own
    private readonly Queue<(int At, bool Silent)> cuts = new();     // where the take is cut, not decoded yet; silent: nobody spoke in that part
    private int cutAt;                      // the latest cut, or where the take begins
    private bool pauseNoted;

    private int from;                       // the first sample not yet in 'done'
    private string done = "";               // words of finished parts
    private string words = "";              // words from 'from' on, as of the last decode
    private int decodedTo;                  // the last decode covered the sound up to here
    private double decodeMs = 150;          // how long the last decode took
    private bool liveRuns;                  // a decode for the live words is on its way
    private Live? landed;                   // it is back, and the decoding thread has not looked at it yet
    private string shown = "";
    private string settled = "";            // the words of the last pause that was told
    private bool finishing, over, cancelled, closed, handsFree, ended;
    private bool asked;                     // FinishAsync was called: no silence ends the take any more
    private int patientFrom;                // hands-free: from here the owner has GiveUpMs to begin
    private int releasedAt;
    private bool midWord;                   // the key came up while the owner was sounding
    private long releasedTicks, frameTicks; // frameTicks: when the latest sound came in
    private float owner, before, before2;   // the owner's loudest in this take, three frames in a row: a knock is shorter
    private float ownerLine;                // after the key: at least this loud is the owner
    private int lastOwner;                  // where the latest sound as loud as that ended

    /// <summary>The words so far, when they change. On the decoding thread.</summary>
    public event Action<string>? Partial;
    /// <summary>
    /// The owner is silent, and a take that ended now would end with exactly these words. Once for each pause that brought other words. On the
    /// decoding thread, after <see cref="Partial"/>.
    /// </summary>
    public event Action<string>? Settled;
    /// <summary>0 to 1, once per 32 ms of sound. On the thread that calls <see cref="Hear"/>, or on the decoding thread for sound that waited for words.</summary>
    public event Action<double>? Level;
    /// <summary>The take is over by itself: call <see cref="FinishAsync"/> for the words. On the thread that calls <see cref="Hear"/>, or on the decoding thread: for Failed, and for sound that waited for words.</summary>
    public event Action<ListenEnd>? Ended;

    /// <param name="decode">Turns 16 kHz mono sound into words. Called on two threads at a time at most: one for the live words, one for the rest.</param>
    /// <param name="silenceMs">Hands-free: this much silence after speech ends the take.</param>
    /// <param name="cutting">Other settings than live, for the replay.</param>
    public Listener(Func<float[], string> decode, IVoiceGate gate, int silenceMs = 900, bool handsFree = false, Cutting? cutting = null)
    {
        this.cutting = cutting ?? Cutting.Live;
        (this.decode, this.gate, this.silenceMs, this.handsFree) = (decode, gate, Math.Clamp(silenceMs, 300, 5000), handsFree);
        gate.Reset();
        if (handsFree) gate.Tapped();
        new Thread(Work) { IsBackground = true, Name = "Cue words", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>
    /// Can be switched while the take runs. On: a tap turns the take that the key press began into a hands-free one. Off: the owner
    /// holds the key in a hands-free take, and from then on no silence ends it, also not one that has just done so.
    /// </summary>
    public bool HandsFree
    {
        get { lock (key) return handsFree; }
        set
        {
            lock (key)
            {
                handsFree = value;
                if (value) { gate.Tapped(); patientFrom = heard; }
                else if (heard < Ms(MostMs)) ended = false;
            }
        }
    }

    /// <summary>Done when the take needs no more sound: the microphone can go off, also when the words are not ready yet.</summary>
    public Task HeardAll => heardAll.Task;

    public bool Spoke { get { lock (key) return spoke; } }
    /// <summary>The loudest frame so far, to tell a muted microphone from a quiet room.</summary>
    public float Loudest { get { lock (key) return loudness.Count == 0 ? 0 : loudness.Max(); } }
    /// <summary>Where the first voice began and the latest one ended, in samples from the start of the take; null when nobody spoke.</summary>
    public (int First, int Last)? Voiced { get { lock (key) return spoke ? (start, lastVoice) : null; } }
    public TimeSpan Length { get { lock (key) return TimeSpan.FromSeconds((double)heard / Sound.Rate); } }

    /// <summary>The next sound, in any amount.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Hear(ReadOnlySpan<float> samples)
    {
        lock (hearing)
            while (!samples.IsEmpty)
            {
                var take = Math.Min(samples.Length, Frame - inFrame);
                samples[..take].CopyTo(frame.AsSpan(inFrame));
                inFrame += take;
                samples = samples[take..];
                if (inFrame < Frame) return;
                inFrame = 0;
                CatchUp();
                if (waiting.Count == 0 && !Waits()) HearFrame(frame);
                else if (waiting.Count < Ms(MostMs) / Frame) waiting.Enqueue([.. frame]);
                heldLong |= waiting.Count >= Ms(HoldMs) / Frame;
            }
    }

    /// <summary>
    /// Words have come in, so the sound that waited for them is heard now, and not with the next sound from the microphone: that may be a
    /// while, or never when the microphone is gone. On the decoding thread, which holds no lock here.
    /// </summary>
    private void Drain() { lock (hearing) CatchUp(); }

    /// <summary>For tests that feed a recording and look at once: no sound waits for words any more, or the time is over.</summary>
    internal bool CaughtUp(int ms = 5000) => SpinWait.SpinUntil(() => { lock (hearing) return waiting.Count == 0; }, ms);

    /// <summary>The sound that waited, as far as it is wanted now. One at a time.</summary>
    private void CatchUp() { while (waiting.Count > 0 && !Waits()) HearFrame(waiting.Dequeue()); }

    /// <summary>
    /// The next sound may not belong to the take any more. Either a silence has ended it, and nobody has called <see cref="FinishAsync"/> yet; or the silence
    /// is long enough, and the words before it, which can ask for more time, are not there yet. In both cases it waits. Else a slow computer, or one that
    /// gets several seconds at once after "Hey Cue", would end the take at another place than a fast one.
    /// </summary>
    private bool Waits()
    {
        lock (key)
        {
            if (!handsFree || finishing || cancelled || closed) return false;
            if (ended) return true;
            var quiet = heard + Frame - lastVoice;          // with the next sound
            return !asked && spoke && quiet >= Ms(silenceMs) && quiet < Ms(silenceMs + ThinkMs) && !heldLong
                && !(cuts.Count == 0 && (decodedTo >= lastVoice + Ms(EdgeMs) || lastVoice <= from));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void HearFrame(float[] frame)
    {
        lock (key) if (closed || cancelled || over || heard >= Ms(MostMs)) return;
        var level = Sound.Rms(frame);
        var voice = gate.Hear(frame);
        ListenEnd? end = null;
        lock (key)
        {
            if (closed || cancelled || over) return;
            if (heard + Frame > sound.Length) Array.Resize(ref sound, Math.Min(sound.Length * 2, Ms(MostMs) + Frame));
            frame.CopyTo(sound, heard);
            heard += Frame;
            loudness.Add(level);

            // A single frame in a row of quiet ones is a click, not a word.
            flags = (flags << 1) | (voice ? 1u : 0);
            var recent = System.Numerics.BitOperations.PopCount(flags & 0xF);
            speaking = speaking ? recent >= 2 : recent >= 3;
            if (voice && speaking)
            {
                if (spoke && heard - Frame - lastVoice >= Ms(GapMs)) Gap();
                voiced++;
                lastVoice = heard;
                if (!finishing) owner = Math.Max(owner, Math.Min(level, Math.Min(before, before2)));
                if (level >= ownerLine) lastOwner = heard;
                pauseNoted = false;
                if (start < 0)
                {
                    start = Math.Max(0, heard - 4 * Frame);
                    from = cutAt = Math.Max(0, start - Ms(handsFree ? LeadMs : HeldLeadMs));
                }
                spoke = true;
            }
            (before2, before) = (before, level);
            frameTicks = Stopwatch.GetTimestamp();
            var quiet = heard - lastVoice;
            if (spoke && !pauseNoted && quiet >= Ms(260)) { pauseNoted = true; pauses.Add(lastVoice + Ms(EdgeMs)); }
            if (finishing) { if (Over()) Enough(); }
            else if (spoke && quiet == 0) CutLong();        // in silence it may be over, and what is there is decoded already

            if (!finishing && !ended && !asked)
            {
                if (heard >= Ms(MostMs)) end = ListenEnd.TooLong;
                else if (handsFree && !spoke && heard - patientFrom >= Ms(GiveUpMs)) end = ListenEnd.NoSpeech;
                else if (handsFree && spoke && quiet >= Ms(silenceMs) && (quiet >= Ms(silenceMs + ThinkMs) || !HeardText.Unfinished(HeardText.Join(done, words)))) end = ListenEnd.Silence;
                ended = end is not null;
            }
        }
        loudest = Math.Max(level, loudest * 0.998f);
        Level?.Invoke(Sound.Meter(level, loudest / 50, loudest));
        wake.Set();
        if (end is { } why) Ended?.Invoke(why);
    }

    /// <summary>
    /// The take is over. Keep calling <see cref="Hear"/> for a moment: the last word may still be coming in.
    /// Gives the final words, or "" when nothing was said.
    /// </summary>
    public Task<string> FinishAsync()
    {
        lock (hearing)
        {
            lock (key) asked = true;
            CatchUp();              // what waited was said before this; after an end it still waits
            Finish();
            CatchUp();
        }
        wake.Set();
        return final.Task;
    }

    private void Finish()
    {
        lock (key)
        {
            if (!finishing)
            {
                (finishing, releasedAt, releasedTicks) = (true, heard, Stopwatch.GetTimestamp());
                ownerLine = Math.Max(Math.Max(owner * OwnerShare, loudness.TakeLast(LatelyFrames).DefaultIfEmpty().Max() * LatelyShare), Room() * AboveRoom);
                midWord = cutting.RunOnMs > TailMs && spoke && heard == lastVoice && loudness[^1] >= ownerLine;
                lastOwner = heard;
                if (Over()) Enough();
            }
        }
    }

    /// <summary>After <see cref="FinishAsync"/>: waits for no more of the owner's voice. The key is down again, and the next take wants the microphone.</summary>
    public void Hurry()
    {
        lock (key) if (finishing) Enough();
        wake.Set();
    }

    /// <summary>Nothing that comes in from now on belongs to the take. Under the lock.</summary>
    private void Enough() { over = true; heardAll.TrySetResult(); }

    /// <summary>Drops the take. A decode that runs now ends by itself and its words are thrown away.</summary>
    public void Cancel()
    {
        lock (key) cancelled = true;
        wake.Set();
        final.TrySetResult("");
        heardAll.TrySetResult();
    }

    public void Dispose() => Cancel();

    // ---- the decoding thread --------------------------------------------------------------------------------------

    private enum Job { None, Live, Words, Cut, Final, Stop }

    /// <summary>What a decode for the live words gave for the sound between two places, or why it failed.</summary>
    private sealed record Live(int From, int To, string Text, double Ms, Exception? Failed);

    private void Work()
    {
        try
        {
            while (true)
            {
                Job job; float[] clip; int to; Live? live;
                lock (key)
                {
                    (live, landed) = (landed, null);
                    (job, clip, to) = live is null ? Next() : (Job.None, [], 0);
                    if (job == Job.Live) { liveRuns = true; Beside(clip, from, to); }
                }
                if (live is not null) { Landed(live); Drain(); continue; }
                switch (job)
                {
                    case Job.Live: continue;
                    case Job.None: wake.WaitOne(finishing ? 15 : 200); continue;
                    case Job.Stop: return;
                    case Job.Final: End(); return;
                }
                var clock = Stopwatch.StartNew();
                var text = decode(clip);
                var cut = job == Job.Cut;
                lock (key)
                {
                    if (cancelled) return;
                    decodeMs = clock.Elapsed.TotalMilliseconds;
                    if (cut) Cut(to, text);
                }
                if (!cut) Heard(text, to);
                Drain();
            }
        }
        catch (Exception e)
        {
            // The recogniser failed. What was understood so far is better than nothing.
            Log.Error("listen", e);
            string soFar;
            lock (key) soFar = HeardText.Join(done, words);
            final.TrySetResult(soFar);
            Ended?.Invoke(ListenEnd.Failed);
        }
        finally { Close(); }
    }

    /// <summary>The live words on a thread of their own, so that a pause that begins meanwhile is decoded at once. Under the lock.</summary>
    private void Beside(float[] clip, int start, int to) => new Thread(() =>
    {
        var clock = Stopwatch.StartNew();
        Live live;
        try { live = new(start, to, decode(clip), clock.Elapsed.TotalMilliseconds, null); }
        catch (Exception e) { live = new(start, to, "", 0, e); }
        lock (key) (landed, liveRuns) = (live, false);
        wake.Set();
    }) { IsBackground = true, Name = "Cue live words", Priority = ThreadPriority.AboveNormal }.Start();

    private void Landed(Live live)
    {
        if (live.Failed is { } why) ExceptionDispatchInfo.Throw(why);
        lock (key)
        {
            if (cancelled) return;
            decodeMs = live.Ms;
            // A pause was decoded meanwhile and knows more, or the take was cut.
            if (live.From != from || live.To <= decodedTo) return;
        }
        Heard(live.Text, live.To);
    }

    /// <summary>The words from the last cut up to here. On the decoding thread.</summary>
    private void Heard(string text, int to)
    {
        string? pause;
        lock (key)
        {
            if (cancelled) return;
            words = HeardText.Clean(text, voiced * VoiceGate.FrameMs);
            decodedTo = to;
            ready[to] = text;
            if (finishing) return;
            pause = Pause();
            // The model ends every clip like a sentence. The owner is still talking, so no full stop yet.
            text = HeardText.Join(done, words).TrimEnd('.');
            if (text == shown) text = "";
            if (text.Length > 0) shown = text;
        }
        if (text.Length > 0) Partial?.Invoke(text);
        if (pause is not null) Settled?.Invoke(pause);
    }

    /// <summary>What <see cref="End"/> would give now, when the owner is silent and the last decode covered all of their voice. Else null. Under the lock.</summary>
    private string? Pause()
    {
        if (!spoke || cuts.Count > 0 || decodedTo < lastVoice + Ms(EdgeMs) || heard - lastVoice < Ms(PauseMs)) return null;
        var now = HeardText.Join(done, words);
        return now.Length == 0 || now == settled ? null : settled = now;
    }

    /// <summary>What to do now. Called under the lock.</summary>
    private (Job, float[], int) Next()
    {
        if (cancelled) return (Job.Stop, [], 0);
        while (cuts.TryDequeue(out var cut))
        {
            // A part in which nobody spoke has no words, and the recogniser would invent some.
            if (cut.Silent) { Cut(cut.At, ""); continue; }
            if (!ready.TryGetValue(cut.At, out var text)) return (Job.Cut, Clip(from, cut.At), cut.At);
            Cut(cut.At, text);
        }
        // Sound past the edge would only make this clip another one than the last.
        var end = spoke ? Math.Min(heard, lastVoice + Ms(EdgeMs)) : heard;
        if (finishing)
        {
            // Only for a microphone that stopped sending: then nothing more comes that could end the take.
            if (!over && Stopwatch.GetElapsedTime(releasedTicks).TotalMilliseconds is var late && late > TailMs + 200
                && (late > cutting.RunOnMs + 200 || Stopwatch.GetElapsedTime(frameTicks).TotalMilliseconds > 200)) Enough();
            if (!over) return (Job.None, [], 0);
            // After a tap the key was not held while anybody spoke, so faint sound is more likely a television than the owner.
            if (!spoke && (handsFree || !MaybeSpoke())) return (Job.Final, [], 0);
            var covered = spoke ? decodedTo >= end || lastVoice <= from : decodedTo > 0;
            return covered ? (Job.Final, [], 0) : (Job.Words, Clip(from, end), end);
        }
        if (!spoke || lastVoice + Ms(EdgeMs) <= decodedTo || lastVoice <= from) return (Job.None, [], 0);        // nothing new was said
        var quiet = heard - lastVoice;
        if (quiet >= Ms(PauseMs)) return (Job.Words, Clip(from, end), end);
        // In the first moment of silence it waits for the pause: a decode that starts now would only slow down the one that counts.
        if (liveRuns) return (Job.None, [], 0);
        var wait = Math.Max(Ms(PartialMs), Ms(2.5 * decodeMs));
        return quiet == 0 && heard - Math.Max(decodedTo, start) >= wait ? (Job.Live, Clip(from, end), end) : (Job.None, [], 0);
    }

    /// <summary>The part up to here is finished.</summary>
    private void Cut(int to, string text)
    {
        done = HeardText.Join(done, HeardText.Clean(text));
        words = ""; from = decodedTo = to;
        ready.Clear();
    }

    /// <summary>After the key came up: has everything come in that belongs to the take?</summary>
    private bool Over()
    {
        // The sound of the moment the key came up arrives one or two buffers later.
        var after = heard - releasedAt;
        var quiet = heard - lastVoice;
        // The word that was being said is over at its first dip, and from then on everything is as it is without this.
        if (heard - lastOwner >= Ms(cutting.PauseMs)) midWord = false;
        return after >= Ms(midWord ? cutting.RunOnMs : TailMs) || heard >= Ms(MostMs)
            || (spoke ? quiet >= Ms(200) || (after >= Frame && quiet >= Ms(EdgeMs)) : after >= Ms(100));
    }

    /// <summary>How loud the room is without the owner: a steady song or a fan in the gaps between the words.</summary>
    private float Room() => loudness.Count == 0 ? 0 : loudness.Order().ElementAt(loudness.Count / 10);

    private void CutLong()
    {
        if (heard - cutAt <= Ms(LongMs)) return;
        var cut = pauses.LastOrDefault(p => p - cutAt >= Ms(LongMs) / 2);
        if (cut == 0 && heard - cutAt > Ms(LongestMs)) cut = Quietest(cutAt + Ms(LongMs) / 2, heard - Ms(800));
        if (cut == 0) return;
        cuts.Enqueue((cut, false));
        cutAt = cut;
        pauses.Clear();
    }

    /// <summary>
    /// The owner goes on after a long silence. What was said before it is finished, with the words that its pause was decoded
    /// to, and the silence belongs to no clip: the next one begins a little before the voice, as the first one does. Without
    /// this the whole silence would be decoded in front of the next words, piece by piece, while the owner waits.
    /// </summary>
    private void Gap()
    {
        var (end, next) = (lastVoice + Ms(EdgeMs), heard - 4 * Frame - Ms(LeadMs));
        if (next <= Math.Max(end, cutAt)) return;
        if (lastVoice > cutAt) cuts.Enqueue((end, false));
        cuts.Enqueue((next, true));
        cutAt = next;
        pauses.Clear();
    }

    /// <summary>The gate heard nobody, but there was sound well above the room: a whisper or one very short word.</summary>
    private bool MaybeSpoke()
    {
        if (loudness.Count < 8) return false;
        var sorted = loudness.Order().ToArray();
        return sorted[^3] > Math.Max(0.0008f, sorted[sorted.Length / 5] * 4);
    }

    private int Quietest(int low, int high)
    {
        int best = low / Frame;
        for (var i = low / Frame; i < high / Frame && i + 2 < loudness.Count; i++)
            if (loudness[i] + loudness[i + 1] + loudness[i + 2] < loudness[best] + loudness[best + 1] + loudness[best + 2]) best = i;
        return (best + 1) * Frame + Frame / 2;
    }

    private float[] Clip(int a, int b)
    {
        var clip = new float[Math.Max(Ms(cutting.FrontMs) + b - a + Ms(cutting.BehindMs), Ms(ShortestMs))];
        Array.Copy(sound, a, clip, Ms(cutting.FrontMs), b - a);
        return clip;
    }

    private void End()
    {
        string result;
        lock (key)
        {
            result = HeardText.Join(done, words);
            Log.Info("listen", $"{heard / Sound.Rate:0} s heard, words {Stopwatch.GetElapsedTime(releasedTicks).TotalMilliseconds:0} ms after the end, last decode {decodeMs:0} ms");
        }
        final.TrySetResult(result);
    }

    private void Close()
    {
        lock (key) closed = true;
        lock (hearing) waiting.Clear();
        lock (key)
        {
            closed = true;
            Array.Clear(sound);
            sound = [];
        }
        final.TrySetResult("");
        heardAll.TrySetResult();
    }
}
