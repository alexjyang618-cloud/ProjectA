using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class OrbBeatTests
{
    private const double Refresh = 1 / 60.0;

    [Fact]
    public void A_thread_that_wakes_a_little_early_or_late_still_makes_even_steps()
    {
        var beat = new OrbBeat(Refresh);
        var chance = new Random(3);
        double was = 0;
        for (var n = 1; n < 2000; n++)
        {
            var now = n * Refresh + (chance.NextDouble() - 0.5) * 0.006;
            Assert.Equal(Refresh, beat.Step(now - was), 9);
            was = now;
        }
    }

    [Fact]
    public void A_refresh_that_was_missed_is_made_up_for_at_once()
    {
        var beat = new OrbBeat(Refresh);
        beat.Step(Refresh);
        Assert.Equal(2 * Refresh, beat.Step(2 * Refresh + 0.001), 9);
        Assert.Equal(Refresh, beat.Step(Refresh - 0.001), 9);
    }

    [Fact]
    public void It_goes_as_fast_as_the_clock_also_when_the_refresh_is_not_quite_what_Windows_says()
    {
        var beat = new OrbBeat(Refresh);
        double all = 0, real = 1 / 59.94;
        for (var n = 0; n < 6000; n++) all += beat.Step(real);
        Assert.InRange(all - 6000 * real, -Refresh, Refresh);
    }

    [Fact]
    public void After_a_rest_nothing_is_owed_and_nonsense_is_one_refresh()
    {
        var beat = new OrbBeat(Refresh);
        Assert.Equal(5, beat.Step(5));
        Assert.Equal(Refresh, beat.Step(Refresh), 9);
        foreach (var odd in new[] { 0, -1, double.NaN }) Assert.Equal(Refresh, beat.Step(odd), 9);
        foreach (var odd in new[] { 0, -1, double.NaN, 7 }) Assert.Equal(1 / 60.0, new OrbBeat(odd).Period, 9);
        Assert.Equal(1 / 144.0, new OrbBeat(1 / 144.0).Period, 9);
    }
}
