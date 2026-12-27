using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class MicPaceTests
{
    private static MicPace Of(bool builtIn, params long[] opened)
    {
        var p = new MicPace();
        p.Device("a", builtIn);
        foreach (var ms in opened) p.Opened(ms);
        return p;
    }

    [Fact]
    public void A_device_that_always_opens_fast_is_closed_between_takes() => Assert.False(Of(true, 44, 39, 55, 60).Keep);

    [Fact]
    public void One_slow_take_is_enough_and_fast_ones_later_change_nothing()
    {
        // As on the owner's laptop: fast at start, then 325 ms, then 2 ms because it was prepared.
        var p = Of(true, 44);
        Assert.False(p.Opened(39));
        Assert.True(p.Opened(325));
        Assert.True(p.Keep);
        Assert.False(p.Opened(2));
        Assert.False(p.Opened(291));
        Assert.True(p.Keep);
    }

    [Fact]
    public void What_is_not_built_in_is_never_kept_open() => Assert.False(Of(false, 1200, 900).Keep);

    [Fact]
    public void Once_Windows_shows_its_sign_the_device_is_not_kept_again()
    {
        var p = Of(true, 300);
        p.ListedInUse();
        Assert.False(p.Opened(300));
        p.Device("a", true);
        Assert.False(p.Keep);
    }

    [Fact]
    public void Another_device_is_judged_on_its_own()
    {
        var p = Of(true, 300);
        p.Device("a", true);
        Assert.True(p.Keep);
        p.Device("b", true);
        Assert.False(p.Keep);
    }
}
