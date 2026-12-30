using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>
/// "Hey Cue" on slow and fast computers: the same recording must give the listener the same sound and the owner the same words. Slow is played, not waited
/// for: while a model works, so much more of the recording comes in. Every word is a tone of its own pitch.
/// </summary>
public class WakeSpeedTests
{
    private const int Rate = Sound.Rate;
    private static readonly string[] Known = ["Hey", "Q", "open", "Spotify", "please", "They", "go"];
    private static readonly int[] Speeds = [0, 50, 300, 900, 2000];

    private static float[] Say(string words) => [.. words.Split(' ').SelectMany(w => Enumerable.Range(0, Rate / 5)
        .Select(i => (float)(0.14 * Math.Sin(2 * Math.PI * (300 + 150 * Array.IndexOf(Known, w)) * i / Rate))))];
    private static float[] Room(double seconds, int seed = 3) { var r = new Random(seed); return [.. Enumerable.Range(0, (int)(seconds * Rate)).Select(_ => (r.NextSingle() - 0.5f) * 0.001f)]; }

    /// <summary>The words by their pitch. As with the real recogniser, a clip of another length puts them at slightly other places.</summary>
    private static List<HeardPiece> Read(float[] sound)
    {
        const int step = Rate / 50;
        var (pieces, now, since) = (new List<HeardPiece>(), -1, 0);
        var off = sound.Length / 1600 % 4 * 0.02f;
        for (var i = 0; i <= sound.Length / step; i++)
        {
            var word = -1;
            if (i < sound.Length / step && Sound.Rms(sound.AsSpan(i * step, step)) > 0.01f)
            {
                var crossed = 0;
                for (var k = i * step + 1; k < (i + 1) * step; k++) if (sound[k - 1] < 0 != sound[k] < 0) crossed++;
                word = Math.Clamp((int)Math.Round((crossed * 25.0 - 300) / 150), 0, Known.Length - 1);
            }
            if (word == now) continue;
            if (now >= 0 && i - since >= 5) pieces.Add(new(" " + Known[now], since * 0.02f + off, (i - since) * 0.02f));
            (now, since) = (word, i);
        }
        return pieces;
    }

    private sealed class Loud : IVoiceGate { public bool Hear(ReadOnlySpan<float> frame) => Sound.Rms(frame) > 0.01f; public void Reset() { } }

    /// <summary>Speaks up after 0.4 s of anything loud.</summary>
    private sealed class Small(Action onHit, Action onPiece) : IPhraseModel, IPhraseEar
    {
        private int loud;
        public IPhraseEar Listen() { loud = 0; return this; }
        public bool Hear(float[] sound)
        {
            onPiece();
            var hit = false;
            for (var i = 0; i + 320 <= sound.Length; i += 320) { loud = Sound.Rms(sound.AsSpan(i, 320)) > 0.01f ? loud + 1 : 0; hit |= loud == 20; }
            if (hit) onHit();
            return hit;
        }
        public void Dispose() { }
    }

    private sealed record Heard(int Opened, float[] Sound, string Words, ListenEnd? Ended);

    /// <param name="look">How long each look of the big recogniser takes, in ms of the recording.</param>
    /// <param name="spot">The same for the small model when it speaks up, and <paramref name="piece"/> for every 100 ms that it hears.</param>
    /// <param name="sees">Which looks see the phrase at all, counted from 1; null: all.</param>
    private static Heard At(float[] all, int look, int spot = 0, int piece = 0, Func<int, bool>? sees = null, int? near = null, Func<int>? onSpot = null)
    {
        var (at, opened, looks) = (0, 0, 0);
        var got = new List<float>();
        Listener? take = null;
        ListenEnd? ended = null;
        WakeDoor door = null!;
        void Come(int ms) { for (var n = ms / 10; n > 0 && at < all.Length; n--, at += 160) door.Hear(all.AsSpan(at, Math.Min(160, all.Length - at))); }
        door = new(new Small(() => Come(onSpot?.Invoke() ?? spot), () => Come(piece)), s =>
        {
            if (Volatile.Read(ref take) is not null) return Read(s);       // the listener's thread
            Come(look);
            return sees?.Invoke(++looks) == false ? [] : Read(s);
        }, d =>
        {
            opened++;
            var gate = new Loud();
            var l = new Listener(d.Words, gate, 600, true);
            l.Ended += why => ended ??= why;
            d.Prime(gate);
            Volatile.Write(ref take, l);
            return s => { got.AddRange(s); l.Hear(s); };
        }, near is { } ms ? _ => { Come(ms); return Task.FromResult<float?>(0.9f); } : null);
        while (at < all.Length && !door.Done) { Come(10); if (!door.Done) door.Work(); }
        while (at < all.Length) Come(10);
        var words = "";
        if (take is not null)
        {
            // The recording is over, the microphone is not.
            Assert.True(SpinWait.SpinUntil(() => { take.Hear(new float[160]); return ended is not null; }, Speed.Enough));
            words = take.FinishAsync().WaitAsync(Speed.Enough).GetAwaiter().GetResult();
            take.Dispose();
        }
        door.Dispose();
        return new(opened, [.. got], words, ended);
    }

    /// <summary>Nothing lost and nothing twice: what was heard is the rest of the recording from one place on.</summary>
    private static int Place(float[] all, Heard heard)
    {
        Assert.True(all.AsSpan(all.Length - heard.Sound.Length).SequenceEqual(heard.Sound));
        return all.Length - heard.Sound.Length;
    }

    /// <param name="first">The look that sees the phrase first: 1 at once, 2 the second one, 3 the one that hears the same sound twice.</param>
    [Theory]
    [InlineData("in one breath", 1)] [InlineData("in one breath", 2)] [InlineData("after a pause", 1)] [InlineData("after a pause", 2)] [InlineData("after a pause", 3)]
    public void One_recording_gives_the_same_sound_and_the_same_words_however_slow_the_models_are(string said, int first)
    {
        float[] all = said == "in one breath" ? [.. Room(2), .. Say("Hey Q open Spotify please"), .. Room(12, 4)] : [.. Room(2), .. Say("Hey Q"), .. Room(1.5, 5), .. Say("open Spotify please"), .. Room(12, 4)];
        var quick = At(all, 0, sees: n => n >= first);
        Assert.Equal(1, quick.Opened);
        Assert.Equal(("open spotify please", ListenEnd.Silence), (quick.Words.ToLowerInvariant(), quick.Ended));
        // It begins where the phrase ends.
        Assert.InRange(Place(all, quick) - (2 * Rate + 2 * Rate / 5), -Rate / 10, Rate / 5);
        foreach (var look in Speeds)
            foreach (var spot in Speeds)
            {
                var slow = At(all, look, spot, sees: n => n >= first);
                Assert.True(quick.Sound.AsSpan().SequenceEqual(slow.Sound), $"looks of {look} ms, small model {spot} ms: from {Place(all, slow)} and not {Place(all, quick)}");
                Assert.Equal((quick.Words, quick.Ended), (slow.Words, slow.Ended));
            }
    }

    [Fact]
    public void Asking_whose_voice_it_is_may_take_long_too()
    {
        float[] all = [.. Room(2), .. Say("Hey Q open Spotify please"), .. Room(14, 4)];
        var quick = At(all, 0, near: 0);
        Assert.Equal(1, quick.Opened);
        foreach (var ms in Speeds)
            Assert.True(quick.Sound.AsSpan().SequenceEqual(At(all, ms, near: ms).Sound), $"{ms} ms");
    }

    [Theory]
    [InlineData(5_000, 1)] [InlineData(8_000, 0)] [InlineData(40_000, 0)]
    public void Later_than_the_sound_is_kept_it_is_nothing_and_never_half_of_it(int look, int opened)
    {
        float[] all = [.. Room(3), .. Say("Hey Q open Spotify please"), .. Room(60, 4)];
        var slow = At(all, look);
        Assert.Equal(opened, slow.Opened);
        if (opened == 1) Assert.True(At(all, 0).Sound.AsSpan().SequenceEqual(slow.Sound));
    }

    [Fact]
    public void After_one_that_came_too_late_the_next_one_counts()
    {
        float[] all = [.. Room(3), .. Say("Hey Q open"), .. Room(50, 4), .. Say("Hey Q open Spotify please"), .. Room(10, 5)];
        var spots = 0;
        // The first time a model stands still for half a minute, as right after the PC slept.
        var heard = At(all, 0, onSpot: () => spots++ == 0 ? 30_000 : 0);
        Assert.Equal((1, "open spotify please"), (heard.Opened, heard.Words.ToLowerInvariant()));
        Place(all, heard);
    }

    /// <summary>One that needs more than 100 ms for 100 ms of sound never catches up, and leaves out what is too old. Then it wakes late or not at all, but whole.</summary>
    [Theory]
    [InlineData(50)] [InlineData(90)] [InlineData(120)] [InlineData(300)]
    public void A_small_model_that_cannot_keep_up_still_loses_nothing_of_a_request(int piece)
    {
        float[] all = [.. Room(2), .. Say("Hey Q open Spotify please"), .. Room(1.5, 6), .. Say("Hey Q open Spotify please"), .. Room(20, 4)];
        var heard = At(all, 300, piece: piece);
        if (heard.Opened == 0) { Assert.True(piece > 100); return; }
        Place(all, heard);
        Assert.Equal("open spotify please", heard.Words.ToLowerInvariant());
    }
}
