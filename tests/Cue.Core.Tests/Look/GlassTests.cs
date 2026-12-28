using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class GlassTests
{
    private static IEnumerable<(double R, double G, double B)> Colours()
    {
        for (var r = 0; r <= 8; r++) for (var g = 0; g <= 8; g++) for (var b = 0; b <= 8; b++) yield return (r / 8.0, g / 8.0, b / 8.0);
    }

    [Fact]
    public void Whatever_lies_behind_light_glass_is_never_dark_and_behind_dark_glass_never_light()
    {
        foreach (var (r, g, b) in Colours())
        {
            var (light, dark) = (GlassTone.Of(r, g, b, false), GlassTone.Of(r, g, b, true));
            foreach (var one in new[] { light.R, light.G, light.B }) Assert.InRange(one, GlassTone.Floor, 1);
            foreach (var one in new[] { dark.R, dark.G, dark.B }) Assert.InRange(one, 0, GlassTone.Ceiling);
        }
    }

    [Fact]
    public void Grey_stays_grey_and_a_colour_keeps_its_strongest_part()
    {
        foreach (var dark in new[] { false, true })
        {
            var grey = GlassTone.Of(0.5, 0.5, 0.5, dark);
            Assert.Equal(grey.R, grey.G, 6);
            Assert.Equal(grey.G, grey.B, 6);
            var (r, g, b) = GlassTone.Of(0.1, 0.37, 0.72, dark);            // a sky
            Assert.True(b > g && g >= r);
        }
    }

    [Fact]
    public void White_behind_light_glass_stays_white_and_black_behind_dark_glass_black()
    {
        Assert.Equal((1, 1, 1), GlassTone.Of(1, 1, 1, false));
        Assert.Equal((0, 0, 0), GlassTone.Of(0, 0, 0, true));
    }

    [Fact]
    public void Contrast_is_reckoned_as_everybody_does()
    {
        Assert.Equal(21, GlassTone.Contrast((0, 0, 0), (1, 1, 1)), 3);
        Assert.Equal(1, GlassTone.Contrast((0.3, 0.4, 0.5), (0.3, 0.4, 0.5)), 6);
        Assert.Equal(4.54, GlassTone.Contrast((0x76 / 255.0, 0x76 / 255.0, 0x76 / 255.0), (1, 1, 1)), 2);
        Assert.Equal((0.5, 0.5, 0.5), GlassTone.Over(0x00FF0000, (0.5, 0.5, 0.5)));
        Assert.Equal((1, 0, 0), GlassTone.Over(0xFFFF0000, (0.5, 0.5, 0.5)));
    }

    // ---- the outline ----

    private static List<(double X, double Y)> Walk(double wide, double high, double corner)
    {
        Span<(double X, double Y)> to = stackalloc (double, double)[GlassLine.Points];
        var at = GlassLine.Of(10, 20, wide, high, corner, to);
        var way = new List<(double X, double Y)>();
        for (var i = 0; i < to.Length; i += 3)
        {
            for (var k = 0; k < 40; k++)
            {
                double t = k / 40.0, s = 1 - t;
                double One(double a, double b, double c, double d) => s * s * s * a + 3 * s * s * t * b + 3 * s * t * t * c + t * t * t * d;
                way.Add((One(at.X, to[i].X, to[i + 1].X, to[i + 2].X), One(at.Y, to[i].Y, to[i + 1].Y, to[i + 2].Y)));
            }
            at = to[i + 2];
        }
        return way;
    }

    [Theory]
    [InlineData(400, 220, 22), InlineData(160, 36, 18), InlineData(400, 56, 18), InlineData(60, 60, 30), InlineData(300, 44, 22), InlineData(20, 8, 40), InlineData(206, 640, 14)]
    public void The_outline_stays_in_its_box_touches_all_four_sides_and_has_no_corner_in_it(double wide, double high, double corner)
    {
        var way = Walk(wide, high, corner);
        Assert.All(way, p => Assert.True(p.X > 10 - 1e-6 && p.X < 10 + wide + 1e-6 && p.Y > 20 - 1e-6 && p.Y < 20 + high + 1e-6));
        Assert.Equal(10, way.Min(p => p.X), 3); Assert.Equal(10 + wide, way.Max(p => p.X), 3);
        Assert.Equal(20, way.Min(p => p.Y), 3); Assert.Equal(20 + high, way.Max(p => p.Y), 3);
        // The direction changes a little from step to step, and turns once round in all.
        way = [.. way.Where((p, i) => i == 0 || Math.Abs(p.X - way[i - 1].X) + Math.Abs(p.Y - way[i - 1].Y) > 1e-4)];
        double all = 0;
        for (var i = 0; i < way.Count; i++)
        {
            var (a, b, c) = (way[i], way[(i + 1) % way.Count], way[(i + 2) % way.Count]);
            double u = Math.Atan2(b.Y - a.Y, b.X - a.X), v = Math.Atan2(c.Y - b.Y, c.X - b.X), turn = Math.IEEERemainder(v - u, Math.Tau);
            Assert.InRange(turn, -0.02, 0.16);
            all += turn;
        }
        Assert.Equal(Math.Tau, all, 2);
    }

    [Fact]
    public void Where_there_is_room_the_bend_begins_before_the_circle_and_a_pill_ends_in_one()
    {
        // On the upper side, a circle of 22 would begin 22 from the corner.
        Assert.Contains(Walk(400, 220, 22), p => p.X > 10 + 400 - 30 && p.X < 10 + 400 - 23 && p.Y > 20.01);
        var pill = Walk(160, 36, 18);
        Assert.All(pill.Where(p => p.X > 10 + 160 - 18 + 0.01), p => Assert.Equal(18, Math.Sqrt(Math.Pow(p.X - 152, 2) + Math.Pow(p.Y - 38, 2)), 1));
    }

    // ---- the shadow ----

    [Theory]
    [InlineData(1.0, false), InlineData(1.5, true), InlineData(2.0, false)]
    public void The_shadow_is_soft_falls_down_and_is_not_cut_off(double scale, bool dark)
    {
        var wide = GlassShade.Wide(scale);
        var pixels = new byte[wide * wide * 4];
        GlassShade.Paint(pixels, scale, dark, 0x0B1A33);
        int At(int x, int y) => pixels[(y * wide + x) * 4 + 3];
        for (var i = 0; i < wide; i++) Assert.True(At(i, 0) + At(i, wide - 1) + At(0, i) + At(wide - 1, i) <= 4);
        int middle = wide / 2, off = (int)((GlassShade.Room - 12) * scale);
        Assert.True(At(middle, wide - 1 - off) > At(middle, off) + 5, "there is more of it below than above");
        for (var i = 0; i < wide; i++) Assert.InRange(At(i, middle) - At(wide - 1 - i, middle), -1, 1);
        for (var y = 1; y < wide; y++) Assert.InRange(Math.Abs(At(middle, y) - At(middle, y - 1)), 0, 40);
        for (var i = 0; i < pixels.Length; i += 4) Assert.True(pixels[i] <= pixels[i + 3] && pixels[i + 1] <= pixels[i + 3] && pixels[i + 2] <= pixels[i + 3]);
    }
}
