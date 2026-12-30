using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

/// <summary>Which controls get a number, and where it stands: always on the control it belongs to, never on another number.</summary>
public class NumberSpotsTests
{
    private static readonly Display[] One = [new(new(0, 0, 1920, 1200), 1)];
    private static readonly Display[] Large = [new(new(0, 0, 2880, 1800), 1.5)];

    private static ScreenState Seen(Box window, params Control[] controls) => new() { App = "A", Exe = "a.exe", Handle = 7, Bounds = window, Controls = [.. controls.Select((c, i) => c with { N = i + 1 })] };
    private static Control C(string role, string label, double x, double y, double w, double h) => new(0, role, label, new(x, y, w, h));
    private static ScreenState Seen(params Control[] controls) => Seen(new Box(0, 0, 1000, 800), controls);

    private static void Good(IReadOnlyList<NumberMark> marks, Box screen)
    {
        for (var i = 0; i < marks.Count; i++)
        {
            var b = marks[i].Badge;
            Assert.True(b.X >= screen.X && b.Y >= screen.Y && b.Right <= screen.Right && b.Bottom <= screen.Bottom, $"{marks[i].N} hangs over the edge: {b}");
            Assert.True(b.X == Math.Round(b.X) && b.Y == Math.Round(b.Y) && b.W == Math.Round(b.W) && b.H == Math.Round(b.H), "whole pixels");
            Assert.True(b.Hits(new(marks[i].Control.Box.X - 1, marks[i].Control.Box.Y - 1, marks[i].Control.Box.W + 2, marks[i].Control.Box.H + 2)), $"{marks[i].N} is not at its control");
            for (var k = 0; k < i; k++) Assert.False(b.Hits(marks[k].Badge), $"{marks[k].N} and {marks[i].N} lie on each other");
        }
    }

    [Fact]
    public void One_button_has_it_on_its_upper_edge_at_the_left()
    {
        var mark = Assert.Single(NumberSpots.Marks(Seen(C("button", "Save", 100, 100, 80, 30)), One));
        Assert.Equal(1, mark.N);
        Assert.Equal((97, 106), (mark.Badge.X, mark.Badge.Bottom));
        Assert.Equal(20, mark.Badge.H);
    }

    [Fact]
    public void At_150_percent_everything_is_half_as_large_again()
    {
        var mark = Assert.Single(NumberSpots.Marks(Seen(C("button", "Save", 100, 100, 120, 45)), Large));
        Assert.Equal((95, 109, 30), (mark.Badge.X, mark.Badge.Bottom, mark.Badge.H));
    }

    [Theory]
    [InlineData(1, 32, 36, 40)]
    [InlineData(1, 40, 41, 40)]
    [InlineData(1.5, 32, 36, 2)]
    public void An_icon_without_a_frame_is_nearer_to_its_own_number_than_any_other_is(double scale, double side, double step, double top)
    {
        var icons = Enumerable.Range(0, 20).Select(i => C("button", "", (100 + step * i) * scale, top * scale, side * scale, side * scale)).ToArray();
        var marks = NumberSpots.Marks(Seen(new Box(0, 0, 1000 * scale, 800 * scale), icons), [new(new(0, 0, 1920 * scale, 1200 * scale), scale)]);
        Assert.Equal(20, marks.Count);
        foreach (var icon in icons) Assert.Equal(icon.Box, marks.MinBy(m => Math.Abs(m.Badge.MidX - icon.Box.MidX))!.Control.Box);
        // All on one side of the row: a number above beside a number below looks like two rows.
        Assert.Single(marks.Select(m => m.Badge.Y).Distinct());
    }

    [Fact]
    public void What_is_read_as_a_line_has_it_at_the_left_end()
    {
        // The words of a link begin at its edge, and a row can carry its number at its beginning.
        var marks = NumberSpots.Marks(Seen(C("link", "Read the terms", 100, 200, 90, 18), C("listitem", "Inbox", 100, 300, 180, 32)), One);
        Assert.Equal([(100, 209), (106, 316)], marks.Select(m => (m.Badge.Right, m.Badge.MidY)));
    }

    [Fact]
    public void A_field_has_it_inside_at_its_right_end()
    {
        // Seen on a real page: at the left end the number covered the last letters of the label before the field, "Full na".
        var marks = NumberSpots.Marks(Seen(C("field", "Name", 100, 100, 320, 34), C("password", "Secret", 100, 160, 320, 22)), One);
        Assert.Equal([(416, 117), (416, 171)], marks.Select(m => (m.Badge.Right, m.Badge.MidY)));
        // One that is too narrow for that keeps it at the left.
        var narrow = NumberSpots.Marks(Seen(C("field", "Zip", 100, 100, 56, 24)), One);
        Assert.True(narrow[0].Badge.Right <= 106);
    }

    [Fact]
    public void What_another_window_hides_gets_none()
    {
        var marks = NumberSpots.Marks(Seen(C("menuitem", "Copy", 300, 200, 160, 24), C("button", "Hidden", 310, 300, 60, 30), C("button", "Seen", 120, 120, 60, 30)), One, over: [new(290, 190, 400, 300)]);
        Assert.Equal(["Copy", "Seen"], marks.Select(m => m.Control.Label));
    }

    [Fact]
    public void The_scale_is_that_of_the_monitor_the_control_is_on()
    {
        Display[] two = [new(new(0, 0, 1920, 1200), 1), new(new(-2560, -300, 2560, 1600), 1.5)];
        var marks = NumberSpots.Marks(Seen(new Box(-2560, -300, 2560, 1600), C("button", "A", -2560, -300, 60, 60), C("button", "B", -800, 400, 90, 45)), two);
        Good(marks, two[1].Whole);
        Assert.All(marks, m => Assert.Equal(30, m.Badge.H));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void A_dense_toolbar(double scale)
    {
        // 24 icons without names, side by side, at the very top of the monitor.
        var icons = Enumerable.Range(0, 24).Select(i => C("button", "", (10 + 28 * i) * scale, 2 * scale, 28 * scale, 28 * scale)).ToArray();
        var screen = new Box(0, 0, 1920 * scale, 1200 * scale);
        var marks = NumberSpots.Marks(Seen(new Box(0, 0, 1000 * scale, 800 * scale), icons), [new(screen, scale)]);
        Assert.Equal(24, marks.Count);
        Assert.Equal(Enumerable.Range(1, 24), marks.Select(m => m.N));
        Good(marks, screen);
        // The sign in the middle of each icon can still be made out: nothing covers the exact middle.
        foreach (var icon in icons) Assert.DoesNotContain(marks, m => m.Badge.Hits(new(icon.Box.MidX - 3 * scale, icon.Box.MidY - 3 * scale, 6 * scale, 6 * scale)));
    }

    [Fact]
    public void A_list_of_rows_has_one_column_of_them()
    {
        var rows = Enumerable.Range(0, 30).Select(i => C("listitem", $"Message {i}", 200, 60 + 24 * i, 600, 24)).ToArray();
        var marks = NumberSpots.Marks(Seen(rows), One);
        Assert.Equal(30, marks.Count);
        Good(marks, One[0].Whole);
        Assert.Single(marks.Take(9).Select(m => m.Badge.X).Distinct());
        Assert.Single(marks.Select(m => m.Badge.Right).Distinct());
    }

    [Fact]
    public void Rows_lower_than_a_number_shift_them_and_none_is_lost()
    {
        var rows = Enumerable.Range(0, 30).Select(i => C("treeitem", $"File {i}", 40, 60 + 18 * i, 200, 18)).ToArray();
        var marks = NumberSpots.Marks(Seen(rows), One);
        Assert.Equal(30, marks.Count);
        Good(marks, One[0].Whole);
    }

    [Fact]
    public void Nested_things_of_one_name_get_one()
    {
        var marks = NumberSpots.Marks(Seen(C("listitem", "Inbox", 0, 100, 240, 32), C("row", "Inbox", 2, 101, 236, 30), C("link", "Inbox", 30, 106, 60, 20), C("button", "More", 200, 104, 24, 24)), One);
        Assert.Equal(["Inbox", "More"], marks.Select(m => m.Control.Label));
        Assert.Equal([1, 2], marks.Select(m => m.N));
        Good(marks, One[0].Whole);
    }

    [Fact]
    public void Of_two_on_one_spot_the_one_with_a_name_has_it()
    {
        var marks = NumberSpots.Marks(Seen(C("button", "", 100, 100, 32, 32), C("link", "Settings", 101, 101, 30, 30)), One);
        Assert.Equal("Settings", Assert.Single(marks).Control.Label);
    }

    [Fact]
    public void Nameless_neighbours_that_touch_are_two()
    {
        Assert.Equal(2, NumberSpots.Marks(Seen(C("button", "", 100, 100, 32, 32), C("button", "", 131, 100, 32, 32)), One).Count);
        Assert.Equal(2, NumberSpots.Marks(Seen(C("button", "Delete", 100, 100, 80, 30), C("button", "Delete", 100, 129, 80, 30)), One).Count);
    }

    [Fact]
    public void What_is_tiny_off_the_window_or_covered_by_a_menu_gets_none()
    {
        var window = new Box(100, 100, 600, 400);
        var marks = NumberSpots.Marks(Seen(window,
            C("menuitem", "Copy", 300, 200, 160, 24), C("menuitem", "Paste", 300, 224, 160, 24), C("menuitem", "Over the edge", 640, 224, 160, 24),
            C("button", "Under the menu", 310, 205, 60, 30),
            C("button", "Splitter", 100, 300, 500, 4),
            C("button", "Half outside", 660, 150, 120, 30),
            C("button", "A little outside", 640, 110, 100, 30),
            C("slider", "Volume", 120, 420, 200, 20),
            C("button", "Seen", 120, 120, 60, 30)), One);
        Assert.Equal(["Copy", "Paste", "Over the edge", "A little outside", "Seen"], marks.Select(m => m.Control.Label));
        Good(marks, One[0].Whole);
    }

    [Fact]
    public void Three_hundred_controls_are_cut_to_what_can_be_read()
    {
        var rows = Enumerable.Range(0, 280).Select(i => C("row", $"Row {i}", 10 + 300 * (i % 6), 60 + 24 * (i / 6), 290, 24));
        var buttons = Enumerable.Range(0, 20).Select(i => C("button", $"Button {i}", 10 + 70 * i, 1210 - 40, 60, 28));
        var marks = NumberSpots.Marks(Seen(new Box(0, 0, 1920, 1200), [.. rows, .. buttons]), One);
        Assert.InRange(marks.Count, 140, NumberChoice.Most);
        Assert.Equal(20, marks.Count(m => m.Control.Role == "button"));
        Assert.Equal(Enumerable.Range(1, marks.Count), marks.Select(m => m.N));
        Good(marks, One[0].Whole);
    }

    [Fact]
    public void Where_there_is_no_room_the_numbers_have_no_holes()
    {
        // A month as small as a stamp.
        var days = Enumerable.Range(0, 120).Select(i => C("button", $"{i}", 100 + 10 * (i % 12), 100 + 10 * (i / 12), 10, 10)).ToArray();
        var marks = NumberSpots.Marks(Seen(days), One);
        Assert.NotEmpty(marks);
        Assert.Equal(Enumerable.Range(1, marks.Count), marks.Select(m => m.N));
        Good(marks, One[0].Whole);
    }

    [Fact]
    public void Any_screen_at_all_keeps_the_rules()
    {
        var random = new Random(12);
        for (var round = 0; round < 60; round++)
        {
            var controls = Enumerable.Range(0, random.Next(1, 160)).Select(i => C(random.Next(4) switch { 0 => "link", 1 => "row", 2 => "field", _ => "button" }, random.Next(3) == 0 ? "" : $"c{i}", random.Next(0, 1800), random.Next(0, 1150), random.Next(5, 400), random.Next(5, 90))).ToArray();
            var marks = NumberSpots.Marks(Seen(new Box(0, 0, 1920, 1200), controls), One);
            Good(marks, One[0].Whole);
            Assert.Equal(Enumerable.Range(1, marks.Count), marks.Select(m => m.N));
        }
    }

    // ---- a newer read ----

    [Fact]
    public void What_stays_keeps_its_number_and_what_is_new_gets_the_next()
    {
        var then = Seen(C("button", "A", 100, 100, 60, 30), C("button", "B", 200, 100, 60, 30), C("button", "C", 300, 100, 60, 30));
        var old = NumberSpots.Marks(then, One);
        var now = Seen(C("button", "New", 100, 20, 60, 30), C("button", "A", 100, 100, 60, 30), C("button", "C", 300, 100, 60, 30));
        Assert.Equal([("New", 4), ("A", 1), ("C", 3)], NumberSpots.Marks(now, One, old, then).Select(m => (m.Control.Label, m.N)));
    }

    [Fact]
    public void Another_page_is_numbered_from_one()
    {
        var then = Seen(C("button", "A", 100, 100, 60, 30), C("button", "B", 200, 100, 60, 30), C("button", "C", 300, 100, 60, 30));
        var now = Seen(C("button", "X", 100, 20, 60, 30), C("button", "Y", 100, 100, 60, 30), C("button", "C", 300, 100, 60, 30));
        Assert.Equal([1, 2, 3], NumberSpots.Marks(now, One, NumberSpots.Marks(then, One), then).Select(m => m.N));
    }

    [Fact]
    public void A_control_is_found_again_by_role_name_and_place()
    {
        var was = C("button", "Delete", 100, 100, 60, 30);
        var then = Seen(was);
        Assert.NotNull(NumberChoice.Find(was, then, Seen(C("button", "Delete", 103, 102, 60, 30))));
        // The whole window was moved.
        Assert.NotNull(NumberChoice.Find(was, then, Seen(new Box(400, 300, 1000, 800), C("button", "Delete", 500, 400, 60, 30))));
        Assert.Null(NumberChoice.Find(was, then, Seen(C("button", "Delete", 100, 130, 60, 30))));
        Assert.Null(NumberChoice.Find(was, then, Seen(C("button", "Keep", 100, 100, 60, 30))));
        Assert.Null(NumberChoice.Find(was, then, Seen(C("link", "Delete", 100, 100, 60, 30))));
        Assert.Null(NumberChoice.Find(was, then, Seen(C("button", "Delete", 100, 100, 60, 30)) with { Handle = 8 }));
        Assert.Null(NumberChoice.Find(was, then, Seen(C("button", "Delete", 100, 100, 60, 30)) with { Blocked = true }));
    }

    [Fact]
    public void Of_two_alike_the_one_at_the_place_is_meant()
    {
        var was = C("button", "", 100, 100, 28, 28);
        var now = Seen(C("button", "", 72, 100, 28, 28), C("button", "", 100, 100, 28, 28), C("button", "", 128, 100, 28, 28));
        Assert.Equal(2, NumberChoice.Find(was, Seen(was), now)!.N);
    }
}
