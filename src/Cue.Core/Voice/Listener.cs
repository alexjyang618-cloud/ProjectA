using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>Why a take ended by itself. Failed: the recogniser stopped working; the words so far are still given.</summary>
public enum ListenEnd { Silence, NoSpeech, TooLong, Failed }

/// <summary>
/// One take: hears 16 kHz mono sound and turns it into words while it is still coming in.
/// The recogniser works on whole recordings, so the sound so far is decoded again and again: about every 400 ms for the
/// live words, and at once in every short pause. So the words are usually ready when the owner lets the key go or the
/// silence after a tap has passed, and only the last bit is ever waited for.
/// All times are counted in samples, not on a clock, so a slow computer never ends a take early.
/// </summary>
public sealed class Listener : IDisposable
{
    private const int Frame = VoiceGate.Frame;
    private static int Ms(double ms) => (int)(ms * Sound.Rate / 1000);

    /// <summary>At most this much sound between two decodes for the live words; more on a slow computer.</summary>
    public const int PartialMs = 400;
    /// <summary>A pause this long is decoded at once: it may be the end.</summary>
    public const int PauseMs = 160;
    /// <summary>After the last sound of a voice this much still belongs to it: a soft "s" or "f".</summary>
    public const int EdgeMs = 64;
    /// <summary>The key often comes up before the last word is over. Recording goes on this long at most, less when it is quiet.</summary>
    public const int TailMs = 250;
    public const int GiveUpMs = 6000, MostMs = 120_000;
    /// <summary>Hands-free: extra silence after words that want more, such as "what's the weather in".</summary>
    public const int ThinkMs = 900;
    /// <summary>Sound before the first voice that is given to the recogniser.</summary>
    private const int LeadMs = 320;
    /// <summary>Longer takes are cut at a pause and the finished part is not decoded again: keeps time and memory level.</summary>
    private const int LongMs = 10_000, LongestMs = 16_000;
    /// <summary>The model invents "Yeah." and "Okay." for clips under half a second, so short ones get silence behind them.</summary>
    private const int ShortestMs = 1000;

    private readonly Func<float[], string> decode;
    private readonly IVoiceGate gate;
    private readonly int silenceMs;
    private readonly object key = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly TaskCompletionSource<string> final = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly float[] frame = new float[Frame];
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
    private readonly List<int> pauses = new();       // middles of pauses, for cutting long takes
    private bool pauseNoted;

    private int from;                       // the first sample not yet in 'done'
    private string done = "";               // words of finished parts
    private string words = "";              // words from 'from' on, as of the last decode
    private int decodedTo;                  // the last decode covered the sound up to here
    private double decodeMs = 150;          // how long the last decode took
    private string shown = "";
    private bool finishing, cancelled, closed, handsFree, ended;
    private int releasedAt;
    private long releasedTicks;

    /// <summary>The words so far, when they change. On the decoding thread.</summary>
    public event Action<string>? Partial;
    /// <summary>0 to 1, once per 32 ms of sound. On the thread that calls <see cref="Hear"/>.</summary>
    public event Action<double>? Level;
    /// <summary>The take is over by itself: call <see cref="FinishAsync"/> for the words. On the thread that calls <see cref="Hear"/>, or the decoding thread for Failed.</summary>
    public event Action<ListenEnd>? Ended;

    /// <param name="decode">Turns 16 kHz mono sound into words. Called on one thread at a time.</param>
    /// <param name="silenceMs">Hands-free: this much silence after speech ends the take.</param>
    public Listener(Func<float[], string> decode, IVoiceGate gate, int silenceMs = 900, bool handsFree = false)
    {
        (this.decode, this.gate, this.silenceMs, this.handsFree) = (decode, gate, Math.Clamp(silenceMs, 300, 5000), handsFree);
        gate.Reset();
        new Thread(Work) { IsBackground = true, Name = "Cue words", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>Can be switched on while the take runs: a tap turns the take that the key press began into a hands-free one.</summary>
    public bool HandsFree
    {
        get { lock (key) return handsFree; }
        set { lock (key) handsFree = value; }
    }

    public bool Spoke { get { lock (key) return spoke; } }
    /// <summary>The loudest frame so far, to tell a muted microphone from a quiet room.</summary>
    public float Loudest { get { lock (key) return loudness.Count == 0 ? 0 : loudness.Max(); } }
    public TimeSpan Length { get { lock (key) return TimeSpan.FromSeconds((double)heard / Sound.Rate); } }

    /// <summary>The next sound, in any amount.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Hear(ReadOnlySpan<float> samples)
    {
        while (!samples.IsEmpty)
        {
            var take = Math.Min(samples.Length, Frame - inFrame);
            samples[..take].CopyTo(frame.AsSpan(inFrame));
            inFrame += take;
            samples = samples[take..];
            if (inFrame < Frame) return;
            inFrame = 0;
            HearFrame();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void HearFrame()
    {
        lock (key) if (closed || cancelled || heard >= Ms(MostMs)) return;
        var level = Sound.Rms(frame);
        var voice = gate.Hear(frame);
        ListenEnd? end = null;
        lock (key)
        {
            if (closed || cancelled) return;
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
                voiced++;
                lastVoice = heard;
                pauseNoted = false;
                if (start < 0) start = Math.Max(0, heard - 4 * Frame);
                spoke = true;
            }
            var quiet = heard - lastVoice;
            if (spoke && !pauseNoted && quiet >= Ms(260)) { pauseNoted = true; pauses.Add(lastVoice + quiet / 2); }

            if (!finishing && !ended)
            {
                if (heard >= Ms(MostMs)) end = ListenEnd.TooLong;
                else if (handsFree && !spoke && heard >= Ms(GiveUpMs)) end = ListenEnd.NoSpeech;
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
        lock (key)
        {
            if (!finishing) { finishing = true; releasedAt = heard; releasedTicks = Stopwatch.GetTimestamp(); }
        }
        wake.Set();
        return final.Task;
    }

    /// <summary>Drops the take. A decode that runs now ends by itself and its words are thrown away.</summary>
    public void Cancel()
    {
        lock (key) cancelled = true;
        wake.Set();
        final.TrySetResult("");
    }

    public void Dispose() => Cancel();

    // ---- the decoding thread --------------------------------------------------------------------------------------

    private enum Job { None, Words, Cut, Final, Stop }

    private void Work()
    {
        try
        {
            while (true)
            {
                Job job; float[] clip; int to;
                lock (key) (job, clip, to) = Next();
                switch (job)
                {
                    case Job.None: wake.WaitOne(finishing ? 15 : 200); continue;
                    case Job.Stop: return;
                    case Job.Final: End(); return;
                }
                var clock = Stopwatch.StartNew();
                var text = decode(clip);
                lock (key)
                {
                    if (cancelled) return;
                    decodeMs = clock.Elapsed.TotalMilliseconds;
                    if (job == Job.Cut)
                    {
                        done = HeardText.Join(done, HeardText.Clean(text));
                        words = ""; from = to; decodedTo = to;
                        pauses.RemoveAll(p => p <= to);
                        continue;
                    }
                    words = HeardText.Clean(text, voiced * VoiceGate.FrameMs);
                    decodedTo = to;
                    if (finishing) continue;
                    // The model ends every clip like a sentence. The owner is still talking, so no full stop yet.
                    text = HeardText.Join(done, words).TrimEnd('.');
                    if (text.Length == 0 || text == shown) continue;
                    shown = text;
                }
                Partial?.Invoke(text);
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

    /// <summary>What to do now. Called under the lock.</summary>
    private (Job, float[], int) Next()
    {
        if (cancelled) return (Job.Stop, [], 0);
        var quiet = heard - lastVoice;
        if (finishing)
        {
            // The sound of the moment the key came up arrives one or two buffers later.
            var after = heard - releasedAt;
            var over = after >= Ms(TailMs) || heard >= Ms(MostMs) || Stopwatch.GetElapsedTime(releasedTicks).TotalMilliseconds > TailMs + 200
                || (spoke ? quiet >= Ms(200) || (after >= Frame && quiet >= Ms(EdgeMs)) : after >= Ms(100));
            if (!over) return (Job.None, [], 0);
            // After a tap the key was not held while anybody spoke, so faint sound is more likely a television than the owner.
            if (!spoke && (handsFree || !MaybeSpoke())) return (Job.Final, [], 0);
            var covered = spoke ? decodedTo >= Math.Min(heard, lastVoice + Ms(EdgeMs)) || lastVoice <= from : decodedTo > 0;
            return covered ? (Job.Final, [], 0) : (Job.Words, Clip(from, heard), heard);
        }
        if (!spoke) return (Job.None, [], 0);

        if (heard - from > Ms(LongMs))
        {
            var cut = pauses.LastOrDefault(p => p - from >= Ms(LongMs) / 2);
            if (cut == 0 && heard - from > Ms(LongestMs)) cut = Quietest(from + Ms(LongMs) / 2, heard - Ms(800));
            if (cut > 0) return (Job.Cut, Clip(from, cut), cut);
        }
        if (lastVoice + Ms(EdgeMs) <= decodedTo) return (Job.None, [], 0);        // nothing new was said
        var wait = Math.Max(Ms(PartialMs), Ms(2.5 * decodeMs));
        var due = heard - Math.Max(decodedTo, start) >= wait;
        var paused = quiet >= Ms(PauseMs) && decodedTo < lastVoice + Ms(EdgeMs);
        return due || paused ? (Job.Words, Clip(from, heard), heard) : (Job.None, [], 0);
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
        // Long silence before the first word only costs time.
        if (a == 0 && start > Ms(LeadMs)) a = start - Ms(LeadMs);
        var clip = new float[Math.Max(b - a, Ms(ShortestMs))];
        Array.Copy(sound, a, clip, 0, b - a);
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
        lock (key)
        {
            closed = true;
            Array.Clear(sound);
            sound = [];
        }
        final.TrySetResult("");
    }
}
