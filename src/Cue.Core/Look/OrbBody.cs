namespace Cue.Core.Look;

/// <summary>The colours of the orb, as ARGB that is not premultiplied.</summary>
public readonly record struct OrbInk
{
    public uint Dots { get; init; }
    /// <summary>Under the tint. No alpha: what is behind the orb shows. Opaque: where nothing can be seen through.</summary>
    public uint Paper { get; init; }
    /// <summary>The tint of the glass, the same all over.</summary>
    public uint Tint { get; init; }
    /// <summary>The thin line inside its edge and the one outside, the same all the way round.</summary>
    public uint Edge { get; init; }
    public uint Hair { get; init; }
    /// <summary>The shadow on the ground, and how strong it is.</summary>
    public uint Shade { get; init; }
    public double Shadow { get; init; }
    /// <summary>The ring around it: the whole way, and what is there.</summary>
    public uint Track { get; init; }
    public uint Arc { get; init; }
    /// <summary>High contrast: a plain disc with an edge.</summary>
    public bool Flat { get; init; }

    /// <summary>The same with nothing under the tint: what is behind shows.</summary>
    public OrbInk Clear => this with { Paper = 0 };

    /// <summary>The dots and the ring on their way from one set of colours to another.</summary>
    public static OrbInk Between(in OrbInk a, in OrbInk b, double share) =>
        share <= 0 ? a : share >= 1 ? b : a with { Dots = Between(a.Dots, b.Dots, share), Track = Between(a.Track, b.Track, share), Arc = Between(a.Arc, b.Arc, share) };

    private static uint Between(uint a, uint b, double share)
    {
        uint One(int by) => (uint)Math.Round((a >> by & 255) * (1 - share) + (b >> by & 255) * share) << by;
        return One(24) | One(16) | One(8) | One(0);
    }
}

/// <summary>
/// Paints the orb without its dots: a flat round pane of glass. An even tint, a thin line along its edge that is as strong on one side as on
/// the other, and a soft shadow. No highlight, no gloss, no shade that makes a ball of it: the owner finds painted glare cheap, and the glass
/// is real, since what is behind it is blurred. That is not in here. Sizes are in units of a 60 unit orb.
/// </summary>
public static class OrbBody
{
    /// <summary>Half of the pane across, and how far the glass reaches with the ring around it.</summary>
    public const double Pane = 30, Ringed = 38;
    /// <summary>From the middle to the edge of the picture: the shadow needs that much.</summary>
    public const double Half = 60;
    private const double RingMiddle = 34.4, RingLine = 2.6, Down = 5;

    /// <param name="pixels">Premultiplied BGRA, square. Its middle is the middle of the orb.</param>
    /// <param name="wide">In pixels.</param>
    /// <param name="scale">Pixels per unit.</param>
    /// <param name="ink">The colours.</param>
    /// <param name="ringed">Larger, so that the ring runs inside of it.</param>
    public static void Paint(Span<byte> pixels, int wide, double scale, in OrbInk ink, bool ringed = false)
    {
        if (pixels.Length < wide * wide * 4) throw new ArgumentException("The picture does not fit into the pixels.", nameof(pixels));
        pixels.Clear();
        if (wide <= 0 || !(scale > 0) || !double.IsFinite(scale)) return;
        double middle = wide / 2.0, reach = ringed ? Ringed : Pane, far = ink.Flat ? reach + 2 : Half;
        for (var row = 0; row < wide; row++)
        {
            var y = (row + 0.5 - middle) / scale;
            if (Math.Abs(y) > far) continue;
            for (var col = 0; col < wide; col++)
            {
                double x = (col + 0.5 - middle) / scale, d = Math.Sqrt(x * x + y * y);
                if (d > far) continue;
                // How much of the pixel a disc of this size covers.
                double Disc(double r) => Math.Clamp((r - d) * scale + 0.5, 0, 1);
                var glass = Disc(reach);
                Mix m = default;
                if (ink.Flat)
                {
                    m.Add(ink.Edge, Disc(reach + 1));
                    m.Add(ink.Paper, Disc(Pane));
                }
                else
                {
                    if (glass < 1)
                    {
                        // Never seen through the glass: a wide soft one, and a small one close to the edge. Nothing of it is cut off at the edge of the picture.
                        double low = Math.Sqrt(x * x + (y - Down) * (y - Down)), soft = Math.Exp(-Square(Math.Max(0, low - reach + 9) / 12.5)), close = 0.45 * Math.Exp(-Square(Math.Max(0, d - reach) / 2.2));
                        m.Add(ink.Shade, (1 - glass) * ink.Shadow * (soft + close * (1 - soft)) * (1 - Smooth(Half - 12, Half - 1, d)));
                        m.Add(ink.Hair, (1 - glass) * Line(d, reach + 0.5, 1, scale));
                    }
                    m.Add(ink.Paper, glass);
                    m.Add(ink.Tint, glass);
                    m.Add(ink.Edge, glass * Line(d, reach - 0.5, 1, scale));
                }
                m.Write(pixels, (row * wide + col) * 4);
            }
        }
    }

    /// <summary>The line of the ring over a picture: clockwise from the top, with round ends.</summary>
    /// <param name="share">How much of it is full, 0 to 1.</param>
    /// <param name="strength">How far it has come, 0 to 1.</param>
    public static void Ring(Span<byte> picture, int wide, double scale, in OrbInk ink, double share, double strength)
    {
        if (!(strength > 0) || !(scale > 0) || wide <= 0 || picture.Length < wide * wide * 4) return;
        double middle = wide / 2.0, half = RingLine / 2, far = RingMiddle + half + 1 / scale, near = RingMiddle - half - 1 / scale, full = share * Math.Tau;
        double endX = Math.Sin(full) * RingMiddle, endY = -Math.Cos(full) * RingMiddle;
        int first = Math.Max(0, (int)(middle - far * scale)), last = Math.Min(wide - 1, (int)(middle + far * scale));
        for (var row = first; row <= last; row++)
            for (var col = first; col <= last; col++)
            {
                double x = (col + 0.5 - middle) / scale, y = (row + 0.5 - middle) / scale, d = x * x + y * y;
                if (d > far * far || d < near * near) continue;
                double Dot(double cx, double cy) => Math.Clamp((half - Math.Sqrt(Square(x - cx) + Square(y - cy))) * scale + 0.5, 0, 1);
                var line = Line(Math.Sqrt(d), RingMiddle, RingLine, scale);
                var at = (row * wide + col) * 4;
                Lay(picture, at, ink.Track, line * strength);
                if (!(share > 0.0005)) continue;
                if (share < 0.9995)
                {
                    var turn = Math.Atan2(x, -y);
                    if (turn < 0) turn += Math.Tau;
                    if (turn > full) line = Math.Max(Dot(0, -RingMiddle), Dot(endX, endY));
                }
                Lay(picture, at, ink.Arc, line * strength);
            }
    }

    /// <summary>One picture on its way into another of the same size: at 0 it is the first, at 1 the second.</summary>
    public static void Blend(ReadOnlySpan<byte> from, ReadOnlySpan<byte> to, Span<byte> into, double share)
    {
        var k = (int)Math.Round(Math.Clamp(share, 0, 1) * 256);
        for (var i = 0; i < into.Length; i++) into[i] = (byte)((from[i] * (256 - k) + to[i] * k + 128) >> 8);
    }

    private static void Lay(Span<byte> picture, int at, uint argb, double share)
    {
        var k = share * (argb >> 24) / 255;
        if (k <= 0) return;
        byte One(uint colour, byte under) => (byte)(colour * k + under * (1 - k) + 0.5);
        (picture[at], picture[at + 1], picture[at + 2], picture[at + 3]) = (One(argb & 255, picture[at]), One(argb >> 8 & 255, picture[at + 1]), One(argb >> 16 & 255, picture[at + 2]), One(255, picture[at + 3]));
    }

    /// <summary>How much of a pixel at this distance a round line covers.</summary>
    private static double Line(double d, double r, double thick, double scale) => Math.Clamp((thick / 2 - Math.Abs(d - r)) * scale + 0.5, 0, Math.Min(1, thick * scale));
    private static double Smooth(double a, double b, double x) { var t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
    private static double Square(double x) => x * x;

    /// <summary>A pixel while colours are laid over each other.</summary>
    private struct Mix
    {
        private double r, g, b, a;

        public void Add(uint argb, double share)
        {
            var k = Math.Clamp(share, 0, 1) * (argb >> 24) / 255;
            if (k <= 0) return;
            (r, g, b, a) = (r * (1 - k) + (argb >> 16 & 255) * k, g * (1 - k) + (argb >> 8 & 255) * k, b * (1 - k) + (argb & 255) * k, a * (1 - k) + 255 * k);
        }

        public readonly void Write(Span<byte> pixels, int at)
        {
            var top = (byte)(a + 0.5);
            if (top == 0) return;
            // Premultiplied: no colour may be stronger than how much there is of it.
            byte One(double v) => (byte)Math.Min((double)top, v + 0.5);
            (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (One(b), One(g), One(r), top);
        }
    }
}
