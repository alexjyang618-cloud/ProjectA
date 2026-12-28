using Cue.Core.Session;
using static Cue.Core.Session.LentPointer;

namespace Cue.Core.Tests.Session;

/// <summary>
/// A check of Cue once closed a program of the owner's: a click they made during a drag was made again afterwards, at a place that had been added up
/// from moves that were places, in the corner where the X of a maximized window is. None of that may be possible.
/// </summary>
public class LentPointerTests
{
    /// <summary>The main monitor, and a tall one to the left of it that reaches higher.</summary>
    private static readonly Box Main = new(0, 0, 1920, 1080), Left = new(-1080, -580, 1080, 1920);
    private static readonly Box[] Both = [Main, Left];

    [Fact]
    public void However_the_owner_moves_it_comes_back_to_where_it_was_borrowed()
    {
        var p = new LentPointer();
        p.Lend(825, 312);
        // A mouse says small ways, a tablet or a remote desktop says places. Here both are only "it moved", some hundred times.
        for (var n = 0; n < 400; n++) Assert.True(p.Sees(Did.Move));
        Assert.Equal((825, 312), p.Back(Both));
        Assert.False(p.Lent);
        Assert.False(p.Sees(Did.Move));
    }

    [Fact]
    public void A_click_during_the_loan_is_kept_asks_for_the_pointer_and_is_never_made_again()
    {
        var p = new LentPointer();
        var asked = 0;
        p.Wants += () => asked++;
        Assert.False(p.Sees(Did.Press, 1));
        Assert.False(p.Sees(Did.Release, 1));
        Assert.Equal(0, asked);

        p.Lend(100, 100);
        Assert.False(p.Wanted);
        Assert.True(p.Sees(Did.Press, 1));
        Assert.True(p.Wanted);
        Assert.True(p.Sees(Did.Release, 1));
        Assert.True(p.Sees(Did.Press, 1)); Assert.True(p.Sees(Did.Release, 1));
        Assert.Equal(1, asked);
        // All that comes back is a place. There is nothing in it that could be clicked.
        Assert.Equal((100, 100), p.Back(Both));
        Assert.False(p.Sees(Did.Press, 1));

        // The next loan knows nothing of it.
        p.Lend(5, 5);
        Assert.False(p.Wanted);
    }

    [Fact]
    public void A_button_that_is_still_down_when_the_pointer_is_back_goes_up_unseen()
    {
        var p = new LentPointer();
        p.Lend(100, 100);
        Assert.True(p.Sees(Did.Press, 1));
        p.Back(Both);
        // No program has seen it go down. Another button is an ordinary one.
        Assert.False(p.Sees(Did.Release, 2));
        Assert.True(p.Sees(Did.Release, 1));
        Assert.False(p.Sees(Did.Release, 1));
        // The release got lost, and it goes down again: that is a click like any other.
        p.Lend(100, 100); p.Sees(Did.Press, 1); p.Back(Both);
        Assert.False(p.Sees(Did.Press, 1));
        Assert.False(p.Sees(Did.Release, 1));
    }

    [Fact]
    public void One_that_went_down_before_the_loan_is_let_go_by_cue_and_not_twice()
    {
        var p = new LentPointer();
        p.Lend(0, 0);
        Assert.True(p.Sees(Did.Release, 1));
        Assert.True(p.Sees(Did.Wheel));
        Assert.False(p.Wanted);         // the wheel asks for nothing
    }

    [Theory]
    [InlineData(1919, 0, 1919, 0)]              // the corner where windows have their X: it goes there only when it was there
    [InlineData(-1, -1, -1, -1)]                // on the monitor to the left
    [InlineData(-1080, -580, -1080, -580)]
    [InlineData(-1080, 1339, -1080, 1339)]
    [InlineData(0, 1079, 0, 1079)]
    public void Every_place_on_a_monitor_is_left_as_it_is(int x, int y, int toX, int toY)
    {
        var p = new LentPointer();
        p.Lend(x, y);
        Assert.Equal((toX, toY), p.Back(Both));
    }

    [Theory]
    [InlineData(800, -400, 800, 0)]             // above the main one, where only the other one reaches: no monitor shows it
    [InlineData(800, 1300, 800, 1079)]
    [InlineData(76875, -6613, 1919, 0)]         // where the sum of that day had led
    [InlineData(int.MinValue, int.MaxValue, -1080, 1339)]
    public void A_place_that_no_monitor_shows_becomes_the_nearest_one_that_does(int x, int y, int toX, int toY) => Assert.Equal((toX, toY), On(x, y, Both));

    [Fact]
    public void A_monitor_that_was_unplugged_meanwhile_leaves_the_pointer_on_the_other_one()
    {
        var p = new LentPointer();
        p.Lend(-500, 700);
        Assert.Equal((0, 700), p.Back([Main]));
        Assert.Equal((-500, 700), On(-500, 700, []));
    }
}
