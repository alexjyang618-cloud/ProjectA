using System.Diagnostics;

namespace Cue.Core.Voice;

/// <summary>
/// Holds the whole sound of one take in memory, with what happened when, until the take is over. Made only while the
/// owner keeps takes. Any thread may call it; nothing here waits for a disk.
/// </summary>
public sealed class TakeTape(bool handsFree, int silenceMs, string micMode, float ownerLevel, bool loudnessOnly)
{
    /// <summary>A little more than the longest take, for the tail.</summary>
    private const int Most = (Listener.MostMs / 1000 + 5) * Sound.Rate;

    private readonly Lock gate = new();
    private readonly DateTimeOffset when = DateTimeOffset.Now;
    private readonly long started = Stopwatch.GetTimestamp();
    private readonly List<float[]> blocks = [];         // a second each: nothing is ever copied while the microphone waits
    private int count;
    private int? handsFreeAt, heldAt, keyUpAt, firstSoundMs;
    private long over;                                  // when the key came up or the take ended by itself
    private TakeEnd? end;
    private string shown = "";
    private bool closed, noted;

    /// <summary>On the microphone thread.</summary>
    public void Hear(ReadOnlySpan<float> samples)
    {
        lock (gate)
        {
            if (closed) return;
            firstSoundMs ??= Since(started);
            while (!samples.IsEmpty && count < Most)
            {
                var at = count % Sound.Rate;
                if (at == 0) blocks.Add(new float[Sound.Rate]);
                var n = Math.Min(samples.Length, Sound.Rate - at);
                samples[..n].CopyTo(blocks[^1].AsSpan(at));
                samples = samples[n..];
                count += n;
            }
        }
    }

    /// <summary>A tap: the take goes on without the key.</summary>
    public void WentHandsFree() { lock (gate) handsFreeAt ??= count; }

    /// <summary>The key is held down in a hands-free take, or that was only a tap after all.</summary>
    public void Held(bool on) { lock (gate) heldAt = on ? count : null; }

    public void KeyUp()
    {
        lock (gate) { keyUpAt ??= count; Over(TakeEnd.Key); }
    }

    /// <summary>The key was pressed in the moment in which the silence was over: the take goes on after all.</summary>
    public void GoesOn() { lock (gate) if (end is TakeEnd.Silence or TakeEnd.NoSpeech) (end, over) = (null, 0); }

    /// <summary>The first reason counts, but a failure or a cancel after it says more.</summary>
    public void Ended(TakeEnd why) { lock (gate) Over(why); }

    public void Ended(ListenEnd why) => Ended(why switch
    {
        ListenEnd.Silence => TakeEnd.Silence, ListenEnd.NoSpeech => TakeEnd.NoSpeech, ListenEnd.TooLong => TakeEnd.TooLong, _ => TakeEnd.Failed,
    });

    private void Over(TakeEnd why)
    {
        if (over == 0 || end is TakeEnd.TooLong && why == TakeEnd.Key) over = Stopwatch.GetTimestamp();
        if (end is null || why is TakeEnd.Cancelled || why is TakeEnd.Failed && end is not TakeEnd.Cancelled) end = why;
    }

    public void Showed(string words) { lock (gate) shown = words; }

    /// <summary>No sound came: a microphone that failed, or a window after an answer in which nobody spoke.</summary>
    public bool Empty { get { lock (gate) return count == 0; } }

    /// <summary>
    /// The take is over and the microphone has stopped. Null the second time, and for a press of the talk key that turned
    /// out to be a shortcut such as Ctrl+C: nobody spoke to Cue then, and twenty of those would push every real take out.
    /// </summary>
    public KeptTake? Close(string heard, string given, MicFacts mic)
    {
        var about = Note(heard, given, mic);
        Seal();
        return about;
    }

    /// <summary>No more sound is taken.</summary>
    public void Seal() { lock (gate) closed = true; }

    /// <summary>
    /// The words are out, and what is written beside the sound is settled now. The sound itself may go on until
    /// <see cref="Seal"/>: what the owner said after Cue stopped listening is what shows that it stopped too early.
    /// Null as for <see cref="Close"/>. Also right after a Seal, when the next take took the microphone first.
    /// </summary>
    public KeptTake? Note(string heard, string given, MicFacts mic)
    {
        lock (gate)
        {
            if (noted) return null;
            noted = true;
            if (end == TakeEnd.Cancelled && !handsFree && handsFreeAt is null && Stopwatch.GetElapsedTime(started).TotalMilliseconds < KeyWatch.TapMs) return null;
            return new KeptTake
            {
                When = when, HandsFree = handsFree, HandsFreeAt = handsFreeAt, HeldAt = heldAt, KeyUpAt = keyUpAt, StoppedAt = count, End = end ?? TakeEnd.Cancelled,
                Heard = heard, Given = given, Shown = shown, Microphone = mic.Name, Bluetooth = mic.Bluetooth, MicMode = micMode,
                SilenceMs = silenceMs, OwnerLevel = ownerLevel, LoudnessOnly = loudnessOnly,
                FirstSoundMs = firstSoundMs, MicOpenMs = mic.OpenMs, MicFirstSoundMs = mic.FirstSoundMs,
                WordsMs = end is TakeEnd.Cancelled || over == 0 ? null : Since(over),
            };
        }
    }

    /// <summary>All of it in one piece, once the tape is closed.</summary>
    public float[] Sounds()
    {
        lock (gate)
        {
            var all = new float[count];
            for (var i = 0; i < blocks.Count; i++) blocks[i].AsSpan(0, Math.Min(Sound.Rate, count - i * Sound.Rate)).CopyTo(all.AsSpan(i * Sound.Rate));
            return all;
        }
    }

    private static int Since(long ticks) => (int)Stopwatch.GetElapsedTime(ticks).TotalMilliseconds;
}
