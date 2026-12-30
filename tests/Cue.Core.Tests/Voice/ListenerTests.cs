using System.Collections.Concurrent;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class ListenerTests
{
    private const int Rate = Sound.Rate;

    /// <summary>
    /// A pretend recogniser: one word per 100 ms burst of tone it finds, so what was decoded can be read from the words.
    /// </summary>
    private sealed class Pretend
    {
        public readonly ConcurrentQueue<double> Clips = [];
        public int DelayMs;
        public Exception? Fail;

        public string Decode(float[] x)
        {
            Clips.Enqueue((double)x.Length / Rate);
            if (DelayMs > 0) Thread.Sleep(DelayMs);
            if (Fail is not null) throw Fail;
            var words = new List<string>();
            var on = false;
            for (var i = 0; i + 160 <= x.Length; i += 160)
            {
                var loud = Sound.Rms(x.AsSpan(i, 160)) > 0.05f;
                if (loud && !on) words.Add("w");
                on = loud;
            }
            return string.Join(' ', words);
        }
    }

    private static float[] Quiet(double seconds)
    {
        var random = new Random(1);
        return [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(_ => (float)(random.NextDouble() * 0.002 - 0.001))];
    }

    /// <summary>Words of 200 ms with 100 ms between them.</summary>
    private static float[] Words(int count) =>
        [.. Enumerable.Range(0, count).SelectMany(_ => Enumerable.Range(0, Rate / 5).Select(i => (float)(0.3 * Math.Sin(i * 0.2))).Concat(Quiet(0.1)))];

    /// <summary>Feeds sound as fast as the listener can take it, but lets its thread keep up.</summary>
    private static void Play(Listener l, params float[][] sounds)
    {
        foreach (var x in sounds)
            for (var i = 0; i < x.Length; i += 320) { l.Hear(x.AsSpan(i, Math.Min(320, x.Length - i))); if (i % 3200 == 0) Thread.Sleep(2); }
        // After a tap, sound behind a silence waits for the words before it, and on a slow machine those come after the last sound.
        l.CaughtUp();
    }

    private static async Task<string> End(Listener l)
    {
        var done = l.FinishAsync();
        for (var i = 0; i < 100 && !done.IsCompleted; i++) { l.Hear(Quiet(0.02)); await Task.Delay(1); }
        return await done.WaitAsync(Speed.Enough);
    }

    [Fact]
    public async Task Hears_all_words_and_shows_them_on_the_way()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        var seen = new ConcurrentQueue<string>();
        l.Partial += seen.Enqueue;
        Play(l, Quiet(0.3), Words(10));
        Assert.Equal(string.Join(' ', Enumerable.Repeat("w", 10)), (await End(l)).ToLowerInvariant());
        Assert.NotEmpty(seen);
        Assert.True(seen.First().Length < 19);
    }

    [Fact]
    public async Task A_pause_is_decoded_ahead_so_the_end_costs_nothing()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        Play(l, Quiet(0.3), Words(3), Quiet(0.4));
        await Task.Delay(100);
        var before = p.Clips.Count;
        Assert.Equal("W w w", await End(l));
        Assert.Equal(before, p.Clips.Count);
    }

    // ---- several seconds at once, as after "Hey Cue" on a slow computer ----

    /// <summary>The end follows from the sound and the words, and not from whether the words were there in time.</summary>
    [Theory]
    [InlineData("what's the weather in Berlin", 4, "What's the weather in Berlin")]       // "in" wants more, so the pause is not the end
    [InlineData("open Spotify please", 2, "Open Spotify")]                               // this one is, and what comes after it is not taken along
    public async Task Whether_a_silence_ends_the_take_does_not_depend_on_how_fast_the_words_come(string said, int before, string heard)
    {
        var names = said.Split(' ');
        float[] all = [.. Quiet(0.3), .. Words(before), .. Quiet(0.6), .. Words(names.Length - before), .. Quiet(2)];
        foreach (var delay in new[] { 0, 50, 300 })
            foreach (var atOnce in new[] { all.Length, 320 })
            {
                var p = new Pretend { DelayMs = delay };
                using var l = new Listener(x => string.Join(' ', names.Take(p.Decode(x).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)), new EnergyGate(), 600, true);
                var ended = 0;
                l.Ended += _ => Interlocked.Increment(ref ended);
                for (var i = 0; i < all.Length; i += atOnce) l.Hear(all.AsSpan(i, Math.Min(atOnce, all.Length - i)));
                Assert.True(SpinWait.SpinUntil(() => { l.Hear(new float[160]); return Volatile.Read(ref ended) > 0; }, Speed.Enough));
                l.Hear(all);        // before anybody has called FinishAsync
                Assert.Equal(heard, await End(l));
                Assert.Equal(1, ended);
            }
    }

    [Fact]
    public async Task A_key_that_ends_the_take_while_sound_waits_loses_nothing_of_it()
    {
        using var go = new ManualResetEventSlim();
        var p = new Pretend();
        using var l = new Listener(x => { go.Wait(Speed.Enough); return p.Decode(x); }, new EnergyGate(), 600, true);
        l.Hear([.. Quiet(0.3), .. Words(2), .. Quiet(0.8), .. Words(2), .. Quiet(0.3)]);
        var done = l.FinishAsync();
        go.Set();
        Assert.Equal("W w w w", await done.WaitAsync(Speed.Enough));
    }

    [Fact]
    public async Task Sound_does_not_wait_for_ever_for_a_recogniser_that_hangs()
    {
        using var go = new ManualResetEventSlim();
        using var l = new Listener(_ => { go.Wait(Speed.Enough); return "w"; }, new EnergyGate(), 600, true);
        var ended = 0;
        l.Ended += _ => ended++;
        l.Hear([.. Quiet(0.3), .. Words(2), .. Quiet(9)]);
        Assert.Equal(0, ended);
        l.Hear(Quiet(3));
        Assert.Equal(1, ended);
        go.Set();
        await End(l);
    }

    // ---- a pause that may be the end ----

    [Fact]
    public async Task A_pause_tells_the_words_that_the_take_would_end_with_and_only_once()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        var pauses = new ConcurrentQueue<string>();
        l.Settled += pauses.Enqueue;
        Play(l, Quiet(0.3), Fluent(3), Quiet(0.4));
        Assert.True(SpinWait.SpinUntil(() => !pauses.IsEmpty, Speed.Enough));
        Play(l, Quiet(1.5));
        await Task.Delay(100);
        var said = Assert.Single(pauses);
        Assert.Equal(said, await End(l));
        Assert.Single(pauses);
    }

    [Fact]
    public async Task Each_pause_with_more_words_is_told_and_nothing_while_the_owner_talks()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        var pauses = new ConcurrentQueue<string>();
        l.Settled += pauses.Enqueue;
        // The gaps of Words are pauses already, once the gate has taken its two frames to begin again. Fluent talk has shorter ones.
        float[] fluent = [.. Enumerable.Range(0, 12).SelectMany(_ => Words(1)[..(Rate / 4)])];
        Play(l, Quiet(0.3), fluent);
        await Task.Delay(100);
        Assert.Empty(pauses);
        Play(l, Quiet(0.4));
        Assert.True(SpinWait.SpinUntil(() => pauses.Count == 1, Speed.Enough));
        Play(l, Fluent(2), Quiet(0.4));
        Assert.True(SpinWait.SpinUntil(() => pauses.Count == 2, Speed.Enough));
        Assert.Equal(12, pauses.First().Split(' ').Length);
        Assert.Equal(pauses.Last(), await End(l));
        Assert.Equal(14, pauses.Last().Split(' ').Length);
    }

    // ---- a pause that begins while the live words are being decoded ----

    /// <summary>A recogniser whose first decode, one for the live words, only ends when the test says so.</summary>
    private sealed class Held
    {
        public readonly Pretend Inner = new();
        public readonly ManualResetEventSlim First = new(), Go = new();
        public Exception? Fail;
        public int Most;
        private int now, calls;

        public string Decode(float[] x)
        {
            var most = Interlocked.Increment(ref now);
            for (var seen = Most; most > seen && Interlocked.CompareExchange(ref Most, most, seen) != seen; seen = Most) { }
            try
            {
                if (Interlocked.Increment(ref calls) > 1) return Inner.Decode(x);
                First.Set();
                Assert.True(Go.Wait(Speed.Enough));
                return Fail is null ? Inner.Decode(x) : throw Fail;
            }
            finally { Interlocked.Decrement(ref now); }
        }
    }

    /// <summary>Words with gaps too short for a pause.</summary>
    private static float[] Fluent(int count) => [.. Enumerable.Range(0, count).SelectMany(_ => Words(1)[..(Rate / 4)])];

    [Fact]
    public async Task A_pause_is_decoded_at_once_while_a_decode_for_the_live_words_still_runs()
    {
        var p = new Held();
        using var l = new Listener(p.Decode, new EnergyGate());
        var (shown, pauses) = (new ConcurrentQueue<string>(), new ConcurrentQueue<string>());
        l.Partial += shown.Enqueue;
        l.Settled += pauses.Enqueue;
        Play(l, Quiet(0.3), Fluent(6));
        Assert.True(p.First.Wait(Speed.Enough));
        Play(l, Fluent(6), Quiet(0.4));
        Assert.True(SpinWait.SpinUntil(() => !pauses.IsEmpty, Speed.Enough), "the pause waited");
        Assert.False(p.Go.IsSet);
        Assert.Equal(12, pauses.Single().Split(' ').Length);
        // What comes back now is older than what is shown.
        p.Go.Set();
        await Task.Delay(100);
        Assert.Equal(12, Assert.Single(shown).Split(' ').Length);
        Assert.Equal(pauses.Single(), await End(l));
        Assert.Equal(2, p.Most);
    }

    [Fact]
    public async Task The_end_of_a_take_does_not_wait_for_the_live_words_either()
    {
        var p = new Held();
        using var l = new Listener(p.Decode, new EnergyGate());
        Play(l, Quiet(0.3), Fluent(6));
        Assert.True(p.First.Wait(Speed.Enough));
        Play(l, Fluent(3));
        Assert.Equal(9, (await End(l)).Split(' ').Length);
        Assert.False(p.Go.IsSet);
        p.Go.Set();
    }

    [Fact]
    public async Task Never_more_than_one_decode_for_the_live_words()
    {
        var p = new Held();
        using var l = new Listener(p.Decode, new EnergyGate());
        Play(l, Quiet(0.3), Fluent(20));            // five seconds of talk: more than ten would have begun
        await Task.Delay(50);
        Assert.Equal(1, p.Most);
        Assert.Empty(p.Inner.Clips);
        p.Go.Set();
        Assert.Equal(20, (await End(l)).Split(' ').Length);
    }

    [Fact]
    public async Task A_recogniser_that_breaks_on_the_live_words_ends_the_take()
    {
        var p = new Held { Fail = new InvalidOperationException() };
        p.Go.Set();
        using var l = new Listener(p.Decode, new EnergyGate(), 900, true);
        var end = new TaskCompletionSource<ListenEnd>();
        l.Ended += e => end.TrySetResult(e);
        Play(l, Quiet(0.3), Fluent(6));
        Assert.Equal(ListenEnd.Failed, await end.Task.WaitAsync(Speed.Enough));
        Assert.Equal("", await l.FinishAsync().WaitAsync(Speed.Enough));
    }

    [Fact]
    public async Task No_pause_is_told_for_silence_or_once_the_take_is_ending()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        var pauses = new ConcurrentQueue<string>();
        l.Settled += pauses.Enqueue;
        Play(l, Quiet(1));
        Play(l, Fluent(3));            // the gaps of Words can be pauses for one frame, and then it depends on the clock
        Assert.Equal("W w w", await End(l));
        await Task.Delay(50);
        Assert.Empty(pauses);
    }

    [Fact]
    public async Task The_last_word_may_come_after_the_key()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        Play(l, Quiet(0.3), Words(3));
        var last = Words(1);
        Play(l, last[..1600]);
        var done = l.FinishAsync();
        Play(l, last[1600..], Quiet(0.4));
        Assert.Equal("W w w w", await done.WaitAsync(Speed.Enough));
    }

    [Fact]
    public async Task Silence_gives_no_words_and_asks_nobody()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        Play(l, Quiet(1));
        Assert.Equal("", await End(l));
        Assert.Empty(p.Clips);
        Assert.False(l.Spoke);
    }

    [Fact]
    public async Task Hands_free_ends_after_silence()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate(), 900, true);
        var end = new TaskCompletionSource<ListenEnd>();
        l.Ended += e => end.TrySetResult(e);
        Play(l, Quiet(0.5), Words(3), Quiet(0.6));
        Assert.False(end.Task.IsCompleted);
        Play(l, Words(2), Quiet(0.6));
        Assert.False(end.Task.IsCompleted);
        Play(l, Quiet(0.5));
        Assert.Equal(ListenEnd.Silence, await end.Task.WaitAsync(Speed.Enough));
        Assert.Equal("W w w w w", await End(l));
    }

    [Fact]
    public void Hands_free_waits_longer_for_an_unfinished_request()
    {
        using var l = new Listener(_ => "what's the weather in", new EnergyGate(), 900, true);
        ListenEnd? end = null;
        l.Ended += e => end = e;
        Play(l, Quiet(0.5), Words(3), Quiet(0.8));
        Thread.Sleep(50);
        Play(l, Quiet(0.6));
        Assert.Null(end);
        Play(l, Quiet(0.8));
        Assert.Equal(ListenEnd.Silence, end);
    }

    [Fact]
    public async Task Hands_free_gives_up_when_nobody_speaks()
    {
        using var l = new Listener(new Pretend().Decode, new EnergyGate(), 900, true);
        ListenEnd? end = null;
        l.Ended += e => end = e;
        Play(l, Quiet(5.9));
        Assert.Null(end);
        Play(l, Quiet(0.2));
        Assert.Equal(ListenEnd.NoSpeech, end);
        Assert.Equal("", await End(l));
    }

    [Fact]
    public async Task Holding_does_not_end_by_itself()
    {
        using var l = new Listener(new Pretend().Decode, new EnergyGate());
        var ends = 0;
        l.Ended += _ => ends++;
        Play(l, Words(3), Quiet(12));
        Assert.Equal(0, ends);
        l.HandsFree = true;             // a tap: the same take goes on hands-free
        Play(l, Quiet(0.1));
        Assert.Equal(1, ends);
        Assert.Equal("W w w", await End(l));
    }

    [Fact]
    public async Task A_long_take_is_cut_at_pauses_and_loses_nothing()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        for (var i = 0; i < 8; i++) { Play(l, Words(12), Quiet(0.4)); Thread.Sleep(20); }
        Assert.Equal(96, (await End(l)).Split(' ').Length);
        Assert.True(p.Clips.Max() < 17, $"longest clip {p.Clips.Max()} s");
    }

    [Fact]
    public async Task Two_minutes_are_the_most()
    {
        using var l = new Listener(new Pretend().Decode, new EnergyGate(), 900, true);
        var ends = new List<ListenEnd>();
        l.Ended += ends.Add;
        for (var i = 0; i < 50; i++) Play(l, Words(9));
        Assert.Contains(ListenEnd.TooLong, ends);
        Assert.InRange(l.Length.TotalSeconds, 119.9, 120.1);
        Assert.NotEqual("", await End(l));
    }

    [Fact]
    public async Task Cancel_gives_nothing_and_leaves_at_once()
    {
        var p = new Pretend { DelayMs = 300 };
        var l = new Listener(p.Decode, new EnergyGate());
        var seen = 0;
        l.Partial += _ => seen++;
        Play(l, Quiet(0.3), Words(4));
        await Task.Delay(30);
        var done = l.FinishAsync();
        l.Cancel();
        Assert.True(done.IsCompleted);
        Assert.Equal("", await done);
        await Task.Delay(400);
        Assert.Equal(0, seen);
        l.Hear(Quiet(0.1));
    }

    [Fact]
    public async Task A_broken_recogniser_ends_the_take_instead_of_hanging()
    {
        var p = new Pretend { Fail = new InvalidOperationException() };
        using var l = new Listener(p.Decode, new EnergyGate(), 900, true);
        var end = new TaskCompletionSource<ListenEnd>();
        l.Ended += e => end.TrySetResult(e);
        Play(l, Quiet(0.3), Words(4));
        Assert.Equal(ListenEnd.Failed, await end.Task.WaitAsync(Speed.Enough));
        Assert.Equal("", await l.FinishAsync().WaitAsync(Speed.Enough));
    }

    [Fact]
    public async Task A_microphone_that_stops_does_not_hold_up_the_end()
    {
        using var l = new Listener(new Pretend().Decode, new EnergyGate());
        Play(l, Quiet(0.3), Words(3));
        Assert.Equal("W w w", await l.FinishAsync().WaitAsync(Speed.Enough));    // no more sound comes
    }

    /// <summary>The words of a take when each clip is a word of its own, so that another clip gives another answer.</summary>
    private static async Task<string> ClipsOf(int delayMs, bool handsFree, Func<int, float[]> more, params float[][] sounds)
    {
        string Decode(float[] x)
        {
            Thread.Sleep(delayMs);
            var hash = new HashCode();
            hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(x));
            return $"clip{x.Length}x{(uint)hash.ToHashCode()}";
        }
        using var l = new Listener(Decode, new EnergyGate(), 900, handsFree);
        Play(l, sounds);
        var done = l.FinishAsync();
        // Not with Task.Delay: among thousands of tests it was seen to come back half a second late. To the listener that is a microphone that
        // stopped, and it rightly ends the take there.
        for (var i = 0; i < 40 && !done.IsCompleted; i++) { l.Hear(more(i)); Thread.Sleep(1); }
        return await done.WaitAsync(Speed.Enough);
    }

    [Theory]
    [InlineData(1)]         // the key comes up right after a word
    [InlineData(2)]         // in the middle of a pause
    [InlineData(3)]         // before the last word is over
    [InlineData(4)]         // a long take that is cut
    [InlineData(5)]         // after a tap
    public async Task One_recording_gives_the_same_clip_however_slow_the_decoding_is(int take)
    {
        var room = Quiet(0.02);
        var word = Words(1);
        float[][] sounds = take switch
        {
            2 => [Quiet(0.3), Words(4), Quiet(0.1)],
            3 => [Quiet(0.3), Words(3), word[..1600]],
            4 => [Quiet(0.3), .. Enumerable.Range(0, 5).SelectMany(_ => new[] { Words(12), Quiet(0.4) }), Words(2)],
            5 => [Quiet(0.5), Words(3), Quiet(1)],
            _ => [Quiet(0.3), Words(4)],
        };
        float[] More(int i) => take == 3 && 1600 + i * 320 + 320 <= word.Length ? word[(1600 + i * 320)..(1920 + i * 320)] : room;
        var fast = await ClipsOf(0, take == 5, More, sounds);
        Assert.StartsWith("Clip", fast);
        foreach (var delay in new[] { 5, 40, 150 }) Assert.Equal(fast, await ClipsOf(delay, take == 5, More, sounds));
        if (take == 4) Assert.True(fast.Split(' ').Length > 1, "was not cut");
    }

    [Fact]
    public async Task Every_clip_has_silence_before_the_first_sound_and_behind_the_last()
    {
        float[] last = [];
        using var l = new Listener(x => { last = x; return "words"; }, new EnergyGate());
        Play(l, Words(5));          // the owner was faster than the microphone
        await End(l);
        var first = Array.FindIndex(last, v => Math.Abs(v) > 0.05f);
        var end = Array.FindLastIndex(last, v => Math.Abs(v) > 0.05f);
        Assert.InRange(first * 1000 / Rate, 500, 510);
        Assert.InRange((last.Length - end) * 1000 / Rate, 400, 700);
    }

    [Fact]
    public async Task Who_holds_the_key_and_thinks_first_loses_nothing()
    {
        var p = new Pretend();
        using var l = new Listener(p.Decode, new EnergyGate());
        Play(l, Quiet(13), Words(20));      // six seconds without a pause to cut at
        Assert.Equal(20, (await End(l)).Split(' ').Length);
        Assert.True(p.Clips.Max() < 9, $"longest clip {p.Clips.Max()} s");
    }

    [Fact]
    public async Task A_long_silence_with_the_key_held_is_in_no_clip()
    {
        var p = new Pretend();
        var empty = 0;
        using var l = new Listener(x => { var words = p.Decode(x); if (words.Length == 0) Interlocked.Increment(ref empty); return words; }, new EnergyGate());
        Play(l, Words(24), Quiet(30), Words(6), Quiet(7), Words(3));        // seven seconds of talk, half a minute to think, two more, and again
        Assert.Equal(33, (await End(l)).Split(' ').Length);
        Assert.Equal(0, empty);
        // Seven seconds of talk with the silence around every clip, and nothing of the thinking.
        Assert.True(p.Clips.Max() < 9, $"longest clip {p.Clips.Max()} s");
    }

    [Fact]
    public void Levels_come_about_thirty_times_a_second()
    {
        using var l = new Listener(new Pretend().Decode, new EnergyGate());
        var levels = new List<double>();
        l.Level += levels.Add;
        Play(l, Quiet(1), Words(3));
        Assert.InRange(levels.Count, 57, 61);
        Assert.All(levels, v => Assert.InRange(v, 0, 1));
        Assert.True(levels.Take(25).Average() < 0.1 && levels.Max() > 0.9);
    }
}
