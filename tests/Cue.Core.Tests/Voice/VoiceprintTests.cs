using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>What is kept of the owner's voice. The "voices" here are directions with some noise, as those of the speaker model are.</summary>
public class VoiceprintTests
{
    private const int Length = 64;
    private static float[] Person(int who) { var r = new Random(1000 + who); return [.. Enumerable.Range(0, Length).Select(_ => (float)(r.NextDouble() * 2 - 1))]; }
    /// <summary>One take of somebody: near their own direction, louder or softer.</summary>
    private static float[] Take(int who, int n)
    {
        var r = new Random(who * 100 + n);
        return [.. Person(who).Select(x => (x + (float)(r.NextDouble() - 0.5)) * (1 + n % 5))];
    }

    private static Voiceprint Of(params (int Who, int Many)[] takes)
    {
        var p = new Voiceprint();
        var n = 0;
        foreach (var (who, many) in takes) for (var i = 0; i < many; i++) Assert.True(p.Add(Take(who, n++)));
        return p;
    }

    [Fact]
    public void A_voice_is_known_after_a_few_takes_that_agree()
    {
        var p = Of((1, Voiceprint.Enough - 1));
        Assert.False(p.Known);
        Assert.Null(p.Near(Take(1, 90)));
        p.Add(Take(1, 50));
        Assert.True(p.Known);
        Assert.True(p.Near(Take(1, 90)) > 0.8f);
        Assert.True(p.Near(Take(2, 90)) < 0.3f);
    }

    [Fact]
    public void Takes_of_all_kinds_of_people_are_nobody()
    {
        var p = Of((1, 1), (2, 1), (3, 1), (4, 1), (5, 1), (6, 1));
        Assert.Equal(6, p.Count);
        Assert.Equal(1, p.Agreeing);
        Assert.Null(p.Near(Take(1, 90)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void One_odd_take_or_a_few_change_nothing(int odd)
    {
        var clean = Of((1, 6));
        var mixed = Of((1, 6), (2, odd));
        Assert.Equal(6, mixed.Agreeing);
        Assert.Equal(clean.Near(Take(1, 90)), mixed.Near(Take(1, 90)));
        Assert.True(mixed.Near(Take(2, 90)) < 0.3f);
    }

    [Fact]
    public void An_odd_take_at_the_very_beginning_does_not_become_the_owner()
    {
        var p = Of((2, 1), (1, Voiceprint.Enough));
        Assert.True(p.Near(Take(1, 90)) > 0.8f);
        Assert.True(p.Near(Take(2, 90)) < 0.3f);
    }

    [Fact]
    public void A_new_voice_takes_over_once_it_has_as_many_takes()
    {
        var p = Of((1, Voiceprint.Most), (2, Voiceprint.Most / 2 - 1));
        Assert.True(p.Near(Take(1, 90)) > 0.8f);
        p.Add(Take(2, 60));
        Assert.True(p.Near(Take(2, 90)) > 0.8f);
        Assert.Equal(Voiceprint.Most, p.Count);
    }

    [Fact]
    public void Numbers_that_are_none_are_not_taken()
    {
        var p = Of((1, 5));
        Assert.False(p.Add([]));
        Assert.False(p.Add(new float[Length]));
        Assert.False(p.Add([.. Take(1, 1).Select(_ => float.NaN)]));
        Assert.False(p.Add([.. Take(1, 1).Select(_ => float.PositiveInfinity)]));
        Assert.Equal(5, p.Count);
        Assert.Null(p.Near(new float[Length]));
        Assert.Null(p.Near([1, 2, 3]));
        // Another model with rows of another length: from the beginning.
        Assert.True(p.Add([1, 2, 3]));
        Assert.Equal(1, p.Count);
    }

    [Fact]
    public void The_file_brings_back_the_same_and_a_bad_one_nothing()
    {
        var p = Of((1, 7), (2, 2));
        var bytes = p.ToBytes("model-a");
        var back = Voiceprint.From(bytes, "model-a");
        Assert.Equal((9, 7), (back.Count, back.Agreeing));
        Assert.Equal(p.Near(Take(1, 90))!.Value, back.Near(Take(1, 90))!.Value, 4);
        Assert.Equal(0, Voiceprint.From(bytes, "model-b").Count);
        Assert.Equal(0, Voiceprint.From([], "model-a").Count);
        Assert.Equal(0, Voiceprint.From([1, 2, 3, 250, 9], "model-a").Count);
        foreach (var cut in new[] { 5, 20, 40, bytes.Length / 2, bytes.Length - 1 }) Assert.Equal(0, Voiceprint.From(bytes[..cut], "model-a").Count);
        var random = new Random(3);
        for (var i = 0; i < 300; i++)
        {
            var broken = (byte[])bytes.Clone();
            broken[random.Next(60)] = (byte)random.Next(256);
            Voiceprint.From(broken, "model-a").Near(Take(1, 1));        // whatever it is, no exception
        }
        Assert.Equal(0, Voiceprint.From(new Voiceprint().ToBytes("m"), "m").Count);
    }

    [Fact]
    public void Only_what_was_said_is_learned_from_and_only_when_it_is_long_enough()
    {
        var s = new VoiceSample();
        var ramp = Enumerable.Range(0, 3 * Sound.Rate).Select(i => (float)i).ToArray();
        for (var at = 0; at < ramp.Length; at += 700) s.Hear(ramp.AsSpan(at, Math.Min(700, ramp.Length - at)));
        Assert.Null(s.Said(null));
        Assert.Null(s.Said((0, Sound.Rate)));
        var said = s.Said((8000, 40000));
        Assert.Equal((32000, 8000f), (said!.Length, said[0]));
        Assert.Equal(ramp.Length - 100, s.Said((100, 900_000))!.Length);
        Assert.Null(s.Said((40000, 900_000)));
        // Two minutes with the key held: the first seconds are enough, and nothing grows.
        for (var i = 0; i < 120; i++) s.Hear(new float[Sound.Rate]);
        Assert.Equal(VoiceSample.MostMs * 16, s.Said((0, 100 * Sound.Rate))!.Length);
        Assert.Null(s.Said((50 * Sound.Rate, 60 * Sound.Rate)));
    }
}
