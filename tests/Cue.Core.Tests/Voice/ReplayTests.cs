using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class ReplayTests
{
    private const int Rate = Sound.Rate;

    /// <summary>A pretend recogniser: one "w" for each burst of tone.</summary>
    private static string Decode(float[] x)
    {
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

    private static float[] Quiet(double seconds)
    {
        var random = new Random(1);
        return [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(_ => (float)(random.NextDouble() * 0.002 - 0.001))];
    }

    private static float[] Words(int count) =>
        [.. Enumerable.Range(0, count).SelectMany(_ => Enumerable.Range(0, Rate / 5).Select(i => (float)(0.3 * Math.Sin(i * 0.2))).Concat(Quiet(0.1)))];

    private static Task<Replayed> Play(float[] sound, KeptTake? about = null) => Replay.PlayAsync(new("take", sound, about), Decode, null);
    private static string W(int n) => HeardText.Clean(string.Join(' ', Enumerable.Repeat("w", n)));

    [Fact]
    public async Task A_recording_without_json_is_a_held_take_to_its_end()
    {
        float[] sound = [.. Quiet(0.5), .. Words(4)];
        var r = await Play(sound);
        Assert.Equal((W(4), TakeEnd.Key, sound.Length, false), (r.Heard, r.End, r.EndAt, r.Short));
        Assert.InRange(r.First!.Value / (double)Rate, 0.4, 0.6);
        Assert.InRange(r.Last!.Value / (double)Rate, 1.5, 1.8);
        Assert.Equal("", ReplayTable.Compare(r));
    }

    [Fact]
    public async Task The_key_comes_up_at_its_place()
    {
        // Two words after it, behind a pause: no tail reaches that far.
        float[] first = [.. Quiet(0.3), .. Words(3)], sound = [.. first, .. Quiet(0.6), .. Words(2)];
        var r = await Play(sound, new() { KeyUpAt = first.Length, Heard = W(3), End = TakeEnd.Key });
        Assert.Equal((W(3), first.Length), (r.Heard, r.EndAt));
        Assert.Equal("same", ReplayTable.Compare(r));
    }

    [Fact]
    public async Task Hands_free_ends_by_itself_and_a_tap_makes_it_so()
    {
        float[] sound = [.. Quiet(0.3), .. Words(3), .. Quiet(2)];
        foreach (var about in new KeptTake[] { new() { HandsFree = true, SilenceMs = 600 }, new() { HandsFreeAt = 3333, SilenceMs = 600 } })
        {
            var r = await Play(sound, about);
            Assert.Equal((W(3), TakeEnd.Silence, false), (r.Heard, r.End, r.Short));
            Assert.InRange(r.EndAt / (double)Rate, 1.6, 2.1);
        }
    }

    [Fact]
    public async Task Hands_free_with_nobody_there_and_a_recording_that_is_too_short()
    {
        var nobody = await Play(Quiet(6.5), new() { HandsFree = true });
        Assert.Equal(("", TakeEnd.NoSpeech, null, 0.0), (nobody.Heard, nobody.End, nobody.First, ReplayTable.PerSecond(nobody)));
        var cut = await Play([.. Quiet(0.3), .. Words(3)], new() { HandsFree = true, SilenceMs = 900 });
        Assert.Equal((W(3), TakeEnd.Silence, true), (cut.Heard, cut.End, cut.Short));
    }

    [Fact]
    public async Task A_recogniser_that_fails_is_a_failed_take_and_not_the_end_of_the_replay()
    {
        var r = await Replay.PlayAsync(new("take", [.. Quiet(0.3), .. Words(3)]), _ => throw new InvalidOperationException(), null);
        Assert.Equal(("", TakeEnd.Failed), (r.Heard, r.End));
    }

    [Fact]
    public async Task The_whole_is_decoded_with_silence_around_it()
    {
        var sound = Words(2);
        float[]? clip = null;
        var r = Replay.WithWhole(await Play(sound), x => { clip = x; return "hello"; });
        Assert.Equal("Hello", r.Whole);
        Assert.Equal(sound.Length + 2 * Rate, clip!.Length);
        Assert.Equal(sound, clip[Rate..^Rate]);
    }

    [Fact]
    public void Files_come_in_order_at_the_right_rate_and_a_bad_one_says_why()
    {
        var folder = Directory.CreateTempSubdirectory("cue-replay-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "b.wav"), Wav.Write(new float[48_000], 48_000));
            File.WriteAllBytes(Path.Combine(folder, "a.wav"), Wav.Write(new float[100], Rate));
            File.WriteAllText(Path.Combine(folder, "a.json"), new KeptTake { Heard = "Yes." }.ToJson());
            File.WriteAllText(Path.Combine(folder, "c.wav"), "no");
            var all = Replay.Load(folder);
            Assert.Equal(["a", "b", "c"], all.Select(r => r.Name));
            Assert.Equal("Yes.", all[0].About!.Heard);
            Assert.Equal((16_000, null), (all[1].Sound.Length, all[1].About));
            Assert.NotNull(all[2].Trouble);
            Assert.Single(Replay.Load(Path.Combine(folder, "a.wav")));
            Assert.NotNull(Replay.Load(Path.Combine(folder, "gone.wav"))[0].Trouble);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static Replayed Result(string then, string now, double wholeMs) =>
        new(new("take-1", new float[Rate], new() { Heard = then }), now, TakeEnd.Key, Rate, false, 1600, 8000, 50, 1) { Whole = now, WholeMs = wholeMs, WholeSeconds = 2 };

    [Fact]
    public void The_table_compares_and_gives_the_middle_and_the_worst()
    {
        Replayed[] all = [Result("Open it.", "Open it.", 100), Result("Open it.", "open it", 200), Result("Open it.", "", 400), new(new("bad", [], Trouble: "not a wave file"), "", TakeEnd.Failed, 0, false, null, null, 0, 0)];
        Assert.Equal(["same", "same words", "different", ""], all.Select(ReplayTable.Compare));
        Assert.Equal("", ReplayTable.Compare(all[0] with { Take = all[0].Take with { About = new() { End = TakeEnd.Cancelled } } }));
        var foot = ReplayTable.Foot(all);
        Assert.Contains("1 of 3 the same, 1 with the same words in other signs, 1 different.", foot);
        Assert.Contains("100 in the middle, 200 at worst, over 3 takes", foot);
        var row = ReplayTable.Row(all[2]);
        Assert.Contains("0.10-0.50", row);
        Assert.Contains("    then   Open it.\n    now    (nothing)\n", row);
        Assert.Contains("not a wave file", ReplayTable.Row(all[3]));
    }

    [Fact]
    public void Options()
    {
        Assert.Equal(new("f", "o.txt", true, 6, "m"), ReplayOptions.Parse(["--models", "m", "f", "--whole", "--threads", "6", "--out", "o.txt"]));
        foreach (var bad in new string[][] { [], ["--whole"], ["f", "g"], ["f", "--threads"], ["f", "--threads", "0"], ["f", "--threads", "x"], ["f", "--what"], ["f", "--out"] }) Assert.Null(ReplayOptions.Parse(bad));
    }

    [Fact]
    public void Options_for_a_beam_search()
    {
        var plain = ReplayOptions.Parse(["f"])!;
        Assert.Equal((false, null, "greedy search, as live"), (plain.Beam, plain.Hotwords, plain.Decoding));
        Assert.Equal("beam search without hotwords", ReplayOptions.Parse(["f", "--beam"])!.Decoding);
        var usual = ReplayOptions.Parse(["--hotwords", " Dia / Task Manager/", "f"])!;
        Assert.Equal((true, "Dia/Task Manager", ReplayOptions.UsualScore), (usual.Beam, usual.Hotwords, usual.HotScore));
        Assert.Equal("beam search with hotwords, score 2.5: Dia", ReplayOptions.Parse(["--hot-score", "2.5", "f", "--hotwords", "Dia"])!.Decoding);
        foreach (var bad in new string[][] { ["f", "--hotwords"], ["f", "--hotwords", " / "], ["f", "--hotwords", "Dia :3"], ["f", "--hot-score", "2"], ["f", "--beam", "--hot-score", "2"],
            ["f", "--hotwords", "Dia", "--hot-score", "0"], ["f", "--hotwords", "Dia", "--hot-score", "2,5"], ["f", "--hotwords", "Dia", "--hot-score", "-1"] }) Assert.Null(ReplayOptions.Parse(bad));
    }

    [Fact]
    public void The_head_says_which_decoding_it_was()
    {
        foreach (var whole in new[] { false, true })
            Assert.StartsWith("Decoding: beam search with hotwords, score 2: Dia/Outlook.\n", ReplayTable.Head(whole, ReplayOptions.Parse(["f", "--hotwords", "Dia/Outlook", "--hot-score", "2"])!.Decoding));
    }

    [Fact]
    public void The_vocabulary_for_hotwords_comes_from_the_tokens()
    {
        string[] tokens = ["<unk> 0", "\u2581t 1", "\u2581D 221", "ia 425", "i 825", "D 866", "", "no number", "<blk> 1024"];
        Assert.Equal(["<unk>\t-0", "\u2581t\t-1", "\u2581D\t-221", "ia\t-425", "i\t-825", "D\t-866", "<blk>\t-1024"], HotVocabulary.From(tokens));
        Assert.Equal("", HotVocabulary.Unknown("Di/i D", tokens));
        Assert.Equal("a\u00e9", HotVocabulary.Unknown("Dia/\u00e9a", tokens));
    }
}
