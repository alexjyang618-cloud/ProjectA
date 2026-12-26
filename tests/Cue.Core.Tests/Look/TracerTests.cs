using Cue.Core.Look;
using static Cue.Core.Tests.Look.Painted;

namespace Cue.Core.Tests.Look;

/// <summary>The line around the shape itself, on pictures drawn here. Off is where its middle runs, seen from the edge of the shape.</summary>
public class TracerTests
{
    private const uint White = 0xFFFFFF, Black = 0x000000, Ink = 0x262626, Red = 0xFF3040;

    private static Outline? Path(Painted p, Box control, double scale = 1) => Tracer.Trace(p.Pixels, p.W, p.H, control, scale).Path?.To(1, control.X, control.Y);

    /// <summary>Every place of the line stands Off the shape, and it goes all the way round.</summary>
    private static void Hugs(Outline? line, Func<double, double, bool> shape, Box about, double scale = 1, double slack = 1.1, double dent = 2)
    {
        Assert.NotNull(line);
        var edge = Edge(shape, about.MidX, about.MidY, Math.Max(about.W, about.H)).ToList();
        foreach (var p in line.Points)
        {
            Assert.False(shape(p.X, p.Y));
            Assert.InRange(edge.Min(e => Math.Sqrt((e.X - p.X) * (e.X - p.X) + (e.Y - p.Y) * (e.Y - p.Y))), (Tracer.Off - slack) * scale, (Tracer.Off + slack + dent / 5) * scale);
        }
        // Where the shape turns inwards, as at the top of a heart, a line that keeps its distance cannot follow all the way.
        foreach (var e in edge) Assert.InRange(line.Away(e), (Tracer.Off - slack) * scale, (Tracer.Off + slack + dent) * scale);
    }

    [Theory]
    [InlineData(White, Ink, false)]
    [InlineData(Black, 0xF5F5F5u, true)]
    public void A_heart_drawn_as_a_line(uint ground, uint ink, bool dark)
    {
        var heart = Heart(10, 10, 24);
        var p = new Painted(44, 44, ground).Draw(Line(heart, 2), ink);
        Hugs(Path(p, new(10, 10, 24, 24)), heart, new(10, 10, 24, 24));
        Assert.Equal(dark, Tracer.Trace(p.Pixels, 44, 44, new(10, 10, 24, 24), 1).Dark);
    }

    [Fact]
    public void A_filled_one_has_the_same_line_so_liking_it_changes_nothing()
    {
        var heart = Heart(10, 10, 24);
        var full = Path(new Painted(44, 44, White).Draw(heart, Red), new(10, 10, 24, 24));
        Hugs(full, heart, new(10, 10, 24, 24));
        Assert.True(full!.Near(Path(new Painted(44, 44, White).Draw(Line(heart, 2), Ink), new(10, 10, 24, 24))!, 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    [InlineData(3)]
    public void At_any_scale_and_in_a_larger_button(double scale)
    {
        var heart = Heart(18 * scale, 18 * scale, 24 * scale);
        var side = (int)Math.Ceiling(60 * scale);
        Hugs(Path(new Painted(side, side, White).Draw(Line(heart, 2 * scale), Ink), new(10 * scale, 10 * scale, 40 * scale, 40 * scale), scale), heart, new(18 * scale, 18 * scale, 24 * scale, 24 * scale), scale);
    }

    [Fact]
    public void It_is_a_heart_and_no_box()
    {
        var line = Path(new Painted(44, 44, White).Draw(Heart(10, 10, 24), Red), new(10, 10, 24, 24))!;
        double Width(double y) => line.Points.Where(p => Math.Abs(p.Y - y) < 1.2).Select(p => p.X).ToList() is var x ? x.Max() - x.Min() : 0;
        Assert.True(Width(line.Bounds.Bottom - 4) < 0.6 * Width(line.Bounds.Y + 9));
        var dent = line.Points.Where(p => Math.Abs(p.X - 22) < 1.5 && p.Y < 20).Max(p => p.Y);
        Assert.True(dent > line.Bounds.Y + 0.6);
    }

    [Fact]
    public void The_line_begins_at_the_middle_of_the_top_and_goes_clockwise()
    {
        var line = Path(new Painted(52, 52, White).Draw(Disc(26, 26, 16), Red), new(10, 10, 32, 32))!;
        Assert.InRange(line.Points[0].X, 24, 28);
        Assert.True(line.Points[0].Y < 10);
        Assert.True(line.Points[line.Points.Count / 4].X > 40);
    }

    [Fact]
    public void A_round_picture_of_a_person()
    {
        var random = new Random(4);
        var face = Disc(26, 26, 16);
        var p = new Painted(52, 52, White).Draw(face, (x, y) => (uint)(70 + 60 * Math.Sin(x * 0.4) + random.Next(40)) << 16 | (uint)(60 + 50 * Math.Sin(y * 0.3)) << 8 | 60);
        Hugs(Path(p, new(10, 10, 32, 32)), face, new(10, 10, 32, 32));
    }

    [Theory]
    [InlineData(0x0095F6u, White, 8)]       // blue
    [InlineData(0xF2F2F2u, Ink, 18)]        // all but white
    [InlineData(0x222222u, White, 0)]
    public void A_button_with_a_ground_of_its_own_is_the_shape(uint ground, uint ink, double corner)
    {
        var button = Slab(new(10, 10, 96, 36), corner);
        var line = Path(new Painted(116, 56, White).Draw(button, ground).Write(34, 22, 11, 5, ink), new(10, 10, 96, 36));
        var slack = corner > 0 ? 1.1 : 2.2;                // a sharp corner is further from a round one
        Hugs(line, button, new(10, 10, 96, 36), 1, slack);
        Hugs(Path(new Painted(116, 56, White).Draw(Line(button, 1.2), 0x808080).Write(34, 22, 11, 5, Ink), new(10, 10, 96, 36)), button, new(10, 10, 96, 36), 1, slack);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(9)]
    public void A_button_that_is_only_words_keeps_its_box(int letters)
    {
        if (letters > 2) Assert.Null(Path(new Painted(140, 52, White).Write(24, 20, 11, letters, Ink), new(10, 10, 120, 32)));
        else Assert.Null(Path(new Painted(140, 52, White).Write(24, 20, 6, letters, Ink), new(10, 10, 120, 32)));    // too small a thing in it
    }

    [Fact]
    public void Of_a_drawing_with_its_name_the_drawing()
    {
        var heart = Heart(18, 16, 20);
        Hugs(Path(new Painted(116, 52, White).Draw(Line(heart, 2), Ink).Write(48, 21, 10, 5, Ink), new(10, 10, 96, 32)), heart, new(18, 16, 20, 20));
        // The number below it, as on a phone's page.
        heart = Heart(16, 14, 28);
        Hugs(Path(new Painted(60, 80, 0x101010).Draw(Line(heart, 2.4), White).Write(20, 50, 9, 3, White), new(10, 10, 40, 60)), heart, new(16, 14, 28, 28));
    }

    [Fact]
    public void The_drawing_at_the_start_of_a_long_row_is_not_the_row() =>
        Assert.Null(Path(new Painted(320, 60, White).Draw(Heart(18, 20, 20), Ink).Write(48, 24, 11, 8, Ink), new(10, 10, 300, 40)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_a_gradient_and_on_a_quiet_photo(bool gradient)
    {
        var random = new Random(3);
        var heart = Heart(16, 16, 28);
        var p = new Painted(60, 60, (x, y) => gradient ? (uint)(60 + x * 2) << 16 | (uint)(40 + y * 2) << 8 | 200 : Grey(70 + random.Next(-14, 15))).Draw(heart, White);
        Hugs(Path(p, new(10, 10, 40, 40)), heart, new(16, 16, 28, 28));
    }

    [Fact]
    public void Bars_and_dots_belong_together()
    {
        var bars = new Painted(60, 60, White);
        foreach (var y in new[] { 23, 29, 35 }) bars.Draw(Slab(new(21, y, 18, 2)), Ink);
        Hugs(Path(bars, new(10, 10, 40, 40)), Slab(new(21, 23, 18, 14)), new(21, 23, 18, 14), 1, 2.2);
        var dots = new Painted(60, 60, White);
        foreach (var x in new[] { 24, 30, 36 }) dots.Draw(Disc(x, 30, 1.6), Ink);
        Assert.InRange(Path(dots, new(14, 14, 32, 32))!.Bounds.W, 19, 25);
    }

    [Fact]
    public void The_neighbours_do_not_count()
    {
        var heart = Heart(20, 10, 24);
        var p = new Painted(64, 44, White).Draw(Line(heart, 2), Ink).Draw(Line(Disc(0, 22, 12), 2), Ink).Draw(Line(Disc(64, 22, 12), 2), Ink);
        Hugs(Path(p, new(20, 10, 24, 24)), heart, new(20, 10, 24, 24));
    }

    [Fact]
    public void The_pointer_on_it_makes_no_box_of_a_heart()
    {
        var heart = Heart(18, 18, 24);
        var p = new Painted(60, 60, White).Draw(Slab(new(10, 10, 40, 40), 20), 0xEFEFEF).Draw(Line(heart, 2), Ink);
        Hugs(Path(p, new(10, 10, 40, 40)), heart, new(18, 18, 24, 24));
    }

    [Fact]
    public void In_a_bar_of_tiles_the_drawing_on_its_tile()
    {
        // The tile goes on to the left and right, so its edge says nothing.
        var heart = Heart(18, 18, 24);
        var p = new Painted(60, 60, (_, y) => y is >= 10 and < 50 ? 0x1B1E24u : White).Draw(heart, White);
        Hugs(Path(p, new(10, 10, 40, 40)), heart, new(18, 18, 24, 24));
        Assert.True(Tracer.Trace(p.Pixels, 60, 60, new(10, 10, 40, 40), 1).Dark);
    }

    [Fact]
    public void Nothing_is_made_up()
    {
        var random = new Random(3);
        var at = new Box(10, 10, 40, 40);
        Assert.Null(Path(new Painted(60, 60, White), at));
        Assert.Null(Path(new Painted(60, 60, (_, _) => Grey(random.Next(256))), at));
        Assert.Null(Path(new Painted(60, 60, White).Draw(Disc(30, 30, 1.5), Ink), at));                           // a speck
        Assert.Null(Path(new Painted(60, 60, White).Draw(Slab(new(0, 24, 60, 12)), Red), at));                    // it runs through
        Assert.Null(Path(new Painted(60, 60, (x, y) => Grey((x / 5 + y / 5) % 2 * 200)), at));                    // a pattern
        Assert.Null(Path(new Painted(60, 60, (x, y) => Grey(128 + 100 * Math.Sin(x * 0.5) * Math.Cos(y * 0.4))), at));
    }

    [Fact]
    public void Odd_pictures_do_no_harm()
    {
        Assert.Null(Tracer.Trace([], 0, 0, default, 1).Path);
        Assert.Null(Tracer.Trace(new uint[10], 40, 40, new(5, 5, 20, 20), 1).Path);
        var p = new Painted(44, 44, White).Draw(Heart(10, 10, 24), Red);
        Assert.Null(Tracer.Trace(p.Pixels, 44, 44, new(10, 10, 24, 24), 0).Path);
        Assert.Null(Tracer.Trace(p.Pixels, 44, 44, new(200, 200, 24, 24), 1).Path);
        // At the edge of the screen there is nothing to the left of it.
        var heart = Heart(0, 10, 24);
        Assert.NotNull(Path(new Painted(34, 44, White).Draw(heart, Red), new(0, 10, 24, 24)));
        // The control is the whole picture.
        _ = Tracer.Trace(p.Pixels, 44, 44, new(0, 0, 44, 44), 1);
    }

    [Fact]
    public void A_large_picture_is_looked_at_smaller_and_has_the_same_line()
    {
        var heart = Heart(100, 50, 400);
        Hugs(Path(new Painted(600, 500, White).Draw(heart, Red), new(80, 30, 440, 440)), heart, new(100, 50, 400, 400), 1, 2, 5);
    }
}

public class OutlineTests
{
    private static readonly Outline Square = new([(0, 0), (10, 0), (10, 10), (0, 10)]);

    [Fact]
    public void It_is_drawn_a_part_at_a_time()
    {
        Assert.Equal(40, Square.Length, 6);
        Assert.Empty(Square.Part(0));
        Assert.Empty(Square.Part(double.NaN));
        Assert.Equal([(0, 0), (10, 0), (10, 5)], Square.Part(0.375));
        Assert.Equal((0, 5), Square.Part(0.875)[^1]);       // on the way back to its beginning
        Assert.Equal(4, Square.Part(1).Count);
    }

    [Fact]
    public void At_the_edge_of_the_screen_it_goes_along_the_edge()
    {
        Assert.Same(Square, Square.Within(new(-5, -5, 50, 50)));
        Assert.Equal(new Box(2, 0, 8, 6), Square.Within(new(2, -5, 50, 11)).Bounds);
    }

    [Fact]
    public void Two_that_look_the_same()
    {
        Assert.True(Square.Near(Square.To(1, 1, 0), 1.1));
        Assert.False(Square.Near(Square.To(1, 3, 0), 1.1));
        Assert.False(Square.Near(new([(0, 0), (10, 0), (5, 5), (0, 10)]), 1.1));
        Assert.Equal(new Box(3, 4, 20, 20), Square.To(2, 3, 4).Bounds);
    }

    [Theory]
    [InlineData(18)]
    [InlineData(500)]
    [InlineData(-3)]
    public void A_box_with_round_corners(double corner)
    {
        var line = Outline.Rounded(new(5, 6, 60, 30), corner);
        Assert.Equal(5, line.Bounds.X, 6); Assert.Equal(6, line.Bounds.Y, 6); Assert.Equal(60, line.Bounds.W, 6); Assert.Equal(30, line.Bounds.H, 6);
        Assert.Equal((35, 6), line.Points[0]);
    }
}
