using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class OrbFieldTests
{
    private static readonly OrbLook[] All = Enum.GetValues<OrbLook>();
    public static TheoryData<OrbLook> Looks => [.. All];

    /// <summary>In radii of the ball, in a frame of 16 ms. Slow springs back, which is meant to be quick.</summary>
    private static double SmallMove(OrbField orb) => orb.Look == OrbLook.Slow ? 0.25 : 0.1;

    private static void Run(OrbField orb, double ms) { for (var t = 0.0; t < ms; t += 16) orb.Step(16); }

    /// <summary>The longest way that a dot went between two moments. Dots that are hardly there do not count.</summary>
    private static double Moved(ReadOnlySpan<OrbDot> before, ReadOnlySpan<OrbDot> after)
    {
        var most = 0.0;
        for (var i = 0; i < before.Length; i++) most = Math.Max(most, Math.Sqrt(Math.Pow(after[i].X - before[i].X, 2) + Math.Pow(after[i].Y - before[i].Y, 2)));
        return most;
    }

    private static void Sound(ReadOnlySpan<OrbDot> dots)
    {
        Assert.Equal(240, dots.Length);
        foreach (var d in dots) Assert.True(Math.Abs(d.X) < 1.5 && Math.Abs(d.Y) < 1.5 && d.R is > -3 and < 6 && d.A is >= 0 and <= 1, $"{d}");
    }

    /// <summary>Thousands of changes, most of them before the last one was done.</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void No_dot_ever_jumps(int seed)
    {
        var chance = new Random(seed);
        var orb = new OrbField();
        var before = orb.Dots.ToArray();
        for (var change = 0; change < 1500; change++)
        {
            orb.Set(All[chance.Next(All.Length)]);
            orb.Level = chance.NextDouble();
            for (var frames = chance.Next(1, chance.Next(2, 60)); frames > 0; frames--)
            {
                orb.Step(16);
                var far = Moved(before, orb.Dots);
                Assert.True(far < SmallMove(orb), $"{orb.Look} after {change} changes: a dot went {far}");
                before = orb.Dots.ToArray();
            }
            Sound(orb.Dots);
        }
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void The_pointer_and_the_lines_are_24_white_dots(OrbLook from)
    {
        foreach (var shape in new[] { OrbLook.Clicking, OrbLook.Typing })
        {
            var orb = new OrbField(from);
            Run(orb, 300);
            orb.Set(shape);
            Run(orb, 1100);
            var white = 0;
            foreach (var d in orb.Dots) if (d.A > 0.99) white++;
            Assert.Equal(24, white);
        }
    }

    /// <summary>The same dots draw both shapes: those that are white stay white all the way.</summary>
    [Fact]
    public void The_crew_goes_from_the_pointer_to_the_lines()
    {
        var orb = new OrbField(OrbLook.Clicking);
        Run(orb, 500);
        var crew = Enumerable.Range(0, 240).Where(i => orb.Dots[i].A > 0.99).ToArray();
        Assert.Equal(24, crew.Length);
        orb.Set(OrbLook.Typing);
        for (var t = 0; t < 1200; t += 16)
        {
            orb.Step(16);
            Assert.All(crew, i => Assert.True(orb.Dots[i].A > 0.99));
        }
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void Calm_is_there_at_once_and_stands_still(OrbLook look)
    {
        var orb = new OrbField(look == OrbLook.Rest ? OrbLook.Typing : OrbLook.Rest) { Calm = true };
        Assert.True(orb.Step(16));
        orb.Set(look);
        var there = orb.Dots.ToArray();
        Assert.True(orb.Step(16));
        for (var i = 0; i < 100; i++) Assert.False(orb.Step(16));
        Assert.Equal(there, orb.Dots.ToArray());
        Sound(orb.Dots);

        // Whatever was there before, the picture of a look is the same but for which dot stands where.
        var other = new OrbField(OrbLook.Searching);
        Run(other, 900);
        other.Calm = true;
        other.Set(look);
        static double[] Bright(ReadOnlySpan<OrbDot> dots) => [.. dots.ToArray().Select(d => Math.Round(d.A, 6)).Order()];
        if (look is not (OrbLook.Clicking or OrbLook.Typing)) Assert.Equal(Bright(there), Bright(other.Dots));

        // It goes on from there when movement comes back.
        orb.Calm = false;
        orb.Step(16);
        Assert.True(Moved(there, orb.Dots) < SmallMove(orb));
    }

    [Fact]
    public void Calm_shows_the_voice_at_once()
    {
        var orb = new OrbField(OrbLook.Listening) { Calm = true };
        orb.Step(16);
        var silent = orb.Dots.ToArray();
        orb.Level = 0.8;
        Assert.True(orb.Step(16));
        Assert.False(orb.Step(16));
        Assert.True(Moved(silent, orb.Dots) > 0.05);
        orb.Level = 0;
        orb.Step(16);
        Assert.Equal(silent, orb.Dots.ToArray());
    }

    /// <summary>Loud comes fast, quiet slowly, and 30 values a second do not make steps.</summary>
    [Fact]
    public void Follows_the_level_smoothly()
    {
        static double Size(OrbField orb) { var sum = 0.0; foreach (var d in orb.Dots) sum += Math.Sqrt(d.X * d.X + d.Y * d.Y); return sum; }
        var orb = new OrbField(OrbLook.Listening);
        var still = new OrbField(OrbLook.Listening);
        double Loud() { orb.Step(1); still.Step(1); return Size(orb) - Size(still); }
        for (var i = 0; i < 500; i++) Loud();
        orb.Level = 1;
        double first = Loud(), most = 0;
        for (var i = 0; i < 700; i++) most = Math.Max(most, Loud());
        Assert.True(first < most * 0.1, "it jumped");
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, -3, 7 }) { orb.Level = bad; Assert.InRange(orb.Level, 0, 1); orb.Step(16); Sound(orb.Dots); }
    }

    /// <summary>The open microphone looks like listening from further away: the same swell, there without a voice, slower and smaller.</summary>
    [Fact]
    public void Open_is_a_calm_kind_of_listening()
    {
        static (double Swell, double Pace) Of(OrbLook look, double level)
        {
            var orb = new OrbField(look) { Level = level };
            Run(orb, 600);
            double most = 0, pace = 0, before = 0;
            for (var i = 0; i < 400; i++)
            {
                orb.Step(16);
                double size = 0;
                foreach (var d in orb.Dots) size += d.R;
                size /= 240;
                if (i > 0) pace = Math.Max(pace, Math.Abs(size - before));
                most = Math.Max(most, orb.Dots.ToArray().Max(d => Math.Sqrt(d.X * d.X + d.Y * d.Y)));
                before = size;
            }
            return (most, pace);
        }
        var (silent, open, voice) = (Of(OrbLook.Listening, 0), Of(OrbLook.Open, 0), Of(OrbLook.Listening, 0.8));
        Assert.True(open.Swell > silent.Swell + 0.02 && open.Swell < voice.Swell - 0.02, $"{silent.Swell} {open.Swell} {voice.Swell}");
        Assert.True(open.Pace > silent.Pace && open.Pace < voice.Pace / 4, $"{silent.Pace} {open.Pace} {voice.Pace}");
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void Bad_times_do_no_harm(OrbLook look)
    {
        var orb = new OrbField();
        orb.Set(look);
        Run(orb, 800);
        var before = orb.Dots.ToArray();
        foreach (var none in new[] { 0, -5, double.NaN, double.NegativeInfinity }) { orb.Step(none); Assert.Equal(before, orb.Dots.ToArray()); }
        // A PC that slept for eight hours goes on where it was.
        foreach (var long_ in new[] { 8 * 3600e3, double.PositiveInfinity, double.MaxValue })
        {
            orb.Step(long_);
            Assert.True(Moved(before, orb.Dots) < 0.5);
            Sound(orb.Dots);
            before = orb.Dots.ToArray();
        }
    }

    /// <summary>After a month without a restart a frame moves the dots as far as it did in the first minute.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void Moves_as_smoothly_after_a_month(OrbLook look)
    {
        double Farthest(double age)
        {
            var orb = new OrbField(look) { Level = 0.6 };
            // Thinking hops from dot to dot and makes up for every hop, which takes a while for a month. A day is long enough for a thought.
            orb.Age(look == OrbLook.Thinking ? Math.Min(age, 24 * 3600e3) : age);
            orb.Step(1);
            var most = 0.0;
            for (var i = 0; i < 500; i++)
            {
                var before = orb.Dots.ToArray();
                orb.Step(16);
                Sound(orb.Dots);
                most = Math.Max(most, Moved(before, orb.Dots));
            }
            return most;
        }
        // Whole rounds of every look, so that both see the same things but for the places that chance picks.
        double young = Farthest(0), old = Farthest(30 * 24 * 3600e3);
        Assert.InRange(old, young * 0.4, young * 2.5);
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void A_picture_is_the_same_whatever_was_there_before(OrbLook look)
    {
        OrbField one = new(look) { Level = 0.6 }, two = new(OrbLook.Waiting) { Level = 0.6 };
        Run(two, 700);
        two.Set(look);
        two.Step(16);
        foreach (var calm in new[] { false, true })
        {
            one.Calm = two.Calm = calm;
            one.Settle(1350); two.Settle(1350);
            Assert.Equal(one.Dots.ToArray(), two.Dots.ToArray());
            Sound(one.Dots);
        }
        foreach (var odd in new[] { 0, -1, double.NaN, double.PositiveInfinity }) { one.Settle(odd); Sound(one.Dots); }
    }

    [Fact]
    public void The_same_look_again_changes_nothing()
    {
        OrbField once = new(), often = new();
        foreach (var look in new[] { OrbLook.Thinking, OrbLook.Clicking, OrbLook.Typing, OrbLook.Waiting })
            for (var i = 0; i < 30; i++)
            {
                if (i == 0) once.Set(look);
                often.Set(look);
                once.Step(16); often.Step(16);
                Assert.Equal(once.Dots.ToArray(), often.Dots.ToArray());
            }
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void A_frame_leaves_nothing_behind_for_the_collector(OrbLook look)
    {
        var orb = new OrbField(look) { Level = 0.5 };
        var pixels = new byte[60 * 60 * 4];
        orb.Step(16);
        OrbPaint.Dots(orb.Dots, pixels, 60, 60, 240, 1, 0xFFFFFFFF);
        // The runtime itself now and then takes some bytes on this thread, once, while it compiles a loop anew. What a frame leaves
        // behind would be there in every round.
        var least = long.MaxValue;
        for (var round = 0; round < 5 && least > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 300; i++)
            {
                orb.Step(16);
                OrbPaint.Dots(orb.Dots, pixels, 60, 60, 240, 1, 0xFFFFFFFF);
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, least);
    }

    /// <summary>Limits far above what it takes (0.05 ms a frame, 0.1 ms a change), so that only something of another order fails.</summary>
    [Fact]
    public async Task Is_fast_and_can_be_warmed_beside_the_window()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(OrbField.Warm)));
        var orb = new OrbField();
        Speed.Under(500, () => { for (var i = 0; i < 1000; i++) orb.Step(16); });
        Speed.Under(500, () => { for (var i = 0; i < 100; i++) { orb.Set(All[i % All.Length]); orb.Step(16); } });
    }
}
