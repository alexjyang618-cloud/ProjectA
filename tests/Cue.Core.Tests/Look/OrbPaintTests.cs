using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class OrbPaintTests
{
    private const uint White = 0xFFFFFFFF;

    private static byte[] Paint(int size, double scale, uint colour, params OrbDot[] dots)
    {
        var pixels = new byte[size * size * 4];
        OrbPaint.Dots(dots, pixels, size, size, size * 4, scale, colour);
        return pixels;
    }

    private static double Ink(byte[] pixels) => pixels.Where((_, i) => i % 4 == 3).Sum(a => a / 255.0);

    [Fact]
    public void A_dot_covers_its_area()
    {
        var chance = new Random(4);
        for (var n = 0; n < 150; n++)
        {
            double scale = new[] { 1, 1.25, 1.5, 1.75, 2, 4 }[n % 6], r = 0.5 + chance.NextDouble() * 2.5, a = 0.4 + chance.NextDouble() * 0.6;
            var ink = Ink(Paint((int)Math.Ceiling(60 * scale), scale, White, new OrbDot(chance.NextDouble() - 0.5, chance.NextDouble() - 0.5, r, a)));
            Assert.InRange(ink / (Math.PI * r * r * scale * scale * a), 0.98, 1.02);
        }
    }

    /// <summary>Each pixel on its own, against counting points in it.</summary>
    [Fact]
    public void Every_pixel_is_covered_as_much_as_it_should_be()
    {
        const int size = 16, points = 50;
        var chance = new Random(5);
        for (var n = 0; n < 60; n++)
        {
            double x = chance.NextDouble() * 1.4 - 0.7, y = chance.NextDouble() * 1.4 - 0.7, r = 0.45 + chance.NextDouble() * 5;
            var pixels = Paint(size, size / 60.0 * 1.5, White, new OrbDot(x, y, r, 1));
            double scale = size / 60.0 * 1.5, cx = size / 2.0 + x * 24 * scale, cy = size / 2.0 - y * 24 * scale;
            for (var row = 0; row < size; row++)
                for (var col = 0; col < size; col++)
                {
                    var hit = 0;
                    for (var k = 0; k < points * points; k++)
                    {
                        double dx = col + (k % points + 0.5) / points - cx, dy = row + (k / points + 0.5) / points - cy;
                        if (dx * dx + dy * dy < r * scale * r * scale) hit++;
                    }
                    Assert.InRange(pixels[(row * size + col) * 4 + 3] - 255.0 * hit / points / points, -3, 3);
                }
        }
    }

    [Fact]
    public void Dots_lie_over_each_other()
    {
        var half = Paint(60, 1, 0xFF4080C0, new OrbDot(0, 0, 3, 0.5));
        var twice = Paint(60, 1, 0xFF4080C0, new OrbDot(0, 0, 3, 0.5), new OrbDot(0, 0, 3, 0.5));
        var middle = (30 * 60 + 30) * 4;
        Assert.Equal([0x60, 0x40, 0x20, 0x7F], half[middle..(middle + 4)]);     // premultiplied: half of the colour
        Assert.Equal([0x90, 0x60, 0x30, 0xBF], twice[middle..(middle + 4)]);
        for (var i = 0; i < twice.Length; i += 4) Assert.True(twice[i] <= twice[i + 3] && twice[i + 1] <= twice[i + 3] && twice[i + 2] <= twice[i + 3]);
    }

    [Fact]
    public void Small_dots_have_a_least_size_and_faint_ones_are_left_out()
    {
        Assert.InRange(Ink(Paint(60, 1, White, new OrbDot(0, 0, 0.1, 1))), 0.6, 0.67);
        Assert.Equal(0, Ink(Paint(60, 1, White, new OrbDot(0, 0, 2, 0.019))));
        Assert.Equal(Paint(60, 1, White, new OrbDot(0, 0, 2, 1)), Paint(60, 1, White, new OrbDot(0, 0, 2, 1.7)));
    }

    /// <summary>Whatever the dots hold, nothing is written beside the picture: not before it, not after it, not between its rows.</summary>
    [Fact]
    public void Stays_inside_the_picture()
    {
        double[] odd = [double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue, 1e9, -1e9, 1.25, -1.25, 1.2499, 0, -0.0];
        var chance = new Random(6);
        double Any() => chance.Next(3) == 0 ? odd[chance.Next(odd.Length)] : chance.NextDouble() * 4 - 2;
        const int wide = 37, high = 23, stride = 160, around = 500;
        var room = new byte[around + stride * high + around];
        for (var n = 0; n < 2000; n++)
        {
            Array.Fill(room, (byte)7);
            var dots = Enumerable.Range(0, 20).Select(_ => new OrbDot(Any(), Any(), Any() * 10, Any())).ToArray();
            OrbPaint.Dots(dots, room.AsSpan(around, stride * high), wide, high, stride, 0.3 + chance.NextDouble() * 5, White);
            Assert.True(room.AsSpan(0, around).IndexOfAnyExcept((byte)7) < 0 && room.AsSpan(around + stride * high).IndexOfAnyExcept((byte)7) < 0);
            for (var row = 0; row < high; row++) Assert.True(room.AsSpan(around + row * stride + wide * 4, stride - wide * 4).IndexOfAnyExcept((byte)0) < 0);
        }
    }

    [Fact]
    public void Clears_what_was_there_and_refuses_a_picture_that_is_too_small()
    {
        var pixels = new byte[400];
        Array.Fill(pixels, (byte)9);
        OrbPaint.Dots([], pixels, 10, 10, 40, 1, White);
        Assert.All(pixels, p => Assert.Equal(0, p));
        foreach (var scale in new[] { 0, -1, double.NaN, double.PositiveInfinity }) OrbPaint.Dots([new(0, 0, 1, 1)], pixels, 10, 10, 40, scale, White);
        Assert.All(pixels, p => Assert.Equal(0, p));
        Assert.Throws<ArgumentException>(() => OrbPaint.Dots([], new byte[399], 10, 10, 40, 1, White));
        Assert.Throws<ArgumentException>(() => OrbPaint.Dots([], new byte[400], 10, 10, 39, 1, White));
    }
}
