using Cue.Core.Sight;

namespace Cue.Core.Tests;

public class PaceTests
{
    private readonly Pace pace = new();

    [Fact]
    public void A_window_is_asked_until_it_was_slow()
    {
        Assert.True(pace.Asks(1, 0));
        pace.Slow(1, 1000);
        Assert.False(pace.Asks(1, 1000));
        Assert.True(pace.Asks(2, 1000));
        Assert.True(pace.Asks(1, 1000 + Pace.ForgetMs));
    }

    [Fact]
    public void One_slow_answer_costs_one_read_when_the_window_is_quick_again()
    {
        pace.Slow(1, 1000);
        Assert.True(pace.Due(1, 1500));
        // One try at a time.
        Assert.False(pace.Due(1, 1501));
        pace.Quick(1, 1600);
        Assert.True(pace.Asks(1, 1600));
        Assert.False(pace.Due(1, 1700));
    }

    [Fact]
    public void A_try_that_would_be_in_the_way_of_a_read_comes_after_it()
    {
        pace.Slow(1, 1000);
        Assert.True(pace.Due(1, 1100));
        pace.Postpone(1, 1400);
        Assert.False(pace.Asks(1, 1400));
        Assert.True(pace.Due(1, 2000));
    }

    [Fact]
    public void One_that_stays_slow_is_tried_less_and_less_often()
    {
        long now = 0;
        var waits = new List<long>();
        pace.Slow(1, now);
        for (var tries = 0; tries < 7; tries++)
        {
            var from = now;
            while (!pace.Due(1, now)) { now += 100; Assert.True(now - from < Pace.ForgetMs); }
            waits.Add(now - from);
            pace.Slow(1, now);
        }
        Assert.Equal([0, 2500, 5000, 10_000, 20_000, 40_000, 40_000], waits);
        Assert.False(pace.Asks(1, now));
    }

    [Fact]
    public void One_that_is_quick_only_in_between_waits_longer_each_time_until_a_minute_went_well()
    {
        pace.Slow(1, 0);
        Assert.True(pace.Due(1, 0));
        pace.Quick(1, 100);
        pace.Slow(1, 1000);
        Assert.False(pace.Due(1, 1100));
        Assert.True(pace.Due(1, 3500));
        pace.Quick(1, 3600);
        pace.Slow(1, 3600 + Pace.ForgetMs + 1);
        Assert.True(pace.Due(1, 3600 + Pace.ForgetMs + 1));
    }

    [Fact]
    public void Another_page_in_the_window_begins_anew()
    {
        pace.Slow(1, 0);
        pace.Forget(1);
        Assert.True(pace.Asks(1, 1));
        Assert.False(pace.Due(1, 1));
        pace.Quick(1, 2);
        Assert.True(pace.Asks(1, 2));
    }
}
