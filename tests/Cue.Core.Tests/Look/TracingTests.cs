using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

/// <summary>When a picture is taken, and when the ring changes for it.</summary>
public class TracingTests
{
    private static readonly Box At = new(500, 300, 24, 24);
    private static Mark On(string role = "button", Box? place = null, params Control[] others) =>
        new("Click it", place ?? At, new() { App = "Chrome", Exe = "chrome.exe", Controls = others }, new(1, role, "Like", place ?? At));
    private static Tracing? Ways(Mark mark, Settings? with = null) => Tracing.Of(mark, with ?? new Settings(), 1);

    [Theory]
    [InlineData("button", true)]
    [InlineData("link", true)]
    [InlineData("switch", true)]
    [InlineData("image", true)]
    [InlineData("tab", true)]
    [InlineData("field", false)]
    [InlineData("password", false)]
    [InlineData("listitem", false)]
    [InlineData("row", false)]
    [InlineData("text", false)]
    public void What_has_a_shape_of_its_own(string role, bool traced) => Assert.Equal(traced, Ways(On(role)) is not null);

    [Fact]
    public void No_picture_when_the_owner_wants_none() => Assert.Null(Ways(On(), new Settings { Pictures = false }));

    [Fact]
    public void Nothing_near_a_secret_is_looked_at()
    {
        Assert.Null(Ways(On(others: new Control(2, "password", "Password", new(400, 260, 200, 30)))));
        Assert.Null(Ways(On(others: new Control(2, "field", "Kennwort", new(400, 260, 90, 30)))));
        Assert.Null(Ways(On(others: new Control(2, "field", "Card number", new(400, 260, 90, 30)))));
        Assert.NotNull(Ways(On(others: new Control(2, "password", "Password", new(400, 700, 200, 30)))));
        Assert.NotNull(Ways(On(others: new Control(2, "button", "Forgot password", new(400, 260, 90, 30)))));
        Assert.Null(Ways(On() with { Seen = new() { App = "1Password", Exe = "1password.exe" } }));
        Assert.Null(Ways(new("Click here", At, new() { App = "Game", Exe = "game.exe", Drawn = [new(2, "text", "Password", new(320, 300, 70, 20))] })));
    }

    [Fact]
    public void A_place_in_a_picture_can_have_a_shape_too() => Assert.NotNull(Ways(new("Click here", new(500, 300, 40, 40), new() { App = "Photoshop", Exe = "photoshop.exe" })));

    [Theory]
    [InlineData(4, 4)]
    [InlineData(900, 40)]
    [InlineData(0, 0)]
    public void Not_what_is_too_small_or_a_whole_pane(double w, double h) => Assert.Null(Ways(On(place: new(100, 100, w, h))));

    private static Traced Found(double size, bool dark = false) => new(Outline.Rounded(new(0, 0, size, size), 4), dark);

    [Fact]
    public void A_few_pictures_a_second_and_only_while_it_stands_still()
    {
        var ways = Ways(On())!;
        Assert.True(ways.Due(1000, At, false));             // the first one at once
        Assert.False(ways.Due(1200, At, true));
        Assert.False(ways.Due(1500, At, false));
        Assert.True(ways.Due(1600, At, true));
        Assert.False(ways.Due(1700, At, true));
        Assert.Equal(new Box(490, 290, 44, 44), ways.Around(At));
    }

    [Fact]
    public void The_same_picture_is_not_looked_at_twice()
    {
        var ways = Ways(On())!;
        ways.Due(1000, At, true);
        Assert.True(ways.New(7));
        Assert.NotNull(ways.Take(Found(20)));
        ways.Due(2000, At, true);
        Assert.False(ways.New(7));
        Assert.Null(ways.Take(null));
        Assert.True(ways.New(8));
        ways.Due(3000, At with { W = 12 }, true);           // half of it is scrolled away
        Assert.True(ways.New(8));
    }

    [Fact]
    public void The_line_only_changes_when_it_looks_different()
    {
        var ways = Ways(On())!;
        Traced? Next(long ms, Traced? found) { ways.Due(ms, At, true); return ways.Take(found); }
        var first = Found(20);
        Assert.Equal(first, Next(1000, first));
        Assert.Null(Next(2000, Found(20.8)));
        Assert.Equal(Found(26).Path!.Bounds, Next(3000, Found(26))!.Value.Path!.Bounds);
        Assert.NotNull(Next(4000, Found(26, dark: true)));
    }

    [Fact]
    public void Lost_once_is_nothing_and_lost_twice_is_a_box()
    {
        var ways = Ways(On())!;
        Traced? Next(long ms, Traced? found) { ways.Due(ms, At, true); return ways.Take(found); }
        ways.Due(1000, At, true); ways.New(1); ways.Take(Found(20));
        ways.Due(2000, At, true);
        Assert.True(ways.New(2));
        Assert.Null(ways.Take(new Traced(null, false)));
        Assert.Null(Next(3000, Found(20)));
        Assert.Null(Next(4000, new Traced(null, false)));
        ways.Due(5000, At, true);
        Assert.True(ways.New(2));                           // looked at once more, although nothing moved
        Assert.Equal(new Traced(null, false), ways.Take(new Traced(null, false)));
        Assert.Null(Next(6000, new Traced(null, false)));
    }

    [Fact]
    public void A_picture_that_never_stands_still_is_left_alone()
    {
        var ways = Ways(On())!;
        var asked = 0;
        for (var i = 1; i < 60; i++) if (ways.Due(i * 1000, At, true)) { asked++; ways.New((ulong)i); ways.Take(Found(20 + i % 2 * 5)); }
        Assert.InRange(asked, 2, 10);
    }

    [Fact]
    public void It_fits_a_control_of_the_same_size()
    {
        Assert.True(Tracing.Alike(At, At with { X = 9, W = 25 }));
        Assert.False(Tracing.Alike(At, At with { H = 14 }));
    }
}
