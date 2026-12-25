using Cue.Core.Sight;

namespace Cue.Core.Tests.Sight;

/// <summary>When the pointer means something, and what it is on.</summary>
public class PointerRestTests
{
    private const int Page = 1, Other = 2;
    private static PointerRest At(double x = 100, double y = 100) { var r = new PointerRest(); r.Saw(x, y, 0, Page); return r; }

    [Fact]
    public void One_that_lies_there_says_nothing()
    {
        var r = At();
        Assert.False(new PointerRest().Means(0, 0));
        Assert.False(r.Means(10, Page));
        // A hand on the desk moves it by a hair, there and back.
        for (var t = 1; t < 9; t++) r.Saw(100 + t % 2 * 5, 97, t * 1000, Page);
        Assert.False(r.Means(9000, Page));
    }

    [Fact]
    public void Moved_a_moment_ago_it_means_something_for_a_while()
    {
        var r = At();
        r.Saw(300, 100, 1000, Page);
        Assert.True(r.Means(1000, Page));
        r.Saw(302, 101, 9000, Page);                       // rests
        Assert.True(r.Means(1000 + PointerRest.FreshMs, Page));
        Assert.False(r.Means(1001 + PointerRest.FreshMs, Page));
        r.Saw(340, 101, 60_000, Page);
        Assert.True(r.Means(60_000, Page));
    }

    [Fact]
    public void A_slow_drift_is_a_move_in_the_end()
    {
        var r = At();
        for (var t = 1; t <= 4; t++) r.Saw(100 + 3 * t, 100, t * 1000, Page);
        Assert.True(r.Means(4000, Page));
    }

    [Fact]
    public void After_typing_it_was_left_behind_until_it_moves_again()
    {
        var r = At();
        r.Saw(300, 100, 1000, Page);
        r.Typed(2000);
        Assert.False(r.Means(2500, Page));
        r.Saw(400, 100, 3000, Page);
        Assert.True(r.Means(3500, Page));
    }

    [Fact]
    public void A_click_that_brought_another_page_left_it_there()
    {
        var r = At();
        r.Saw(300, 100, 1000, Page);
        Assert.False(r.Means(2000, Other));
        r.Saw(300, 101, 2500, Other);
        Assert.False(r.Means(3000, Other));
        r.Saw(320, 140, 4000, Other);
        Assert.True(r.Means(4000, Other));
        // While Cue's own window has the keyboard, the one before it counts.
        r.Saw(420, 140, 5000, null);
        Assert.True(r.Means(5000, Other));
    }

    [Fact]
    public void Where_Cue_put_it_says_nothing_about_the_owner()
    {
        var r = At();
        r.Saw(300, 100, 1000, Page);
        r.Saw(700, 500, 2000, Page, cues: true);
        Assert.False(r.Means(2000, Page));
        r.Saw(701, 500, 3000, Page);
        Assert.False(r.Means(3000, Page));
        r.Saw(650, 480, 4000, Page);
        Assert.True(r.Means(4000, Page));
    }

    [Theory]
    [InlineData(0x41, true)]        // A
    [InlineData(0x20, true)]        // space
    [InlineData(0x28, true)]        // arrow down
    [InlineData(0x08, true)]
    [InlineData(0xBC, true)]        // comma
    [InlineData(0xA3, false)]       // right Ctrl, the talk key
    [InlineData(0x5B, false)]       // Windows
    [InlineData(0x14, false)]       // caps lock
    [InlineData(0x1B, false)]       // Esc
    [InlineData(0x77, false)]       // F8
    public void Keys_that_write(uint key, bool writes) => Assert.Equal(writes, PointerRest.Writes(key));

    [Fact]
    public void A_title_that_only_counts_is_the_same_page()
    {
        Assert.Equal(PointerRest.Window(5, "(3) Inbox - Mail"), PointerRest.Window(5, "(12) Inbox - Mail"));
        Assert.NotEqual(PointerRest.Window(5, "Inbox - Mail"), PointerRest.Window(5, "Drafts - Mail"));
        Assert.NotEqual(PointerRest.Window(5, "Inbox"), PointerRest.Window(6, "Inbox"));
    }

    // ---- what it is on ----

    private static readonly Box Window = new(0, 0, 1000, 800);
    private static readonly Control[] Rows = [new(1, "row", "Milk", new Box(0, 100, 600, 40)), new(2, "button", "Delete", new Box(500, 105, 60, 30)), new(3, "row", "Eggs", new Box(0, 140, 600, 40)), new(4, "button", "Delete", new Box(500, 145, 60, 30))];
    private static Pointed? On(double x, double y, Box hit, string kind = "", string name = "", Control[]? drawn = null) => PointerSpot.On(new(x, y, hit, kind, name), Window, Rows, drawn ?? []);

    [Fact]
    public void The_smallest_control_there()
    {
        Assert.Equal(4, On(520, 160, Rows[3].Box)!.N);
        Assert.Equal(3, On(200, 160, new Box(10, 150, 300, 20), "text", "Eggs")!.N);
        // The picture on a button is a little larger than the button.
        Assert.Equal(2, On(520, 120, new Box(498, 103, 64, 34), "picture")!.N);
        // Edges belong to one of two neighbours.
        Assert.Equal((1, 3), (On(10, 139.9, new Box(0, 100, 600, 40))!.N, On(10, 140, new Box(0, 140, 600, 40))!.N));
    }

    [Fact]
    public void A_dialog_over_a_row_is_not_the_row()
    {
        Assert.Equal(new Pointed(200, 160), On(200, 160, new Box(100, 50, 500, 400)));
        Assert.Equal(new Pointed(200, 160, null, "text", "Are you sure?"), On(200, 160, new Box(120, 60, 460, 300), "text", "Are you sure?"));
        Assert.Null(On(200, 160, default)!.N);
    }

    [Fact]
    public void A_text_a_picture_a_recognised_line_or_only_a_place()
    {
        Assert.Equal(new Pointed(700, 300, null, "text", "Net 30"), On(700, 300, new Box(690, 290, 90, 20), "text", "Net 30"));
        Assert.Equal(new Pointed(700, 300), On(700, 300, new Box(690, 290, 90, 20), "text"));
        Assert.Equal(new Pointed(700, 300, null, "picture"), On(700, 300, new Box(650, 250, 200, 200), "picture"));
        Assert.Equal(new Pointed(700, 300, null, "picture", "A heron"), On(700, 300, Window, "picture", "A heron"));
        // The background of all of it.
        Assert.Equal(new Pointed(700, 300), On(700, 300, Window, "picture"));
        Control[] drawn = [new(5, Control.Words, "Order 118", new Box(700, 400, 90, 18)), new(6, Control.Words, "Order 121", new Box(700, 424, 90, 18))];
        Assert.Equal(6, On(720, 422, Window, drawn: drawn)!.N);
        Assert.Equal(new Pointed(720, 600), On(720, 600, Window, drawn: drawn));
        Assert.Null(On(1000, 300, Window));
        Assert.Null(On(-5, 300, Window));
    }
}
