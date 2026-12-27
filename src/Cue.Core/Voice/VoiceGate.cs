using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>Says for each 32 ms of 16 kHz sound whether somebody is speaking in it.</summary>
public interface IVoiceGate
{
    /// <summary>One frame of <see cref="VoiceGate.Frame"/> samples.</summary>
    bool Hear(ReadOnlySpan<float> frame);
    /// <summary>Forgets the last take.</summary>
    void Reset();
    /// <summary>The key was tapped, not held: what is heard may be anybody.</summary>
    void Tapped() { }
}

public static class VoiceGate
{
    public const int Frame = 512;
    public const double FrameMs = Frame * 1000.0 / Sound.Rate;
}

/// <summary>
/// Hears a voice by loudness alone, against a floor that follows the room: the quietest moment of the last three seconds,
/// so a fan that starts mid-sentence raises it too. Good in any steady noise, fooled by typing and music.
/// </summary>
/// <param name="eager">True when a second gate checks the answer: then faint sounds count as well.</param>
public sealed class EnergyGate(bool eager = false) : IVoiceGate
{
    private const int Memory = 94;                                // frames, 3 s
    private readonly float faintest = eager ? 0.0001f : 0.0012f;  // below this it is never a voice
    private readonly float start = eager ? 2.2f : 3.2f, stay = eager ? 1.5f : 1.8f, share = eager ? 0.03f : 0.06f;
    private readonly Queue<float> recent = new();
    private float loudest;
    private int above;
    private bool voiced;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public bool Hear(ReadOnlySpan<float> frame)
    {
        var level = Sound.Rms(frame);
        recent.Enqueue(level);
        if (recent.Count > Memory) recent.Dequeue();
        var floor = recent.Min();
        loudest = Math.Max(level, loudest * 0.997f);
        // Harder to start than to go on: soft word endings still count, a chair does not.
        var line = voiced ? Math.Max(Math.Max(faintest, floor * stay), loudest * share) : Math.Max(faintest * 2, floor * start);
        // Somebody who talks from the first moment would hide in the floor, so the first frames only need to be loud.
        if (recent.Count < 6) line = Math.Max(faintest * 4, line * 0.5f);
        above = level >= line ? above + 1 : 0;
        voiced = above >= (voiced || eager ? 1 : 2);
        return voiced;
    }

    public void Reset() { recent.Clear(); loudest = 0; above = 0; voiced = false; }
}

/// <summary>
/// Two opinions: the small voice model knows a voice from typing and music but goes on for up to half a second in a noisy
/// room, loudness is exact in steady noise but takes every sound for a voice. Speaking is what both hear, and what is not
/// far below the loudness of the one who speaks: that is somebody else, or a television.
/// How loud the owner was the last time only decides who begins. After that the take's own loudness counts, so an owner
/// who speaks softer today keeps the soft beginnings and ends of words.
/// </summary>
/// <param name="expected">How loud the owner was the last time (<see cref="Owner"/>), so that a television is left out from the first moment; 0 when not known.</param>
/// <param name="background">A voice below this share of the owner's is not the owner: 18 dB. More is stricter.</param>
public sealed class DoubleGate(IVoiceGate model, float expected = 0, float background = DoubleGate.Background) : IVoiceGate
{
    public const float Background = 0.12f;
    /// <summary>To begin, a voice needs more than to go on: a television reaches the lower line now and then. And with this much it is the owner whatever else is heard.</summary>
    private const float Begin = 1.6f, Sure = 0.35f;
    /// <summary>
    /// In frames. Who taps a key is not heard by the model before frame 11, also when the first word comes 0.25 s after the
    /// key; a voice that runs already is, mostly from frame 4 to 10 (measured). And a tap is known as one by then.
    /// </summary>
    private const int Early = 10;
    private readonly EnergyGate energy = new(eager: true);
    private readonly float[] louder = new float[VoiceGate.Frame];
    private readonly float before = expected * 0.7f;        // who speaks a little softer today still counts
    private float peak, owner, a, b;
    private int frames;
    private bool tapped, others;            // others: somebody faint was speaking before the owner can have begun

    /// <summary>How loud the owner speaks: the loudest three frames in a row, slowly forgotten. 0 when nobody was heard.</summary>
    public float Owner => owner;

    public void Tapped() => tapped = true;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public bool Hear(ReadOnlySpan<float> frame)
    {
        // Quiet microphones are common, and the model misses faint voices: it hears everything at about the same level.
        peak = Math.Max(Sound.Peak(frame), peak * 0.995f);
        var gain = Math.Clamp(0.06f / Math.Max(peak, 1e-6f), 1f, 10f);
        for (var i = 0; i < frame.Length; i++) louder[i] = frame[i] * gain;
        var level = Sound.Rms(frame);
        var speech = model.Hear(louder.AsSpan(0, frame.Length));
        var voice = energy.Hear(frame) && speech;
        var faint = level < before * Sure;
        if (++frames <= Early && speech && faint) others = true;
        owner *= 0.998f;
        if (!voice) { (a, b) = (0, 0); return false; }
        // The quietest of three frames in a row: a knock on the table is loud too, but short.
        var steady = Math.Min(level, Math.Min(a, b));
        (a, b) = (b, level);
        if (owner == 0)
        {
            // Too faint to be sure: first it has to be known whether this is a tap. Listener gives the sound before the first voice along.
            if (faint && frames <= Early) return false;
            var line = before * (tapped && others ? Math.Max(Sure, background) : background * Begin);
            if (steady >= line) owner = steady;
            return level >= line;
        }
        owner = Math.Max(owner, steady);
        return level >= owner * background;
    }

    public void Reset() { energy.Reset(); model.Reset(); (peak, owner, a, b, frames, tapped, others) = (0, 0, 0, 0, 0, false, false); }
}
