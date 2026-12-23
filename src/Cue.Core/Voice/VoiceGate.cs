using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>Says for each 32 ms of 16 kHz sound whether somebody is speaking in it.</summary>
public interface IVoiceGate
{
    /// <summary>One frame of <see cref="VoiceGate.Frame"/> samples.</summary>
    bool Hear(ReadOnlySpan<float> frame);
    /// <summary>Forgets the last take.</summary>
    void Reset();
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
/// </summary>
/// <param name="expected">How loud the owner was the last time (<see cref="Owner"/>), so that a television is left out from the first moment; 0 when not known.</param>
public sealed class DoubleGate(IVoiceGate model, float expected = 0) : IVoiceGate
{
    /// <summary>18 dB below the owner's own voice.</summary>
    private const float Background = 0.12f;
    private readonly EnergyGate energy = new(eager: true);
    private readonly float[] louder = new float[VoiceGate.Frame];
    private readonly float before = expected * 0.7f;        // who speaks a little softer today still counts
    private float peak, owner = expected * 0.7f, a, b;

    /// <summary>How loud the owner speaks: the loudest three frames in a row, slowly forgotten.</summary>
    public float Owner => owner;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public bool Hear(ReadOnlySpan<float> frame)
    {
        // Quiet microphones are common, and the model misses faint voices: it hears everything at about the same level.
        peak = Math.Max(Sound.Peak(frame), peak * 0.995f);
        var gain = Math.Clamp(0.06f / Math.Max(peak, 1e-6f), 1f, 10f);
        for (var i = 0; i < frame.Length; i++) louder[i] = frame[i] * gain;
        var level = Sound.Rms(frame);
        var voice = model.Hear(louder.AsSpan(0, frame.Length)) & energy.Hear(frame);
        owner *= 0.998f;
        if (!voice) { (a, b) = (0, 0); return false; }
        // The quietest of three frames in a row: a knock on the table is loud too, but short.
        owner = Math.Max(owner, Math.Min(level, Math.Min(a, b)));
        (a, b) = (b, level);
        return level >= owner * Background;
    }

    public void Reset() { energy.Reset(); model.Reset(); (peak, owner, a, b) = (0, before, 0, 0); }
}
