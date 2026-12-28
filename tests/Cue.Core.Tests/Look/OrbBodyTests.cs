using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class OrbBodyTests
{
    private static readonly OrbInk Glass = new() { Dots = 0xFF101828, Tint = 0x80FBFCFE, Edge = 0x8CFFFFFF, Hair = 0x1F0B1A33, Shade = 0xFF0B1A33, Shadow = 0.2, Track = 0x24112244, Arc = 0xFF11151C };

    private static (byte[] Pixels, int Wide) Paint(in OrbInk ink, double scale, bool ringed = false)
    {
        var wide = 2 * (int)Math.Ceiling(OrbBody.Half * scale);
        var pixels = new byte[wide * wide * 4];
        OrbBody.Paint(pixels, wide, scale, ink, ringed);
        return (pixels, wide);
    }

    private static (int B, int G, int R, int A) At((byte[] Pixels, int Wide) p, double x, double y, double scale)
    {
        int col = (int)Math.Floor(p.Wide / 2.0 + x * scale), row = (int)Math.Floor(p.Wide / 2.0 + y * scale), i = (row * p.Wide + col) * 4;
        return (p.Pixels[i], p.Pixels[i + 1], p.Pixels[i + 2], p.Pixels[i + 3]);
    }

    /// <summary>The owner finds painted glare cheap: no highlight, no gloss, no shade that makes a ball of it.</summary>
    [Theory]
    [InlineData(1.0), InlineData(1.5), InlineData(2.0)]
    public void The_glass_has_one_even_tint_and_no_light_painted_on_it(double scale)
    {
        foreach (var ringed in new[] { false, true })
        {
            var p = Paint(Glass, scale, ringed);
            var middle = At(p, 0.5, 0.5, scale);
            Assert.Equal(0x80, middle.A);
            var most = (ringed ? OrbBody.Ringed : OrbBody.Pane) - 2;
            for (var y = -most; y < most; y += 0.7)
                for (var x = -most; x < most; x += 0.7)
                    if (x * x + y * y < (most - 1) * (most - 1)) Assert.Equal(middle, At(p, x, y, scale));
        }
    }

    [Fact]
    public void Its_edge_is_as_strong_on_one_side_as_on_the_other()
    {
        const double scale = 4;
        var p = Paint(Glass, scale);
        var line = Enumerable.Range(0, 72).Select(i => At(p, 29.5 * Math.Cos(i * Math.PI / 36), 29.5 * Math.Sin(i * Math.PI / 36), scale).A).ToList();
        Assert.True(line.Max() - line.Min() <= 3, $"{line.Min()} to {line.Max()}");
        Assert.True(line.Min() > 0x80 + 30);
        // From left to right it is its own mirror image: only the shadow falls, and that straight down.
        for (var row = 0; row < p.Wide; row++)
            for (var col = 0; col < p.Wide / 2; col++) Assert.Equal(p.Pixels[(row * p.Wide + col) * 4 + 3], p.Pixels[(row * p.Wide + p.Wide - 1 - col) * 4 + 3]);
    }

    [Fact]
    public void What_is_behind_shows_unless_it_has_paper()
    {
        Assert.Equal(0x80, At(Paint(Glass, 2), 0, 0, 2).A);
        var solid = Glass with { Paper = 0xFFE9EDF3 };
        Assert.Equal(255, At(Paint(solid, 2), 0, 0, 2).A);
        Assert.Equal(Glass, solid.Clear);
    }

    [Theory]
    [InlineData(1.0), InlineData(1.25), InlineData(2.0)]
    public void The_shadow_lies_below_fades_out_and_never_under_the_glass(double scale)
    {
        var p = Paint(Glass, scale);
        Assert.True(At(p, 0, 36, scale).A > At(p, 0, -36, scale).A + 4);
        for (var i = 0; i < p.Wide; i++) Assert.True(p.Pixels[i * 4 + 3] + p.Pixels[((p.Wide - 1) * p.Wide + i) * 4 + 3] <= 2);
        for (var i = 0; i < p.Pixels.Length; i += 4) Assert.True(p.Pixels[i] <= p.Pixels[i + 3] && p.Pixels[i + 1] <= p.Pixels[i + 3] && p.Pixels[i + 2] <= p.Pixels[i + 3]);
    }

    [Fact]
    public void High_contrast_is_a_plain_disc_with_an_edge()
    {
        var p = Paint(new() { Paper = 0xFFFFFFFF, Edge = 0xFF000000, Flat = true }, 4);
        Assert.Equal((255, 255, 255, 255), At(p, 10, -14, 4));
        Assert.Equal((0, 0, 0, 255), At(p, 30.5, 0, 4));
        Assert.Equal(0, At(p, 33, 0, 4).A);
    }

    [Fact]
    public void The_ring_runs_clockwise_from_the_top_as_far_as_its_share()
    {
        const double scale = 3;
        var wide = 2 * (int)(OrbBody.Half * scale);
        byte[] Ring(double share, double strength = 1) { var pixels = new byte[wide * wide * 4]; OrbBody.Ring(pixels, wide, scale, Glass, share, strength); return pixels; }
        int Full(byte[] pixels, double turn) => At((pixels, wide), 34.4 * Math.Sin(turn * Math.Tau), -34.4 * Math.Cos(turn * Math.Tau), scale).A;
        var part = Ring(0.4);
        foreach (var turn in new[] { 0.02, 0.1, 0.25, 0.38 }) Assert.Equal(255, Full(part, turn));
        foreach (var turn in new[] { 0.45, 0.6, 0.9 }) Assert.InRange(Full(part, turn), 0x20, 0x28);
        foreach (var turn in new[] { 0.0, 0.3, 0.7, 0.99 }) Assert.Equal(255, Full(Ring(1), turn));
        foreach (var turn in new[] { 0.0, 0.3, 0.7, 0.99 }) Assert.InRange(Full(Ring(0), turn), 0x20, 0x28);
        Assert.All(Ring(0.5, 0), b => Assert.Equal(0, b));
        Assert.InRange(Full(Ring(0.4, 0.5), 0.1), 120, 145);
    }

    [Fact]
    public void One_picture_goes_over_into_another()
    {
        byte[] a = [0, 100, 200, 255], b = [200, 100, 0, 55], into = new byte[4];
        OrbBody.Blend(a, b, into, 0); Assert.Equal(a, into);
        OrbBody.Blend(a, b, into, 1); Assert.Equal(b, into);
        OrbBody.Blend(a, b, into, 0.5); Assert.Equal([100, 100, 100, 155], into);
        Assert.Equal(0xFF808080, OrbInk.Between(new() { Dots = 0xFF000000 }, new() { Dots = 0xFFFFFFFF }, 0.5).Dots);
    }

    [Fact]
    public void Odd_sizes_paint_nothing_and_a_picture_that_is_too_small_is_refused()
    {
        var pixels = new byte[400];
        foreach (var scale in new[] { 0, -1, double.NaN, double.PositiveInfinity }) { Array.Fill(pixels, (byte)9); OrbBody.Paint(pixels, 10, scale, Glass); Assert.All(pixels, p => Assert.Equal(0, p)); }
        Assert.Throws<ArgumentException>(() => OrbBody.Paint(new byte[399], 10, 1, Glass));
        OrbBody.Ring(pixels, 10, double.NaN, Glass, 0.5, 1);
        OrbBody.Ring(pixels, 10, 0.1, Glass, double.NaN, 1);
    }
}
