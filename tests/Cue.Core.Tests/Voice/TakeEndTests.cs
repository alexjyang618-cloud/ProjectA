using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>How a take ends: the key comes up while the owner still talks, or goes down in a take that was hands-free.</summary>
public class TakeEndTests
{
    private const int Rate = Sound.Rate;

    /// <summary>A voice model that takes everything loud enough for a voice, as Silero does with a television or a song with words.</summary>
    private sealed class Loud : IVoiceGate
    {
        public bool Hear(ReadOnlySpan<float> frame) => Sound.Peak(frame) > 0.01f;
        public void Reset() { }
    }

    private static float[] Tone(double seconds, double amp = 0.3) => [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(i => (float)(amp * Math.Sin(i * 0.2)))];
    private static float[] Quiet(double seconds)
    {
        var random = new Random(1);
        return [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(_ => (float)(random.NextDouble() * 0.002 - 0.001))];
    }
    /// <summary>Words of 230 ms with 60 ms between them, as syllables have.</summary>
    private static float[] Talk(double seconds, double amp = 0.3) => [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(i => i % 4640 < 3680 ? (float)(amp * Math.Sin(i * 0.2)) : 0)];
    private static float[] Mix(float[] a, float[] b) => [.. a.Zip(b, (x, y) => x + y)];

    private static Listener New(IVoiceGate? gate = null, bool handsFree = false, Cutting? cutting = null) => new(_ => "words", gate ?? new EnergyGate(), 900, handsFree, cutting ?? Cutting.RunsOn);
    /// <summary>After a tap, sound behind a silence waits for the words before it. On a slow machine those come after the last sound was fed.</summary>
    private static void Play(Listener l, float[] x) { for (var i = 0; i < x.Length; i += 160) l.Hear(x.AsSpan(i, Math.Min(160, x.Length - i))); l.CaughtUp(); }

    /// <summary>The key comes up after the first sound. How much of the second the take still hears, in ms.</summary>
    private static async Task<int> After(Listener l, float[] before, float[] then)
    {
        using (l)
        {
            Play(l, before);
            var words = l.FinishAsync();
            // The last frame is only complete a little later.
            var at = 0;
            for (; at < then.Length && !l.HeardAll.IsCompleted; at += 160) l.Hear(then.AsSpan(at, Math.Min(160, then.Length - at)));
            Assert.True(l.HeardAll.IsCompleted, "never had enough");
            await words.WaitAsync(Speed.Enough);
            return at * 1000 / Rate;
        }
    }

    /// <summary>What a take hears after the key with the setting on, and as it was before there was one.</summary>
    private static async Task<(int On, int Off)> Both(Func<IVoiceGate> gate, float[] before, float[] then) =>
        (await After(New(gate()), before, then), await After(New(gate(), cutting: Cutting.Stops), before, then));

    [Theory]
    [InlineData(0.3)]
    [InlineData(0.5)]
    public async Task The_take_goes_on_until_the_word_is_over(double more)
    {
        var (on, off) = await Both(() => new EnergyGate(), [.. Quiet(0.4), .. Talk(1.1)], [.. Tone(more), .. Quiet(2)]);
        Assert.InRange(on, more * 1000 + 40, more * 1000 + 140);
        Assert.InRange(off, 250, 320);
    }

    [Fact]
    public async Task But_never_longer_than_the_cap()
    {
        Assert.InRange(await After(New(), [.. Quiet(0.4), .. Talk(1.1)], Tone(4)), 570, 640);
        Assert.InRange(await After(New(cutting: new(RunOnMs: 1100)), [.. Quiet(0.4), .. Talk(1.1)], Tone(4)), 1070, 1140);
        Assert.InRange(await After(New(cutting: Cutting.Stops), [.. Quiet(0.4), .. Talk(1.1)], Tone(4)), 250, 320);
    }

    [Fact]
    public async Task After_the_first_dip_it_ends_as_without_the_setting()
    {
        var (on, off) = await Both(() => new EnergyGate(), [.. Quiet(0.4), .. Talk(1.1)], [.. Tone(0.1), .. Quiet(0.1), .. Tone(2)]);
        Assert.Equal(off, on);
    }

    [Fact]
    public void It_is_off_until_the_owner_wants_it()
    {
        Assert.False(new Settings().RunOn);
        Assert.Equal((Cutting.Stops, Cutting.RunsOn, Cutting.Stops), (Cutting.Live, Cutting.For(new Settings { RunOn = true }), Cutting.For(new Settings())));
    }

    [Fact]
    public async Task Who_was_silent_already_waits_for_nothing()
    {
        Assert.Equal(0, await After(New(), [.. Quiet(0.4), .. Talk(1.1), .. Quiet(0.3)], Quiet(2)));
        Assert.InRange(await After(New(), [.. Quiet(0.4), .. Talk(1.1), .. Quiet(0.05)], Quiet(2)), 0, 130);          // it had paused before the key
        Assert.InRange(await After(New(), Quiet(1), Quiet(2)), 90, 140);          // nobody spoke at all
    }

    [Fact]
    public async Task A_knock_or_a_cough_after_the_words_does_not_make_it_longer() =>
        Assert.InRange(await After(New(), [.. Quiet(0.4), .. Talk(1.1), .. Quiet(0.05)], [.. Quiet(0.03), .. Tone(0.03, 0.9), .. Quiet(2)]), 0, 300);

    [Theory]
    [InlineData(0.05, 0.25)]      // 15 dB below the owner: the gate lets it in
    [InlineData(0.07, 0.25)]
    [InlineData(0.12, 0.25)]      // 8 dB
    [InlineData(0.12, 0.05)]
    public async Task When_the_owner_was_silent_already_a_television_changes_nothing(double television, double silent)
    {
        var room = Tone(6, television);
        float[] owner = [.. Quiet(0.4), .. Talk(1.1), .. Quiet(silent)];
        var (on, off) = await Both(() => new DoubleGate(new Loud()), Mix(owner, room), room[owner.Length..]);
        Assert.Equal(off, on);
    }

    [Fact]
    public async Task And_after_the_owners_last_word_it_does_not_keep_the_take_open()
    {
        var room = Tone(6, 0.07);
        float[] cut = [.. Quiet(0.4), .. Talk(1.1)];
        Assert.InRange(await After(New(new DoubleGate(new Loud())), Mix(cut, room), Mix([.. Tone(0.4), .. Quiet(3)], room[cut.Length..])), 420, 540);
    }

    [Fact]
    public async Task The_key_is_down_again_and_the_take_gives_what_it_has()
    {
        using var l = New();
        Play(l, [.. Quiet(0.4), .. Talk(1.1)]);
        l.Hurry();                                  // before the key came up it means nothing
        Assert.False(l.HeardAll.IsCompleted);
        var words = l.FinishAsync();
        Play(l, Tone(0.4));
        Assert.False(l.HeardAll.IsCompleted);
        l.Hurry();
        Assert.Equal("Words", await words.WaitAsync(Speed.Enough));
        Assert.True(l.HeardAll.IsCompleted);
    }

    [Fact]
    public async Task Esc_during_it_ends_everything()
    {
        using var l = New();
        Play(l, [.. Quiet(0.4), .. Talk(1.1)]);
        var words = l.FinishAsync();
        Play(l, Tone(0.4));
        l.Cancel();
        Assert.True(l.HeardAll.IsCompleted);
        Assert.Equal("", await words);
    }

    [Fact]
    public async Task A_microphone_that_dies_during_it_does_not_hold_up_the_words()
    {
        using var l = New();
        Play(l, [.. Quiet(0.4), .. Talk(1.1)]);
        var words = l.FinishAsync();
        Play(l, Tone(0.4));
        Assert.Equal("Words", await words.WaitAsync(Speed.Enough));
    }

    // ---- the key is held in a hands-free take --------------------------------------------------------------------

    [Fact]
    public async Task While_the_key_is_held_no_silence_ends_a_hands_free_take()
    {
        using var l = New(handsFree: true);
        var ends = new List<ListenEnd>();
        l.Ended += ends.Add;
        Play(l, [.. Quiet(0.4), .. Talk(0.5)]);
        l.HandsFree = false;
        Play(l, [.. Quiet(4), .. Talk(0.5), .. Quiet(8)]);
        Assert.Empty(ends);
        Assert.Equal("Words", await l.FinishAsync().WaitAsync(Speed.Enough));
    }

    [Fact]
    public void A_silence_that_was_over_just_before_the_key_counts_again_only_when_it_was_a_tap()
    {
        using var l = New(handsFree: true);
        var ends = new List<ListenEnd>();
        l.Ended += ends.Add;
        Play(l, [.. Quiet(0.4), .. Talk(0.5), .. Quiet(2.5)]);
        Assert.Equal([ListenEnd.Silence], ends);
        l.HandsFree = false;
        Play(l, Quiet(3));
        Assert.Single(ends);
        l.HandsFree = true;
        Play(l, Quiet(0.1));
        Assert.Equal([ListenEnd.Silence, ListenEnd.Silence], ends);
    }

    [Fact]
    public void A_tap_gives_the_owner_the_whole_time_to_begin()
    {
        using var l = New(handsFree: true);
        var ends = new List<ListenEnd>();
        l.Ended += ends.Add;
        Play(l, Quiet(5.5));
        l.HandsFree = false; l.HandsFree = true;
        Play(l, Quiet(5.5));
        Assert.Empty(ends);
        Play(l, Quiet(1));
        Assert.Equal([ListenEnd.NoSpeech], ends);
    }

    // ---- who gets the words ----------------------------------------------------------------------------------------

    [Fact]
    public async Task The_words_of_a_take_go_to_the_first_and_the_late_one_can_read_them()
    {
        var w = new TakeWords();
        Assert.False(w.Claimed);
        Assert.Equal((true, false, true), (w.Claim(), w.Claim(), w.Claimed));
        Assert.False(w.Given.IsCompleted);
        w.Give("open Spotify");
        w.Give("");
        Assert.Equal("open Spotify", await w.Given);
    }

    // ---- a microphone that gives nothing ---------------------------------------------------------------------------

    [Theory]
    [InlineData(2000, 0, false, NoSound.NothingText)]
    [InlineData(2000, 0, true, NoSound.HeadsetText)]
    [InlineData(2000, 300, true, NoSound.HeadsetText)]
    [InlineData(2000, 300, false, NoSound.LateText)]
    [InlineData(400, 0, true, null)]                // the key was only touched
    [InlineData(2000, 1800, false, null)]           // nobody spoke
    [InlineData(1500, 700, true, null)]
    [InlineData(8000, 6000, true, null)]            // it woke up late, and then nobody spoke
    public void A_microphone_without_sound_is_said_so(double asked, double sound, bool headset, string? line) =>
        Assert.Equal(line, NoSound.Why(asked, sound, 0.001f, headset, "muted"));

    [Fact]
    public void Digital_silence_is_a_muted_microphone()
    {
        Assert.Equal("muted", NoSound.Why(1000, 900, 0, false, "muted"));
        Assert.Null(NoSound.Why(500, 300, 0, false, "muted"));
    }
}
