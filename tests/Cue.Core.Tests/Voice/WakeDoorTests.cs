using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>
/// The microphone while it waits for the phrase, on made sound. Every word is a tone of its own pitch, and the pretended recogniser finds the words by that: so
/// a sample too few or too many between the phrase and the request shows.
/// </summary>
public class WakeDoorTests
{
    private const int Rate = Sound.Rate;
    private static readonly string[] Known = ["Hey", "Q", "They", "go.", "open", "Spotify", "please"];

    private static float[] Say(string words, double rms = 0.1) => [.. words.Split(' ').SelectMany(w => w == "-" ? new float[Rate / 5] : Tone(Array.IndexOf(Known, w), rms))];
    private static float[] Tone(int word, double rms) => [.. Enumerable.Range(0, Rate / 5).Select(i => (float)(rms * Math.Sqrt(2) * Math.Sin(2 * Math.PI * (300 + 150 * word) * i / Rate)))];
    private static float[] Room(double seconds, float rms = 0.0003f) { var r = new Random(3); return [.. Enumerable.Range(0, (int)(seconds * Rate)).Select(_ => (r.NextSingle() - 0.5f) * 3.4f * rms)]; }

    /// <summary>The words by their pitch, in steps of 20 ms. A word counts from 100 ms on.</summary>
    private static IReadOnlyList<HeardPiece> Read(float[] sound)
    {
        const int step = Rate / 50;
        var (pieces, now, since) = (new List<HeardPiece>(), -1, 0);
        for (var i = 0; i <= sound.Length / step; i++)
        {
            var word = -1;
            if (i < sound.Length / step && Sound.Rms(sound.AsSpan(i * step, step)) > 0.005f)
            {
                var crossed = 0;
                for (var k = i * step + 1; k < (i + 1) * step; k++) if (sound[k - 1] < 0 != sound[k] < 0) crossed++;
                word = Math.Clamp((int)Math.Round((crossed * 25.0 - 300) / 150), 0, Known.Length - 1);
            }
            if (word == now) continue;
            if (now >= 0 && i - since >= 5) pieces.Add(new(" " + Known[now], since * 0.02f, (i - since) * 0.02f));
            (now, since) = (word, i);
        }
        return pieces;
    }

    /// <summary>Fires a little after a loud sound of 0.4 s, whatever it was: the first check is quick and not strict.</summary>
    private sealed class Small : IPhraseModel
    {
        public int Ears, Closed, Heard;
        public IPhraseEar Listen() { Ears++; return new Ear(this); }
        public void Dispose() { }
        private sealed class Ear(Small model) : IPhraseEar
        {
            private int loud;
            private bool said;
            public bool Hear(float[] sound)
            {
                model.Heard += sound.Length;
                for (var i = 0; i + 320 <= sound.Length; i += 320) loud = Sound.Rms(sound.AsSpan(i, 320)) > 0.01f ? loud + 1 : 0;
                if (loud < 20) { said = false; return false; }
                return !said && (said = true);
            }
            public void Dispose() => model.Closed++;
        }
    }

    private sealed class Loud : IVoiceGate { public bool Hear(ReadOnlySpan<float> frame) => Sound.Rms(frame) > 0.01f; public void Reset() { } }

    private sealed class Rig : IDisposable
    {
        public readonly Small Small = new();
        public readonly WakeDoor Door;
        public Listener? Take;
        public int Opened, Reads;
        public ListenEnd? Ended;
        public bool Wanted = true;

        public Rig(Func<float[], Task<float?>>? near = null, Func<bool>? calm = null, Func<float[], IReadOnlyList<HeardPiece>>? read = null) => Door = new(Small, s => { Reads++; return (read ?? Read)(s); }, d =>
        {
            Opened++;
            if (!Wanted) return null;
            var gate = new Loud();
            Take = new(d.Words, gate, 900, true);
            Take.Ended += why => Ended ??= why;
            d.Prime(gate);
            return Take.Hear;
        }, near, calm);

        /// <summary>As the microphone brings it, 10 ms at a time, with the other thread always as far.</summary>
        public Rig Play(params float[][] sounds)
        {
            foreach (var s in sounds) for (var i = 0; i < s.Length; i += 160) { Door.Hear(s.AsSpan(i, Math.Min(160, s.Length - i))); Door.Work(); }
            return this;
        }

        /// <summary>Why the take ended. That is known when the words before the silence are; until then the microphone goes on.</summary>
        public ListenEnd? End()
        {
            SpinWait.SpinUntil(() => { if (Ended is null) Door.Hear(new float[160]); return Ended is not null; }, Speed.Enough);
            return Ended;
        }

        public string Words() => Take!.FinishAsync().WaitAsync(Speed.Enough).GetAwaiter().GetResult();
        public void Dispose() { Take?.Dispose(); Door.Dispose(); }
    }

    [Fact]
    public void What_is_said_right_after_the_phrase_is_the_request_and_nothing_else()
    {
        using var rig = new Rig().Play(Room(2), Say("Hey Q open Spotify please"), Room(1.5));
        Assert.Equal(1, rig.Opened);
        Assert.Equal(ListenEnd.Silence, rig.End());
        Assert.Equal("Open Spotify please", rig.Words());
    }

    [Theory]
    [InlineData(1)] [InlineData(4)] [InlineData(15)]
    public void A_pause_after_the_phrase_changes_nothing(int fifths)
    {
        using var rig = new Rig().Play(Room(2), Say("Hey Q"), Room(fifths / 5.0), Say("open Spotify"), Room(1.5));
        Assert.Equal(ListenEnd.Silence, rig.End());
        Assert.Equal("open spotify", rig.Words().ToLowerInvariant());
    }

    [Fact]
    public void The_phrase_alone_is_a_tap_without_words()
    {
        using var rig = new Rig().Play(Room(2), Say("Hey Q"), Room(5.5));
        Assert.Equal(1, rig.Opened);
        Assert.Null(rig.Ended);
        rig.Play(Room(1));
        Assert.Equal(ListenEnd.NoSpeech, rig.Ended);
        Assert.Equal("", rig.Words());
    }

    [Fact]
    public void A_microphone_that_gives_nothing_but_zeros_between_the_words_is_no_trouble()
    {
        using var rig = new Rig().Play(new float[5 * Rate], Say("Hey Q"), new float[Rate], Say("open Spotify"), new float[Rate * 3 / 2]);
        Assert.Equal("open spotify", rig.Words().ToLowerInvariant());
    }

    [Fact]
    public void What_the_second_check_refuses_does_nothing()
    {
        using var rig = new Rig().Play(Room(2), Say("They go."), Room(2), Say("open Spotify please"), Room(2));
        Assert.Equal((0, 2, 2), (rig.Opened, rig.Door.Hits, rig.Door.Refused));
        // And the phrase still counts after it.
        rig.Play(Say("Hey Q open"), Room(1.5));
        Assert.Equal("Open", rig.Words());
    }

    [Theory]
    [InlineData("Hey Q", 1)] [InlineData("Hey Q open", 0)] [InlineData("They go.", 0)]
    public void Of_the_phrase_alone_the_recogniser_may_make_nothing_until_it_hears_it_twice(string said, int opened)
    {
        static IReadOnlyList<HeardPiece> Slow(float[] s) { var p = Read(s); return p.Count(w => w.Text is " Hey" or " They") < 2 ? [] : p; }
        using var rig = new Rig(read: Slow).Play(Room(2), Say(said), Room(3));
        Assert.Equal(opened, rig.Opened);
        Assert.Equal(1 - opened, rig.Door.Hits > 0 && rig.Door.Refused > 0 ? 1 : 0);
    }

    [Theory]
    [InlineData("Thank you", "Thank you", 1)] [InlineData("Thank you", "They cue the music", 0)] [InlineData("Thank you", "Hey Q open", 1)]
    public void Words_that_are_ordinary_English_count_only_when_a_second_look_says_them_again(string first, string then, int opened)
    {
        var reads = 0;
        IReadOnlyList<HeardPiece> Next(float[] _) => [.. (reads++ == 0 ? first : then).Split(' ').Select((w, i) => new HeardPiece(" " + w, 0.6f + 0.2f * i, 0.2f))];
        using var rig = new Rig(read: Next).Play(Room(2), Say("Hey Q"), Room(3));
        Assert.Equal(opened, rig.Opened);
        Assert.True(reads >= 2);
    }

    [Fact]
    public void In_a_silent_room_the_small_model_rests()
    {
        using var rig = new Rig().Play(Room(30), new float[30 * Rate]);
        Assert.True(rig.Small.Heard < 3 * Rate, $"{rig.Small.Heard / (double)Rate:0.0} s of 60");
        Assert.Equal(rig.Small.Ears, rig.Small.Closed);
        Assert.Equal(0, rig.Reads);
        rig.Play(Say("Hey Q open"), Room(1.5));
        Assert.Equal("Open", rig.Words());
    }

    [Fact]
    public void The_first_moment_does_not_count()
    {
        // The end of Cue's own voice, still in the room when the microphone opens.
        using var rig = new Rig().Play(Say("Q")[..(Rate / 5)], Room(3));
        Assert.Equal((0, 0), (rig.Opened, rig.Door.Hits));
    }

    [Fact]
    public void In_a_call_a_heard_phrase_is_nothing()
    {
        var calm = false;
        using var rig = new Rig(calm: () => calm).Play(Room(2), Say("Hey Q open"), Room(2));
        Assert.Equal((0, 1), (rig.Opened, rig.Door.Refused));
        calm = true;
        rig.Play(Say("Hey Q open"), Room(1.5));
        Assert.Equal(1, rig.Opened);
    }

    [Theory]
    [InlineData(0.8f, 1)] [InlineData(null, 1)] [InlineData(0.05f, 0)]
    public void Only_my_voice_asks_about_the_phrase(float? like, int opened)
    {
        using var rig = new Rig(near: _ => Task.FromResult(like)).Play(Room(2), Say("Hey Q"), Room(3));
        Assert.Equal(opened, rig.Opened);
    }

    [Fact]
    public void Nobody_wants_it_any_more()
    {
        using var rig = new Rig { Wanted = false }.Play(Room(2), Say("Hey Q open"), Room(2));
        Assert.True(rig.Door.Done);
        Assert.Equal(1, rig.Opened);
    }

    [Fact]
    public async Task The_microphone_never_waits_for_a_model()
    {
        using var hold = new ManualResetEventSlim();
        using var small = new Small();
        var (opened, got) = (0, new List<float>());
        using var door = new WakeDoor(small, s => { hold.Wait(Speed.Enough); return Read(s); }, _ => { opened++; return s => got.AddRange(s); });
        var work = Task.Run(() => { while (!door.Done) { door.News.WaitOne(20); door.Work(); } });
        // The recogniser stands still from the phrase on, and the sound of four seconds goes by meanwhile.
        float[] all = [.. Room(1), .. Say("Hey Q open Spotify please"), .. Room(3)];
        for (var i = 0; i < all.Length; i += 160) { door.Hear(all.AsSpan(i, Math.Min(160, all.Length - i))); if (i % 1600 == 0) await Task.Delay(1); }
        Assert.Equal(0, opened);
        hold.Set();
        for (var i = 0; i < 3000 && opened == 0; i++) { await Task.Delay(5); door.Hear(new float[160]); }
        await work.WaitAsync(Speed.Enough);
        Assert.Equal(1, opened);
        // Late, but whole: from the end of the phrase on, every sample in its place.
        var at = Rate + 2 * Rate / 5;
        var from = Enumerable.Range(at - Rate / 8, Rate / 4).First(k => all.AsSpan(k, 800).SequenceEqual(got.ToArray().AsSpan(0, 800)));
        Assert.InRange(from, at - Rate / 8, at + Rate / 20);
        Assert.True(all.AsSpan(from).SequenceEqual(got.ToArray().AsSpan(0, all.Length - from)));
    }

    [Fact]
    public void Nothing_of_the_sound_stays()
    {
        var rig = new Rig().Play(Room(1), Say("open Spotify"));
        rig.Door.Dispose();
        rig.Door.Clear();
        var kept = (float[])typeof(WakeDoor).GetField("kept", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(rig.Door)!;
        Assert.All(kept, v => Assert.Equal(0, v));
        Assert.Equal(rig.Small.Ears, rig.Small.Closed);
    }
}
