using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class RingSpotTests
{
    private static readonly Box Screen = new(0, 0, 1920, 1040), LeftOfIt = new(-2560, -200, 2560, 1400);

    [Fact]
    public void It_stands_around_the_control_with_the_words_below()
    {
        var spot = RingSpot.Of(new(500, 300, 100, 30), Screen, 1, 120, 36);
        Assert.Equal(new Box(491, 291, 118, 48), spot.Ring);
        Assert.Equal(new Box(490, 347, 120, 36), spot.Words);
        Assert.Equal(((0, 1), 18), (spot.Side, spot.Corner));
    }

    [Fact]
    public void A_small_button_gets_a_round_one() => Assert.Equal(17, RingSpot.Of(new(500, 300, 16, 16), Screen, 1, 120, 36).Corner);

    [Theory]
    [InlineData(500, 1010, 0, -1)]      // at the foot of the screen
    [InlineData(0, 0, 0, 1)]
    [InlineData(1900, 0, 0, 1)]
    public void In_a_corner_everything_stays_on_the_screen(double x, double y, int sideX, int sideY)
    {
        var spot = RingSpot.Of(new(x, y, 20, 20), Screen, 1, 200, 56);
        Assert.Equal((sideX, sideY), spot.Side);
        foreach (var b in new[] { spot.Ring, spot.Words }) Assert.True(b.X >= 0 && b.Y >= 0 && b.Right <= Screen.Right && b.Bottom <= Screen.Bottom, b.ToString());
    }

    [Fact]
    public void Beside_what_is_as_high_as_the_screen()
    {
        Assert.Equal((1, 0), RingSpot.Of(new(0, 0, 300, 1040), Screen, 1, 200, 36).Side);
        Assert.Equal((-1, 0), RingSpot.Of(new(1600, 0, 320, 1040), Screen, 1, 200, 36).Side);
    }

    [Fact]
    public void In_what_is_as_large_as_the_screen()
    {
        var spot = RingSpot.Of(new(-8, -8, 1936, 1056), Screen, 1, 200, 36);
        Assert.Equal((0, 0), spot.Side);
        Assert.Equal(new Box(2, 2, 1916, 1036), spot.Ring);
        Assert.True(spot.Words.Bottom < spot.Ring.Bottom && spot.Words.Y > spot.Ring.Y);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.25)]
    public void On_any_monitor_in_whole_pixels_and_never_on_the_control(double scale)
    {
        var control = new Box(-1500.4, -33.7, 81.2, 27.9);
        var spot = RingSpot.Of(control, LeftOfIt, scale, 150.5, 36);
        foreach (var b in new[] { spot.Ring, spot.Words }) foreach (var v in new[] { b.X, b.Y, b.W, b.H }) Assert.Equal(Math.Round(v), v);
        var thick = Math.Round(RingSpot.Thick * scale, MidpointRounding.AwayFromZero);
        Assert.True(spot.Ring.X + thick < control.X && spot.Ring.Right - thick > control.Right && spot.Ring.Y + thick < control.Y && spot.Ring.Bottom - thick > control.Bottom);
        Assert.False(spot.Words.Hits(spot.Ring));
    }
}
