using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>The replay with other settings of the listener, side by side.</summary>
public class ReplaySweepTests
{
    private const int Rate = Sound.Rate;
    private static float[] Tone(double seconds) => [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(i => (float)(0.3 * Math.Sin(i * 0.2)))];
    private static float[] Quiet(double seconds)
    {
        var random = new Random(1);
        return [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(_ => (float)(random.NextDouble() * 0.002 - 0.001))];
    }

    [Fact]
    public async Task A_kept_take_is_heard_as_far_as_the_run_on_goes()
    {
        // The key came up half a second before the voice ended, and the recording went on.
        float[] sound = [.. Quiet(0.4), .. Tone(1.5), .. Quiet(1.5)];
        var keyAt = (int)(1.4 * Rate);
        async Task<Replayed> Play(int runOn) => await Replay.PlayAsync(new("take", sound, new() { KeyUpAt = keyAt }), _ => "words", null, new(runOn));
        var (before, now) = (await Play(Listener.TailMs), await Play(1100));
        Assert.Equal((keyAt, keyAt), (before.EndAt, now.EndAt));
        Assert.InRange(before.After * 1000 / Rate, 250, 320);
        Assert.InRange(now.After * 1000 / Rate, 500, 600);
        Assert.InRange(now.Last!.Value / (double)Rate, 1.85, 2);
    }

    [Fact]
    public async Task A_take_in_which_the_key_was_held_down_is_not_ended_by_silence()
    {
        float[] first = [.. Quiet(0.4), .. Tone(0.5)], sound = [.. first, .. Quiet(1.6), .. Tone(0.6), .. Quiet(0.3)];
        var about = new KeptTake { HandsFree = true, SilenceMs = 900, HeldAt = first.Length + Rate / 2, KeyUpAt = sound.Length };
        var held = await Replay.PlayAsync(new("take", sound, about), _ => "words", null);
        Assert.Equal((TakeEnd.Key, sound.Length), (held.End, held.EndAt));
        var tapped = await Replay.PlayAsync(new("take", sound, about with { HeldAt = null }), _ => "words", null);
        Assert.Equal(TakeEnd.Silence, tapped.End);
        Assert.Equal(about, KeptTake.FromJson(about.ToJson()));
    }

    [Fact]
    public void The_tape_writes_down_that_the_key_was_held()
    {
        var tape = new TakeTape(true, 900, "default", 0, false);
        tape.Hear(new float[1000]);
        tape.Ended(ListenEnd.Silence);
        tape.Held(true); tape.GoesOn();             // pressed in the moment in which the silence was over
        tape.Hear(new float[500]);
        tape.KeyUp();
        var about = tape.Note("a", "a", new())!;
        Assert.Equal((1000, 1500, TakeEnd.Key), (about.HeldAt, about.KeyUpAt, about.End));
        var tapped = new TakeTape(true, 900, "default", 0, false);
        tapped.Held(true); tapped.Held(false);
        Assert.Null(tapped.Note("", "", new())!.HeldAt);
    }

    [Fact]
    public void Settings_to_compare()
    {
        Assert.Equal([Cutting.Live], ReplayOptions.Parse(["f"])!.Cuttings);
        Assert.Equal([Cutting.Live, new(600)], ReplayOptions.Parse(["f", "--run-on", "600"])!.Cuttings);
        Assert.Equal([Cutting.Live, new(280, FrontMs: 1000), new(1100), new(1100, FrontMs: 1000)], ReplayOptions.Parse(["--front", "500, 1000", "--run-on", "280,1100", "f"])!.Cuttings);
        Assert.Equal([Cutting.Live, new(280, 130), new(280, 160)], ReplayOptions.Parse(["f", "--pause", "130,160,64"])!.Cuttings);
        Assert.Equal([Cutting.Live, Cutting.Live with { BehindMs = 0 }], ReplayOptions.Parse(["f", "--behind", "0,320"])!.Cuttings);
        var most = string.Join(',', Enumerable.Range(1, ReplayOptions.MostCuttings));
        foreach (var bad in new string[][] { ["f", "--run-on"], ["f", "--run-on", ""], ["f", "--run-on", "1,,2"], ["f", "--run-on", "-1"], ["f", "--run-on", "3001"], ["f", "--front", "2001"], ["f", "--pause", "20"], ["f", "--pause", "300"], ["f", "--behind", "x"], ["f", "--run-on", most] })
            Assert.Null(ReplayOptions.Parse(bad));
    }

    [Theory]
    [InlineData("Open it.", "open it", 0)]
    [InlineData("Open the page", "Open page", 1)]
    [InlineData("Open the page", "Close the big page", 2)]
    [InlineData("Open the page", "", 3)]
    [InlineData("", "yeah", 1)]
    public void Wrong_words(string said, string heard, int wrong) => Assert.Equal(wrong, ReplayTable.WrongWords(said, heard));

    [Fact]
    public void The_table_of_settings()
    {
        Recording take = new("take-1", new float[Rate], new() { Heard = "Open it." }) { Said = "Open it now" }, bad = new("bad", [], Trouble: "not a wave file");
        Replayed Made(string heard, int after) => new(take, heard, TakeEnd.Key, Rate, false, 0, Rate, 120, 1) { After = after };
        var broken = new Replayed(bad, "", TakeEnd.Failed, 0, false, null, null, 0, 0);
        Cutting[] cuttings = [new(1100), new(280), new(700)];
        Replayed[][] all = [[Made("Open it now.", 8000), broken], [Made("Open it.", 4480), broken], [Made("Open it now.", 8000), broken]];
        var table = ReplaySweep.Settings("greedy search, as live", cuttings, all);
        var rows = table.Split('\n').Where(l => l.Contains("    320")).Select(l => string.Join(' ', l.Split(' ', StringSplitOptions.RemoveEmptyEntries))).ToArray();
        Assert.Equal(["A 1100 64 500 320 1 of 1 0 of 1 0 of 3 500 / 500 120 live", "B 280 64 500 320 0 of 1 1 of 1 1 of 3 280 / 280 120", "C 700 64 500 320 1 of 1 0 of 1 0 of 3 500 / 500 120"], rows);
        Assert.Equal("\ntake-1\n    said   Open it now\n    then   Open it.\n    A C  Open it now.\n    B  Open it.\n", ReplaySweep.Words([.. all.Select(a => a[0])]));
        Assert.Equal("\nbad: not a wave file\n", ReplaySweep.Words([.. all.Select(a => a[1])]));
        Assert.Equal(["A", "Z", "AA", "BH"], new[] { 0, 25, 26, 59 }.Select(ReplaySweep.Name));
    }
}
