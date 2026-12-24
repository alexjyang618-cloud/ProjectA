using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class VoiceGateTests
{
    private const int Frame = VoiceGate.Frame;

    private sealed class Always(bool answer) : IVoiceGate
    {
        public readonly List<float> Peaks = [];
        public bool Hear(ReadOnlySpan<float> frame) { Peaks.Add(Sound.Peak(frame)); return answer; }
        public void Reset() { }
    }

    private static float[] Noise(double amp, int seed) { var r = new Random(seed); return [.. Enumerable.Range(0, Frame).Select(_ => (float)(amp * (r.NextDouble() * 2 - 1)))]; }
    private static int Heard(IVoiceGate g, double amp, int frames) => Enumerable.Range(0, frames).Count(i => g.Hear(Noise(amp, i)));

    [Theory]
    [InlineData(0.0005)]
    [InlineData(0.01)]
    [InlineData(0.03)]
    public void A_steady_room_is_not_a_voice_but_something_louder_is(double room)
    {
        var g = new EnergyGate();
        Heard(g, room, 40);
        Assert.Equal(0, Heard(g, room, 60));
        Assert.True(Heard(g, Math.Max(room * 6, 0.02), 20) >= 18);
        Assert.Equal(0, Heard(g, room, 20));
    }

    [Fact]
    public void Both_have_to_hear_it()
    {
        var no = new DoubleGate(new Always(false));
        Heard(no, 0.001, 20);
        Assert.Equal(0, Heard(no, 0.2, 20));
        var yes = new DoubleGate(new Always(true));
        Heard(yes, 0.001, 20);
        Assert.Equal(0, Heard(yes, 0.001, 20));
        Assert.True(Heard(yes, 0.2, 20) >= 18);
    }

    [Fact]
    public void A_quiet_microphone_is_made_louder_for_the_model_and_a_loud_one_is_left_alone()
    {
        var model = new Always(true);
        var g = new DoubleGate(model);
        Heard(g, 0.005, 10);
        Assert.InRange(model.Peaks[^1], 0.03f, 0.07f);
        Heard(g, 0.4, 10);
        Assert.InRange(model.Peaks[^1], 0.35f, 0.41f);
    }

    [Fact]
    public void Background_voices_far_below_the_owner_do_not_count()
    {
        var g = new DoubleGate(new Always(true));
        Heard(g, 0.0005, 20);
        Heard(g, 0.3, 30);
        Assert.Equal(0, Heard(g, 0.02, 30));
    }

    [Fact]
    public void Once_the_owner_is_known_a_television_is_left_out_from_the_first_moment()
    {
        var before = new DoubleGate(new Always(true));
        Heard(before, 0.0005, 20);
        Heard(before, 0.3, 30);
        var g = new DoubleGate(new Always(true), before.Owner);
        g.Reset();
        Heard(g, 0.0005, 20);
        Assert.Equal(0, Heard(g, 0.015, 30));
        Assert.True(Heard(g, 0.1, 30) >= 28);       // softer than last time is still the owner
        var stranger = new DoubleGate(new Always(true));
        Heard(stranger, 0.0005, 20);
        Assert.True(Heard(stranger, 0.015, 30) >= 28);
    }

    /// <summary>A take of an owner whose last one was 0.3 loud. Gives how many of the last 30 frames count.</summary>
    private static int After(bool tapped, params (double Amp, int Frames)[] sounds)
    {
        var before = new DoubleGate(new Always(true));
        Heard(before, 0.0005, 20);
        Heard(before, 0.3, 30);
        var model = new Loud();
        var g = new DoubleGate(model, before.Owner);
        g.Reset();
        if (tapped) ((IVoiceGate)g).Tapped();
        foreach (var (amp, frames) in sounds[..^1]) Heard(g, amp, frames);
        return Heard(g, sounds[^1].Amp, sounds[^1].Frames);
    }

    /// <summary>A voice model that knows noise of a certain loudness for a voice.</summary>
    private sealed class Loud : IVoiceGate
    {
        public bool Hear(ReadOnlySpan<float> frame) => Sound.Peak(frame) > 0.01f;
        public void Reset() { }
    }

    [Fact]
    public void After_a_tap_the_owner_may_speak_much_softer_than_last_time() => Assert.True(After(true, (0.0005, 16), (0.055, 30)) >= 28);

    [Fact]
    public void And_then_the_soft_ends_of_the_words_count_too() => Assert.True(After(true, (0.0005, 16), (0.055, 20), (0.012, 30)) >= 28);

    [Fact]
    public void A_voice_that_was_there_before_the_tap_is_not_the_owner() => Assert.Equal(0, After(true, (0.0005, 1), (0.055, 60)));

    [Fact]
    public void But_the_owner_is_heard_above_it() => Assert.True(After(true, (0.0005, 1), (0.055, 30), (0.2, 30)) >= 27);

    [Fact]
    public void With_the_key_held_a_soft_voice_from_the_first_moment_is_the_owner() => Assert.True(After(false, (0.0005, 1), (0.055, 40)) >= 27);

    [Fact]
    public void How_strict_it_is_can_be_chosen()
    {
        var g = new DoubleGate(new Always(true), 0, 0.5f);
        Heard(g, 0.0005, 20);
        Heard(g, 0.3, 30);
        Assert.Equal(0, Heard(g, 0.1, 30));
    }
}
