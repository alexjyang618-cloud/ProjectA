using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public sealed class TakeStoreTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cue-takes-" + Guid.NewGuid().ToString("N"));
    private bool on = true;
    private readonly TakeStore store;
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    public TakeStoreTests() => store = new(folder, () => on, "1.2.3");
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    private static KeptTake Take(int second) => new() { When = Noon.AddSeconds(second), Heard = "Take " + second };
    private string[] Names(string pattern = "*") => Directory.Exists(folder) ? [.. Directory.GetFiles(folder, pattern).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)] : [];

    [Fact]
    public void A_take_is_a_sound_and_what_was_heard_under_one_name()
    {
        Assert.True(store.Keep(Take(0), [0, 0.5f, -1]));
        Assert.Equal(["take-20261224-120000-000.json", "take-20261224-120000-000.wav"], Names());
        var take = Assert.Single(Replay.Load(folder));
        Assert.Equal([0, 0.5f, -1], take.Sound);
        Assert.Equal(("Take 0", "1.2.3"), (take.About!.Heard, take.About.Version));
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void The_oldest_go_when_there_are_more_than_twenty()
    {
        for (var i = 0; i < 23; i++) Assert.True(store.Keep(Take(i), new float[10]));
        Assert.Equal(20, store.Count);
        Assert.Equal(Enumerable.Range(3, 20).Select(i => "Take " + i), Replay.Load(folder).Select(t => t.About!.Heard));
        Assert.Equal(40, Names().Length);
    }

    [Fact]
    public void Two_takes_of_the_same_moment_are_both_kept()
    {
        store.Keep(Take(0), new float[10]); store.Keep(Take(0), new float[10]); store.Keep(Take(0), new float[10]);
        Assert.Equal(3, store.Count);
        Assert.Equal(3, Names("*.json").Length);
    }

    [Fact]
    public void Nothing_is_written_while_it_is_off()
    {
        on = false;
        Assert.False(store.Keep(Take(0), new float[10]));
        store.Tidy();
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Clearing_takes_everything_of_ours_and_nothing_else()
    {
        store.Keep(Take(0), new float[10]);
        File.WriteAllText(Path.Combine(folder, TakeStore.ReplayFile), "words");
        File.WriteAllText(Path.Combine(folder, "take-half.wav.tmp"), "");
        Assert.True(store.Clear());
        Assert.Equal(0, store.Count);
        Assert.False(Directory.Exists(folder));

        store.Keep(Take(0), new float[10]);
        File.WriteAllText(Path.Combine(folder, "mine.txt"), "");
        Assert.True(store.Clear());
        Assert.Equal(["mine.txt"], Names());
    }

    [Fact]
    public void A_start_with_the_switch_off_deletes_what_is_left()
    {
        store.Keep(Take(0), new float[10]);
        on = false;
        store.Tidy();
        Assert.Empty(Names());
    }

    [Fact]
    public void A_start_with_the_switch_on_counts_and_drops_halves()
    {
        store.Keep(Take(0), new float[10]);
        File.WriteAllText(Path.Combine(folder, "take-a.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "take-b.wav.tmp"), "");
        var next = new TakeStore(folder, () => true, "");
        var told = 0;
        next.Changed += () => told++;
        next.Tidy();
        Assert.Equal((1, 1), (next.Count, told));
        Assert.Equal(2, Names().Length);
    }

    [Fact]
    public void The_json_comes_back_as_it_was()
    {
        var take = new KeptTake
        {
            When = Noon, HandsFreeAt = 3200, KeyUpAt = 48000, End = TakeEnd.NoSpeech, Heard = "Open anky, it's fine.", Given = "Open Anki, it's fine.", Shown = "Open", Microphone = "Mikrofon (Größe)",
            Bluetooth = true, MicMode = "raw", SilenceMs = 700, OwnerLevel = 0.0123f, LoudnessOnly = true, FirstSoundMs = 41, MicOpenMs = 20, MicFirstSoundMs = 38, WordsMs = 210, Version = "0.2.9",
        };
        var text = take.ToJson();
        Assert.Contains("\"end\": \"noSpeech\"", text);
        Assert.Contains("it's fine", text);
        Assert.Equal(take, KeptTake.FromJson(text));
        Assert.Null(KeptTake.FromJson("{ broken"));
    }

    // ---- the tape ----

    private static TakeTape Tape(bool handsFree = false) => new(handsFree, 900, "default", 0, false);
    private static readonly MicFacts Mic = new("Array", false, 12, 30);

    [Fact]
    public void The_tape_holds_all_sound_and_where_the_key_came_up()
    {
        var tape = Tape();
        var sound = Enumerable.Range(0, 40_000).Select(i => i / 40_000f).ToArray();
        for (var i = 0; i < 30_000; i += 700) tape.Hear(sound.AsSpan(i, Math.Min(700, 30_000 - i)));
        tape.KeyUp();
        tape.Hear(sound.AsSpan(30_000));
        tape.Showed("Open");
        var about = tape.Close("Open.", "Open.", Mic)!;
        tape.Hear(sound);                       // the microphone's last buffer comes too late
        Assert.Equal(sound, tape.Sounds());
        Assert.Equal((30_000, TakeEnd.Key, "Open", 12, 30, "Array"), (about.KeyUpAt, about.End, about.Shown, about.MicOpenMs, about.MicFirstSoundMs, about.Microphone));
        Assert.NotNull(about.FirstSoundMs);
        Assert.NotNull(about.WordsMs);
        Assert.Null(tape.Close("", "", Mic));
    }

    [Fact]
    public void After_the_words_the_tape_hears_on_until_it_is_sealed()
    {
        var tape = Tape();
        tape.Hear(new float[5000]);
        tape.KeyUp();
        var about = tape.Note("Open.", "Open.", Mic)!;
        tape.Hear(new float[1600]);             // the tail: what was said after Cue stopped listening
        tape.Seal();
        tape.Hear(new float[800]);              // too late
        Assert.Equal((5000, 5000), (about.KeyUpAt, about.StoppedAt));
        Assert.Equal(6600, tape.Sounds().Length);
        Assert.Null(tape.Note("", "", Mic));
        Assert.Null(tape.Close("", "", Mic));
        Assert.Equal(5000, KeptTake.FromJson(about.ToJson())!.StoppedAt);
    }

    [Fact]
    public void A_tape_that_was_sealed_first_still_says_what_was_heard()
    {
        var tape = Tape();
        tape.Hear(new float[5000]);
        tape.KeyUp();
        tape.Seal();                            // the next take took the microphone before the words were out
        tape.Hear(new float[800]);
        var about = tape.Note("Open.", "Open.", Mic)!;
        Assert.Equal(("Open.", 5000), (about.Heard, about.StoppedAt));
        Assert.Equal(5000, tape.Sounds().Length);
    }

    [Fact]
    public void A_tap_leaves_its_place_and_silence_ends_it()
    {
        var tape = Tape();
        tape.Hear(new float[3000]);
        tape.WentHandsFree();
        tape.Hear(new float[3000]);
        tape.Ended(ListenEnd.Silence);
        var about = tape.Close("", "", Mic)!;
        Assert.Equal((false, 3000, null, TakeEnd.Silence), (about.HandsFree, about.HandsFreeAt, about.KeyUpAt, about.End));
    }

    [Theory]
    [InlineData(TakeEnd.TooLong, TakeEnd.Key, TakeEnd.TooLong)]
    [InlineData(TakeEnd.Key, TakeEnd.Failed, TakeEnd.Failed)]
    [InlineData(TakeEnd.Key, TakeEnd.Cancelled, TakeEnd.Cancelled)]
    [InlineData(TakeEnd.Cancelled, TakeEnd.Failed, TakeEnd.Cancelled)]
    public void The_reason_that_says_most_counts(TakeEnd first, TakeEnd then, TakeEnd expected)
    {
        var tape = Tape(handsFree: true);
        tape.Ended(first); tape.Ended(then);
        Assert.Equal(expected, tape.Close("", "", Mic)!.End);
    }

    [Fact]
    public async Task A_cancelled_take_is_kept_but_a_shortcut_with_the_talk_key_is_not()
    {
        var take = Tape();
        await Task.Delay(KeyWatch.TapMs + 50);
        take.Ended(TakeEnd.Cancelled);
        Assert.Equal(TakeEnd.Cancelled, take.Close("", "", Mic)!.End);
        Speed.Under(KeyWatch.TapMs, () => { var t = Tape(); t.Ended(TakeEnd.Cancelled); Assert.Null(t.Close("", "", Mic)); });
    }

    [Fact]
    public void An_endless_take_stops_filling_memory()
    {
        var tape = Tape();
        var minute = new float[60 * Sound.Rate];
        for (var i = 0; i < 4; i++) tape.Hear(minute);
        tape.KeyUp();
        Assert.Equal(125 * Sound.Rate, tape.Sounds().Length);
    }
}
