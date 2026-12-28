using Cue.Core.Look;
using Cue.Core.Sight;

namespace Cue.Core.Tests.Sight;

/// <summary>What Cue draws over a window must not count as a change of it.</summary>
public class ScreenPrintTests
{
    /// <summary>As many parts as may change without that counting: a blinking cursor, a small spinner. (Motion.Tiny)</summary>
    private const int Tiny = 4;

    /// <summary>The overlay over a window at the top of a screen of 1920, at this moment, as a copy would show it that did not leave it out.</summary>
    private static uint[] Copy(Box window, OrbField field, double drop = 0, bool black = false)
    {
        int w = (int)window.W, h = (int)window.H;
        var pixels = new uint[w * h];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = black ? 0 : (uint)(0xF0F0F0 + i % 7);
        const int wide = 2 * (int)OrbBody.Half;
        var orb = new byte[wide * wide * 4];
        OrbBody.Paint(orb, wide, 1, new() { Tint = 0x80FBFCFE, Edge = 0x8CFFFFFF, Hair = 0x1F0B1A33, Shade = 0xFF0B1A33, Shadow = 0.2 });
        OrbPaint.Add(field.Dots, orb, wide, wide, wide * 4, 1, 0xF0101828);
        for (var y = 0; y < wide; y++)
            for (var x = 0; x < wide; x++)
            {
                int sx = (int)(960 - OrbBody.Half + x - window.X), sy = (int)(44 + drop - OrbBody.Half + y - window.Y), a = orb[(y * wide + x) * 4 + 3];
                if (sx < 0 || sy < 0 || sx >= w || sy >= h || a == 0) continue;
                var p = pixels[sy * w + sx];
                uint One(int by) => (uint)(orb[(y * wide + x) * 4 + by / 8] + (p >> by & 255) * (uint)(255 - a) / 255) << by;
                pixels[sy * w + sx] = One(16) | One(8) | One(0);
            }
        return pixels;
    }

    private static readonly Box Strip = new(628, 0, 664, 820);
    private static List<Box> Covers(bool moves = false) => StageCover.Of(Strip, 1, (332, 44), [new(new(261, 82, 142, 36), moves)]);

    private static (int Seen, int Blanked) Turning(Box window, bool black = false)
    {
        var field = new OrbField(OrbLook.Typing);
        field.Settle(2000);
        var (seen, blanked) = (0, 0);
        uint[]? last = null, clean = null;
        // A look at the screen about every 60 ms.
        for (var n = 0; n < 12; n++)
        {
            for (var i = 0; i < 4; i++) field.Step(16.7);
            var pixels = Copy(window, field, 0, black);
            uint[] now = ScreenPrint.Of(pixels, (int)window.W, (int)window.H), without = [.. now];
            ScreenPrint.Blank(without, window, Covers());
            if (last is not null) (seen, blanked) = (Math.Max(seen, ScreenPrint.Changed(last, now).Count), Math.Max(blanked, ScreenPrint.Changed(clean!, without).Count));
            (last, clean) = (now, without);
        }
        return (seen, blanked);
    }

    /// <summary>
    /// Why it was seen in Notepad and not in Edge: a print has 640 parts whatever the size of the window. In a window that fills the screen the orb
    /// is as small as a spinner, and in a smaller one it is more than that.
    /// </summary>
    [Fact]
    public void The_turning_orb_is_a_change_for_a_small_window_and_a_spinner_for_a_large_one()
    {
        Assert.InRange(Turning(new(420, 0, 1100, 640)).Seen, Tiny + 1, 24);
        Assert.InRange(Turning(new(560, 0, 800, 600)).Seen, Tiny + 1, 30);
        Assert.InRange(Turning(new(0, 0, 1920, 1080)).Seen, 1, Tiny);
    }

    [Theory]
    [InlineData(420, 0, 1100, 640), InlineData(560, 0, 800, 600), InlineData(0, 0, 1920, 1080), InlineData(900, 20, 700, 500), InlineData(300, 60, 760, 480)]
    public void With_the_places_where_the_overlay_draws_blanked_nothing_changes(double x, double y, double w, double h)
    {
        Assert.Equal(0, Turning(new(x, y, w, h)).Blanked);
        Assert.Equal(0, Turning(new(x, y, w, h), black: true).Blanked);
    }

    [Fact]
    public void A_change_beside_the_overlay_is_still_seen()
    {
        var window = new Box(420, 0, 1100, 640);
        var field = new OrbField();
        var pixels = Copy(window, field);
        var before = ScreenPrint.Of(pixels, 1100, 640);
        for (var y = 400; y < 420; y++) for (var x = 100; x < 400; x++) pixels[y * 1100 + x] = 0x202020;
        var after = ScreenPrint.Of(pixels, 1100, 640);
        ScreenPrint.Blank(before, window, Covers()); ScreenPrint.Blank(after, window, Covers());
        Assert.InRange(ScreenPrint.Changed(before, after).Count, 8, 24);
    }

    [Fact]
    public void Letters_that_come_up_in_a_black_window_are_a_change()
    {
        var pixels = new uint[640 * 400];
        var before = ScreenPrint.Of(pixels, 640, 400);
        Assert.DoesNotContain(0u, before);
        for (var i = 100 * 640; i < 101 * 640; i++) pixels[i] = 0xFFFFFF;
        Assert.Equal(ScreenPrint.Columns, ScreenPrint.Changed(before, ScreenPrint.Of(pixels, 640, 400)).Count);
    }

    [Fact]
    public void A_place_that_was_covered_in_one_of_two_prints_is_no_change()
    {
        var area = new Box(0, 0, 640, 400);
        uint[] a = ScreenPrint.Of(new uint[640 * 400], 640, 400), b = [.. a];
        ScreenPrint.Blank(a, area, [new(100, 0, 60, 60)]);
        ScreenPrint.Blank(b, area, [new(300, 200, 80, 60)]);
        Assert.Empty(ScreenPrint.Changed(a, b));
    }

    [Fact]
    public void What_covers_most_of_a_window_is_not_blanked()
    {
        var area = new Box(500, 300, 640, 400);
        var cells = ScreenPrint.Of(new uint[640 * 400], 640, 400);
        ScreenPrint.Blank(cells, area, [new(0, 0, 1920, 1080), new(500, 300, 640, 200), new(0, 0, 100, 100), default]);
        Assert.DoesNotContain(0u, cells);
        ScreenPrint.Blank(cells, area, [new(500, 300, 640, 199)]);
        Assert.Equal(ScreenPrint.Columns * 10, cells.Count(c => c == 0));
    }

    [Fact]
    public void The_overlay_covers_its_orb_and_its_panes_and_not_the_window_it_hangs_in()
    {
        var places = Covers();
        Assert.Equal([new(900, 0, 120, 104), new(841, 34, 238, 132)], places);
        Assert.True(places.Sum(p => p.W * p.H) < 0.1 * Strip.W * Strip.H);
        // On its way a pane can be anywhere above its place.
        Assert.Equal(new(841, 0, 238, 166), Covers(moves: true)[1]);
        Assert.Empty(StageCover.Of(Strip, 1, null, [new(default, true)]));
        // In the pixels of its monitor, and never beyond its window.
        Assert.All(StageCover.Of(new(-1440, 100, 996, 1230), 1.5, (332, 44), [new(new(72, 82, 520, 600), false)]), p => Assert.True(p.X >= -1440 && p.Y >= 100 && p.Right <= -444 && p.Bottom <= 1330));
        Assert.Equal(new Box(-1032, 100, 180, 156), StageCover.Of(new(-1440, 100, 996, 1230), 1.5, (332, 44), [])[0]);
    }

    [Fact]
    public void Also_while_it_drops_in_all_of_it_is_covered()
    {
        var window = new Box(420, 0, 1100, 640);
        var field = new OrbField(OrbLook.Working);
        var drop = new Drop(-112, 0.66, 0.255, 0.34);
        drop.Come();
        uint[]? last = null;
        for (var n = 0; n < 60; n++)
        {
            drop.Step(1 / 60.0);
            field.Step(16.7);
            var now = ScreenPrint.Of(Copy(window, field, drop.Value), 1100, 640);
            ScreenPrint.Blank(now, window, Covers(moves: true));
            if (last is not null) Assert.Empty(ScreenPrint.Changed(last, now));
            last = now;
        }
    }
}
