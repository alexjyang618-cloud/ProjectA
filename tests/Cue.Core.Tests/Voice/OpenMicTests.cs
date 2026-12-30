using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>Whose voice the open microphone takes. The gate here hears a voice in everything that is not nearly silent.</summary>
public class OpenMicTests
{
    private const float Owner = 0.2f;

    private sealed class Ear : IVoiceGate
    {
        public int Resets;
        public bool Hear(ReadOnlySpan<float> frame) => Sound.Rms(frame) > 0.002f;
        public void Reset() => Resets++;
    }

    private static float[] Tone(double ms, double rms) => [.. Enumerable.Range(0, (int)(ms * Sound.Rate / 1000)).Select(i => (float)(rms * Math.Sqrt(2) * Math.Sin(i * 0.3)))];
    private static float[] Quiet(double ms) => Tone(ms, 0.0002);

    /// <summary>"yes" or "no", and the seconds after which that was clear.</summary>
    private static (string Said, double At) Play(params float[][] sounds)
    {
        using var l = new Listener(_ => "", new Ear(), 900, true);
        var (said, heard) = ("", 0);
        var m = new OpenMic(new Ear(), Owner, l);
        m.Began += () => said += "yes";
        m.Nobody += () => said += "no";
        var all = sounds.SelectMany(s => s).ToArray();
        for (; heard < all.Length && said.Length == 0; heard += 160) m.Hear(all.AsSpan(heard, Math.Min(160, all.Length - heard)));
        return (said, heard / (double)Sound.Rate);
    }

    [Fact]
    public void The_owner_is_heard_at_once_and_a_little_softer_after_the_first_words()
    {
        var usual = Play(Quiet(1000), Tone(2000, Owner * 0.6), Quiet(5000));
        Assert.Equal("yes", usual.Said);
        Assert.InRange(usual.At, 1.25, 1.4);
        var softer = Play(Quiet(1000), Tone(2000, Owner * 0.43), Quiet(5000));
        Assert.Equal("yes", softer.Said);
        Assert.InRange(softer.At, 2.4, 2.7);
        // "Copy that": too short for that, but over.
        var brief = Play(Quiet(1000), Tone(500, Owner * 0.43), Quiet(5000));
        Assert.Equal("yes", brief.Said);
        Assert.InRange(brief.At, 1.6, 1.8);
    }

    [Fact]
    public void A_kept_take_holds_what_the_listener_got_and_nothing_of_the_room_before()
    {
        TakeTape Taped(params float[][] sounds)
        {
            using var l = new Listener(_ => "", new Ear(), 900, true);
            var tape = new TakeTape(true, 900, "default", Owner, false);
            var m = new OpenMic(new Ear(), Owner, l, tape);
            foreach (var s in sounds) for (var at = 0; at < s.Length; at += 160) m.Hear(s.AsSpan(at, Math.Min(160, s.Length - at)));
            return tape;
        }
        // Somebody further off talks for three seconds: none of it is kept.
        Assert.True(Taped(Quiet(500), Tone(3000, Owner * 0.1), Quiet(500)).Empty);
        // Then the owner talks: the tape begins just before their first word, not with the three seconds before it.
        var kept = Taped(Quiet(500), Tone(3000, Owner * 0.1), Quiet(600), Tone(1500, Owner * 0.6), Quiet(300)).Sounds();
        Assert.InRange(kept.Length / (double)Sound.Rate, 1.8, 2.6);
        Assert.True(Sound.Rms(kept.AsSpan(0, 800)) < Owner * 0.05);
    }

    [Theory]
    [InlineData(0.35)]
    [InlineData(0.1)]
    [InlineData(0.02)]
    public void Who_is_further_off_is_not_the_owner_however_often_they_begin(double share)
    {
        float[][] other = [Quiet(500), Tone(2500, Owner * share), Quiet(400), Tone(600, Owner * share), Quiet(400), Tone(3000, Owner * share), Quiet(3000)];
        Assert.Equal("no", Play(other).Said);
    }

    [Fact]
    public void Silence_ends_it_after_six_seconds_and_first_words_are_not_cut_off_there()
    {
        var silent = Play(Quiet(9000));
        Assert.Equal("no", silent.Said);
        Assert.InRange(silent.At, 5.95, 6.1);
        Assert.Equal("yes", Play(Quiet(5900), Tone(1000, Owner * 0.6), Quiet(2000)).Said);
        var other = Play(Quiet(5500), Tone(4000, Owner * 0.1));
        Assert.Equal("no", other.Said);
        Assert.InRange(other.At, 6.9, 7.3);
    }

    [Fact]
    public void A_voice_that_was_there_before_does_not_count_but_the_next_one_does()
    {
        Assert.Equal("no", Play(Tone(9000, Owner * 0.6)).Said);                                      // somebody was talking already
        Assert.Equal("yes", Play(Tone(250, Owner * 0.3), Quiet(700), Tone(1000, Owner * 0.9)).Said);  // the last of Cue's own voice, then the owner
    }

    [Fact]
    public void A_bang_is_not_a_voice()
    {
        Assert.Equal("no", Play(Quiet(1000), Tone(120, Owner * 2), Quiet(1000), Tone(150, Owner * 2), Quiet(6000)).Said);
    }

    [Fact]
    public void Over_music_nearly_as_loud_as_the_owner_nobody_is_taken_for_them()
    {
        // Music that the gate does not take for a voice, and then something in it that it does.
        using var l = new Listener(_ => "", new Ear(), 900, true);
        var yes = false;
        var m = new OpenMic(new Later(), Owner, l);
        m.Began += () => yes = true;
        m.Hear(Tone(2000, Owner * 0.4));
        m.Hear(Tone(2000, Owner * 0.6));
        Assert.False(yes);
    }

    private sealed class Later : IVoiceGate
    {
        private int frames;
        public bool Hear(ReadOnlySpan<float> frame) => ++frames > 65;
        public void Reset() { }
    }

    [Fact]
    public async Task The_listener_gets_the_sound_from_before_the_first_word_and_only_then()
    {
        var clips = new System.Collections.Concurrent.ConcurrentQueue<float[]>();
        var gate = new Ear();
        using var l = new Listener(x => { clips.Enqueue(x); return "make it shorter"; }, gate, 900, true);
        var m = new OpenMic(gate, Owner, l);
        m.Hear(Quiet(2000));
        await Task.Delay(30);
        Assert.Equal(0, l.Length.TotalSeconds);
        Assert.Empty(clips);
        var word = Tone(1000, Owner * 0.6);
        m.Hear(word); m.Hear(Quiet(500));
        Assert.True(gate.Resets >= 2);
        var words = l.FinishAsync();
        for (var i = 0; i < 40 && !words.IsCompleted; i++) { m.Hear(Quiet(20)); await Task.Delay(2); }
        Assert.Equal("Make it shorter", await words.WaitAsync(Speed.Enough));
        Assert.InRange(l.Length.TotalSeconds, 1.8, 2.7);
        // All of the word is in what is recognised, with silence before it.
        // The longest clip is the one of the end. The live words are decoded on a thread of their own, and on a slow machine that one can begin later.
        var last = clips.MaxBy(c => c.Length)!;
        Assert.InRange(last.Count(v => Math.Abs(v) > Owner * 0.3), word.Count(v => Math.Abs(v) > Owner * 0.3) - 20, word.Length);
        Assert.True(Sound.Rms(last.AsSpan(0, Sound.Rate / 5)) < 0.001f);
    }

    // ---- "Only my voice": loud enough, and then as near to the owner's voice as the pretend model says ----

    /// <summary>Plays the sounds; the model answers with 'near' and is told how many seconds it was given.</summary>
    private static (string Said, double At, List<double> Asked) Known(Func<double, Task<float?>> near, params float[][] sounds)
    {
        using var l = new Listener(_ => "", new Ear(), 900, true);
        var (said, heard) = ("", 0);
        List<double> asked = [];
        var m = new OpenMic(new Ear(), Owner, l, null, x => { asked.Add(x.Length / (double)Sound.Rate); return near(asked[^1]); });
        m.Began += () => said += "yes";
        m.Nobody += () => said += "no";
        var all = sounds.SelectMany(s => s).ToArray();
        for (; heard < all.Length && said.Length == 0; heard += 160) m.Hear(all.AsSpan(heard, Math.Min(160, all.Length - heard)));
        return (said, heard / (double)Sound.Rate, asked);
    }

    private static Func<double, Task<float?>> Always(float? near) => _ => Task.FromResult(near);

    [Fact]
    public void A_voice_like_the_owners_is_let_in_after_the_first_words_and_any_other_is_not()
    {
        var own = Known(Always(0.8f), Quiet(1000), Tone(3000, Owner * 0.6), Quiet(5000));
        Assert.Equal("yes", own.Said);
        Assert.InRange(own.At, 1.55, 1.75);
        Assert.Single(own.Asked);
        // As loud, and asked as often as it takes to be sure, but then no more until the next pause.
        var other = Known(Always(0.1f), Quiet(1000), Tone(4000, Owner * 0.6), Quiet(5000));
        Assert.Equal("no", other.Said);
        Assert.Equal(OpenMic.AskMs.Length, other.Asked.Count);
        Assert.InRange(other.Asked[^1], 2.2, 2.6);
        Assert.Equal(other.Asked.Order(), other.Asked);
    }

    [Fact]
    public void Who_is_not_loud_enough_is_not_even_asked_about()
    {
        var far = Known(Always(1f), Quiet(500), Tone(2500, Owner * 0.35), Quiet(400), Tone(3000, Owner * 0.1), Quiet(3000));
        Assert.Equal("no", far.Said);
        Assert.Empty(far.Asked);
    }

    [Fact]
    public void More_words_can_settle_it()
    {
        var sure = Known(s => Task.FromResult<float?>(s > 1.4 ? OpenMic.Own : OpenMic.Own - 0.01f), Quiet(1000), Tone(3000, Owner * 0.6), Quiet(5000));
        Assert.Equal("yes", sure.Said);
        Assert.InRange(sure.At, 2.4, 2.7);
    }

    [Fact]
    public void A_short_phrase_is_asked_about_when_it_is_over()
    {
        var brief = Known(Always(0.8f), Quiet(1000), Tone(450, Owner * 0.6), Quiet(5000));
        Assert.Equal("yes", brief.Said);
        Assert.InRange(brief.At, 1.55, 1.8);
        Assert.InRange(Assert.Single(brief.Asked), 0.6, 0.9);
        // Too short to tell. Said once more, both together are asked about, without the silence between them.
        var second = Known(s => Task.FromResult<float?>(s > 1.2 ? 0.8f : 0.2f), Quiet(1000), Tone(450, Owner * 0.6), Quiet(1200), Tone(450, Owner * 0.6), Quiet(5000));
        Assert.Equal("yes", second.Said);
        Assert.InRange(second.At, 2.7, 3.4);
        Assert.InRange(second.Asked[^1], 1.2, 1.6);
        // And never said again: the window is over when it always is.
        var once = Known(Always(0.2f), Quiet(1000), Tone(450, Owner * 0.6), Quiet(9000));
        Assert.Equal("no", once.Said);
        Assert.InRange(once.At, 5.95, 6.1);
        var late = Known(Always(0.2f), Quiet(5700), Tone(450, Owner * 0.6), Quiet(9000));
        Assert.Equal("no", late.Said);
        Assert.InRange(late.At, 6.8, 7.0);
    }

    [Fact]
    public void Another_voice_first_does_not_lock_the_owner_out()
    {
        List<int> calls = [];
        var after = Known(_ => { calls.Add(1); return Task.FromResult<float?>(calls.Count > OpenMic.AskMs.Length ? 0.9f : 0f); },
            Quiet(400), Tone(2600, Owner * 0.6), Quiet(2100), Tone(1500, Owner * 0.6), Quiet(3000));
        Assert.Equal("yes", after.Said);
        Assert.InRange(after.At, 5.6, 5.9);
    }

    [Fact]
    public void When_it_cannot_be_told_or_takes_too_long_loudness_decides()
    {
        Assert.Equal("yes", Known(Always(null), Quiet(1000), Tone(2000, Owner * 0.6)).Said);
        Assert.Equal("yes", Known(_ => Task.FromException<float?>(new InvalidOperationException()), Quiet(1000), Tone(2000, Owner * 0.6)).Said);
        var never = new TaskCompletionSource<float?>();
        var stuck = Known(_ => never.Task, Quiet(1000), Tone(900, Owner * 0.6), Quiet(9000));
        Assert.Equal("yes", stuck.Said);
        Assert.InRange(stuck.At, 3.0, 3.3);
        Assert.Single(stuck.Asked);
    }

    [Fact]
    public void With_it_the_listener_gets_the_same_sound_from_the_first_word_on()
    {
        TimeSpan Length(Func<float[], Task<float?>>? near)
        {
            using var l = new Listener(_ => "", new Ear(), 900, true);
            var m = new OpenMic(new Ear(), Owner, l, null, near);
            var all = Quiet(2000).Concat(Tone(2000, Owner * 0.6)).ToArray();
            for (var at = 0; at < all.Length; at += 160) m.Hear(all.AsSpan(at, 160));
            return l.Length;
        }
        Assert.Equal(Length(null).TotalSeconds, Length(_ => Task.FromResult<float?>(0.8f)).TotalSeconds, 0.04);
    }
}
