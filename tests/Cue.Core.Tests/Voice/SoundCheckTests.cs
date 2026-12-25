using System.Collections.Concurrent;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class SoundCheckTests
{
    private const int Rate = Sound.Rate;
    private const string Muted = "The microphone is muted.";

    /// <summary>
    /// A microphone and an owner. When a sentence is shown, the owner "reads" it: a tone whose loudness tells the pretend
    /// recogniser which sentence and which mode it hears.
    /// </summary>
    private sealed class Room : ICheckMicrophone
    {
        public Func<IReadOnlyList<string>, CheckOpened> Opens = modes => new([.. modes]);
        public readonly ConcurrentQueue<string> Opened = [];
        /// <summary>What is heard of a sentence in a mode, by the how-manieth reading.</summary>
        public Func<string, string, int, string> Words = (sentence, _, _) => sentence;
        public Func<int, bool> Reads = _ => true;
        /// <summary>Samples that a mode is ahead of the others.</summary>
        public int Early;
        public int Readings, Closed;
        public bool Disposed, NeverQuiet;
        public Exception? Fail;
        public readonly List<CheckStep> Steps = [];
        public readonly ConcurrentQueue<float[]> Clips = [];
        private IReadOnlyList<string> now = [];
        private volatile string sentence = "";
        public event Action<string, ReadOnlySpan<float>>? Heard;
        public event Action<string>? Broke;
        public void Break(string why) => Broke?.Invoke(why);

        public Task<CheckOpened> OpenAsync(IReadOnlyList<string> modes, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            Opened.Enqueue(string.Join('+', modes));
            var o = Opens(modes);
            now = o.Works;
            return Task.FromResult(o);
        }

        public void Close() { Closed++; now = []; }
        public void Dispose() => Disposed = true;

        private static float Loud(string mode) => mode switch { "speech" => 0.2f, "raw" => 0.3f, _ => 0.1f };

        public string Decode(float[] clip)
        {
            if (Fail is not null) throw Fail;
            Clips.Enqueue(clip);
            var peak = Sound.Peak(clip);
            var mode = MicSounds.All.MinBy(m => Math.Abs(Loud(m) - peak))!;
            return Words(sentence, mode, Readings);
        }

        public void OnStep(CheckStep step)
        {
            lock (Steps) Steps.Add(step);
            if (step.Stage != CheckStage.Reading) return;
            var n = ++Readings;
            sentence = step.Sentence;
            var modes = now;
            _ = Task.Run(() =>
            {
                float[] Sounds(string mode) =>
                [
                    .. new float[Rate / 2 + (mode == "default" ? 0 : Early)],
                    .. Reads(n) ? Enumerable.Range(0, Rate).Select(i => Loud(mode) * (float)Math.Sin(i * 0.2)) : new float[Rate],
                    .. NeverQuiet ? Enumerable.Range(0, 30 * Rate).Select(i => Loud(mode) * (float)Math.Sin(i * 0.2)) : new float[(Reads(n) ? 2 : 6) * Rate],
                ];
                var all = modes.ToDictionary(m => m, Sounds);
                for (var i = 0; i < all.Values.Max(s => s.Length); i += 1600)
                    foreach (var m in modes.Reverse())
                        if (i < all[m].Length) Heard?.Invoke(m, all[m].AsSpan(i, Math.Min(1600, all[m].Length - i)));
            });
        }
    }

    private static async Task<(CheckResult Result, Room Room)> Run(Room room, string current = "default", CancellationToken stop = default)
    {
        using (var check = new SoundCheck(room, room.Decode, new EnergyGate(), current))
        {
            check.Stepped += room.OnStep;
            var result = await check.RunAsync(stop).WaitAsync(Speed.Enough + Speed.Enough);
            Assert.True(room.Closed > 0);
            return (result, room);
        }
    }

    /// <summary>The first word is wrong in all sounds but one.</summary>
    private static string Best(string mode, string sentence, string now) => now == mode ? sentence : "Pose" + sentence[sentence.IndexOf(' ')..];

    [Fact]
    public async Task Compares_the_same_voice_in_all_sounds_at_once()
    {
        var (r, room) = await Run(new() { Words = (s, mode, _) => Best("speech", s, mode) });
        Assert.Null(r.Problem);
        Assert.Equal("speech", r.Verdict!.Use);
        Assert.Equal(["default", "speech", "raw"], r.Verdict.Scores.Select(s => s.Mode));
        var words = SoundCheck.Sentences.Sum(s => WordScore.Words(s).Count);
        Assert.Equal([(words, 6), (words, 0), (words, 6)], r.Verdict.Scores.Select(s => (s.Words, s.Wrong)));
        Assert.Equal(["default+speech+raw"], room.Opened);
        Assert.Equal(6, room.Readings);
        Assert.Empty(r.Missing!);
        Assert.Equal(SoundCheck.Sentences, room.Steps.Where(s => s.Stage == CheckStage.Reading).Select(s => s.Sentence));
        Assert.Equal([1, 2, 3, 4, 5, 6], room.Steps.Where(s => s.Stage == CheckStage.Reading).Select(s => s.At));
        Assert.All(room.Steps.Where(s => s.Stage == CheckStage.Reading), s => Assert.Equal(6, s.Of));
        Assert.True(room.Disposed);
    }

    [Fact]
    public async Task Takes_turns_when_the_streams_do_not_open_together()
    {
        var (r, room) = await Run(new() { Opens = m => m.Count > 1 ? new([m[0]], "busy") : new([.. m]), Words = (s, mode, _) => Best("raw", s, mode) }, "speech");
        Assert.Equal("raw", r.Verdict!.Use);
        Assert.Equal(9, room.Readings);
        // All at once, the two that did not open by themselves, and then the nine readings, each time another one first.
        Assert.Equal(["default+speech+raw", "speech", "raw", "default", "speech", "raw", "speech", "raw", "default", "raw", "default", "speech"], room.Opened);
        Assert.Equal(3, room.Steps.Where(s => s.Stage == CheckStage.Reading).Select(s => s.Sentence).Distinct().Count());
        Assert.Equal([null, SoundCheck.SameAgain, SoundCheck.SameAgain, null], room.Steps.Where(s => s.Stage == CheckStage.Reading).Take(4).Select(s => s.Note));
        Assert.All(r.Verdict.Scores, s => Assert.Equal(SoundCheck.Sentences.Take(3).Sum(x => WordScore.Words(x).Count), s.Words));
    }

    [Fact]
    public async Task A_sound_the_microphone_does_not_have_is_left_out()
    {
        var (r, room) = await Run(new() { Opens = m => new([.. m.Where(x => x != "raw")]) }, "raw");
        Assert.Equal(["raw"], r.Missing!);
        Assert.Equal(["default", "speech"], r.Verdict!.Scores.Select(s => s.Mode));
        Assert.Null(r.Verdict.Use);
        Assert.Equal(["default+speech+raw", "raw", "default+speech"], room.Opened);
        Assert.Equal(6, room.Readings);
    }

    [Fact]
    public async Task Two_sounds_can_take_turns_too()
    {
        var (r, room) = await Run(new() { Opens = m => m.Contains("raw") || m.Count > 1 ? new([]) : new([.. m]) });
        Assert.Equal(6, room.Readings);
        Assert.Equal(2, r.Verdict!.Scores.Count);
    }

    [Fact]
    public async Task One_sound_leaves_nothing_to_choose()
    {
        var (r, room) = await Run(new() { Opens = m => new([.. m.Where(x => x == "default")]) });
        Assert.Equal(SoundCheck.OneSound, r.Problem);
        Assert.Equal(0, room.Readings);
    }

    [Fact]
    public async Task Says_why_there_is_no_microphone()
    {
        var (r, room) = await Run(new() { Opens = _ => new([], "No microphone was found.") });
        Assert.Equal("No microphone was found.", r.Problem);
        Assert.Null(r.Verdict);
        Assert.Equal(0, room.Readings);
        Assert.Equal(SoundCheck.NotFinished, (await Run(new() { Opens = _ => new([]) })).Result.Problem);
    }

    [Fact]
    public async Task A_headset_is_told_apart() => Assert.Equal(SoundCheck.Headset, (await Run(new() { Opens = m => new([.. m], null, true) })).Result.Problem);

    [Fact]
    public async Task A_microphone_that_goes_in_the_middle_ends_it_with_its_sentence()
    {
        var room = new Room();
        room.Words = (s, _, n) => { if (n == 2) room.Break("The microphone is gone."); return s; };
        var (r, _) = await Run(room);
        Assert.Equal("The microphone is gone.", r.Problem);
        Assert.Equal(3, room.Readings);         // the next reading is over at once
    }

    [Fact]
    public async Task A_sound_that_will_not_open_again_ends_it()
    {
        var opened = 0;
        var (r, _) = await Run(new() { Opens = m => m.Count > 1 ? new([]) : ++opened > 5 ? new([], Muted) : new([.. m]) });
        Assert.Equal(Muted, r.Problem);
    }

    [Fact]
    public async Task Asks_once_more_when_nobody_read()
    {
        var (r, room) = await Run(new() { Reads = n => n != 1, Words = (s, _, n) => n == 1 ? "" : s });
        Assert.NotNull(r.Verdict);
        Assert.Equal(7, room.Readings);
        Assert.Equal([null, SoundCheck.OnceMore, null], room.Steps.Where(s => s.Stage == CheckStage.Reading).Take(3).Select(s => s.Note));
        Assert.All(r.Verdict!.Scores, s => Assert.Equal(0, s.Wrong));
    }

    [Fact]
    public async Task Ends_when_nobody_is_there()
    {
        var (r, room) = await Run(new() { Reads = _ => false, Words = (_, _, _) => "" });
        Assert.Equal(SoundCheck.Nobody, r.Problem);
        Assert.Equal(2, room.Readings);
        Assert.Empty(room.Clips);               // silence is not even given to the recogniser
    }

    [Fact]
    public async Task Something_else_is_read_again_and_then_counts()
    {
        var (r, room) = await Run(new() { Words = (s, _, n) => n is 2 or 3 ? "Sorry, the phone was ringing" : s });
        Assert.Equal(7, room.Readings);
        Assert.Equal(SoundCheck.SomethingElse, room.Steps.Where(s => s.Stage == CheckStage.Reading).ElementAt(2).Note);
        Assert.All(r.Verdict!.Scores, s => Assert.Equal(8, s.Wrong));
        Assert.Null(r.Verdict.Use);
    }

    [Fact]
    public async Task One_sound_that_hears_nonsense_is_not_the_owners_fault()
    {
        var (r, room) = await Run(new() { Words = (s, mode, _) => mode == "raw" ? "" : s }, "raw");
        Assert.Equal(6, room.Readings);
        Assert.Equal("default", r.Verdict!.Use);
        Assert.Equal(0, r.Verdict.Scores[2].Right);
    }

    [Fact]
    public async Task Streams_that_began_at_different_moments_give_the_same_clip()
    {
        var (_, room) = await Run(new() { Early = Rate / 4 });
        // The clips end 128 ms after the voice and begin with the take, so only the earlier start of the others may show.
        var longest = room.Clips.GroupBy(c => Math.Round(Sound.Peak(c), 1)).Select(g => g.Max(c => c.Length)).ToList();
        Assert.Equal(3, longest.Count);
        Assert.InRange(longest.Max() - longest.Min(), 0, Rate / 4 + 2 * VoiceGate.Frame);
    }

    [Fact]
    public async Task A_room_that_never_gets_quiet_does_not_hold_it_up()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (r, room) = await Run(new() { NeverQuiet = true });
        Assert.NotNull(r.Verdict);
        Assert.Equal(6, room.Readings);
        // By the amount of sound, not by the clock: that would be six times 15 seconds.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(45), $"{clock.Elapsed}");
        Assert.All(room.Clips, c => Assert.InRange(c.Length, 1, 17 * Rate));
    }

    [Fact]
    public async Task A_recogniser_that_fails_is_a_sentence_and_not_a_verdict()
    {
        var (r, _) = await Run(new() { Fail = new InvalidOperationException("no") });
        Assert.Equal(SoundCheck.NotFinished, r.Problem);
        Assert.Null(r.Verdict);
    }

    [Fact]
    public async Task A_microphone_that_throws_is_a_sentence() =>
        Assert.Equal(SoundCheck.NotFinished, (await Run(new() { Opens = _ => throw new InvalidOperationException("driver") })).Result.Problem);

    [Fact]
    public async Task Closing_stops_it_at_once_and_says_nothing()
    {
        using var stop = new CancellationTokenSource();
        var room = new Room { Reads = _ => false };
        using var check = new SoundCheck(room, room.Decode, new EnergyGate(), "default");
        var reading = new TaskCompletionSource();
        check.Stepped += s => { if (s.Stage == CheckStage.Reading) reading.TrySetResult(); };      // nobody reads, no sound comes
        var run = check.RunAsync(stop.Token);
        await reading.Task.WaitAsync(Speed.Enough);
        stop.Cancel();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((null, null), (r.Verdict, r.Problem));
        Assert.True(room.Closed > 0);
    }

    [Fact]
    public async Task Disposing_stops_it_too_and_it_runs_only_once()
    {
        var room = new Room();
        var check = new SoundCheck(room, room.Decode, new EnergyGate(), "default");
        var reading = new TaskCompletionSource();
        check.Stepped += s => { if (s.Stage == CheckStage.Reading) reading.TrySetResult(); };
        var run = check.RunAsync();
        await reading.Task.WaitAsync(Speed.Enough);
        Assert.Equal(SoundCheck.NotFinished, (await check.RunAsync()).Problem);
        check.Dispose();
        check.Dispose();
        Assert.Null((await run.WaitAsync(TimeSpan.FromSeconds(5))).Problem);
        Assert.True(room.Disposed);
    }

    [Theory]
    [InlineData(true, 3, 6)]
    [InlineData(true, 2, 6)]
    [InlineData(false, 3, 9)]
    [InlineData(false, 2, 6)]
    public void Every_sound_gets_the_same_sentences(bool together, int count, int readings)
    {
        var modes = MicSounds.All.Take(count).ToList();
        var plan = SoundCheck.Plan(modes, together);
        Assert.Equal(readings, plan.Count);
        foreach (var m in modes) Assert.Equal(SoundCheck.Sentences.Take(together ? 6 : 3), plan.Where(p => p.Modes.Contains(m)).Select(p => p.Sentence));
        if (!together) Assert.Equal(count, plan.Where((_, i) => i % count == 0).Select(p => p.Modes[0]).Distinct().Count());
    }
}
