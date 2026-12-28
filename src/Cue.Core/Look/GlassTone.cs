namespace Cue.Core.Look;

/// <summary>
/// What becomes of the screen behind a pane of glass: more colour, then a lift towards white (light glass) or black (dark glass) that keeps
/// its hue, and in the end nothing darker than <see cref="Floor"/> or lighter than <see cref="Ceiling"/>. The tint of the pane comes over
/// that. So whatever lies behind, white, black or a photo, the ground under the text stays within a known range, and the text can be read.
/// Windows does the same sum where it blurs the glass itself.
/// </summary>
public static class GlassTone
{
    /// <summary>How much stronger colours get. 1 leaves them alone.</summary>
    public const double Colour = 1.8;
    /// <summary>How far it is lifted: 0 not at all, 1 to plain white or black.</summary>
    public const double Lift = 0.42;
    /// <summary>0 to 1, for red, green and blue alike.</summary>
    public const double Floor = 0.58, Ceiling = 0.42;

    // What Windows' own effect takes for the grey of a colour.
    private const double Red = 0.2126, Green = 0.7152, Blue = 0.0722;

    /// <summary>One colour of what is behind, 0 to 1 each.</summary>
    public static (double R, double G, double B) Of(double r, double g, double b, bool dark)
    {
        var grey = r * Red + g * Green + b * Blue;
        double One(double c)
        {
            var strong = Math.Clamp(grey + (c - grey) * Colour, 0, 1);
            return dark ? Math.Min(strong * (1 - Lift), Ceiling) : Math.Max(Lift + (1 - Lift) * strong, Floor);
        }
        return (One(r), One(g), One(b));
    }

    /// <summary>A colour over another one.</summary>
    /// <param name="argb">Not premultiplied.</param>
    public static (double R, double G, double B) Over(uint argb, (double R, double G, double B) ground)
    {
        var a = (argb >> 24) / 255.0;
        double One(int by, double under) => (argb >> by & 255) / 255.0 * a + under * (1 - a);
        return (One(16, ground.R), One(8, ground.G), One(0, ground.B));
    }

    /// <summary>How well one can be read on the other, 1 to 21, as WCAG reckons it. 4.5 is enough for text.</summary>
    public static double Contrast((double R, double G, double B) a, (double R, double G, double B) b)
    {
        static double One(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        static double Light((double R, double G, double B) c) => 0.2126 * One(c.R) + 0.7152 * One(c.G) + 0.0722 * One(c.B) + 0.05;
        var (x, y) = (Light(a), Light(b));
        return Math.Max(x, y) / Math.Min(x, y);
    }
}

/// <summary>The shadow under a pane of glass, as a picture that is stretched in its middle to any size.</summary>
public static class GlassShade
{
    /// <summary>Room that the shadow needs around the pane, and how much of the pane is in the picture on each side: half of the lowest one, a pill.</summary>
    public const double Room = 48, Inside = 18;

    /// <summary>Two shadows, as a thing has that floats: a wide one that says how high, and a small one close to its edge.</summary>
    public static (double Soft, double Down, double Strength)[] Layers(bool dark) => dark ? [(15, 10, 0.40), (2.4, 1.2, 0.34)] : [(15, 10, 0.17), (2.4, 1.2, 0.13)];

    /// <summary>How much of an edge that is this soft lies at this distance outside of it.</summary>
    public static double Edge(double outside, double soft) => 1 / (1 + Math.Exp(1.7 * outside / soft));

    /// <summary>Pixels each way at this scale. The two in the middle are the ones to stretch.</summary>
    public static int Wide(double scale) => 2 * Border(scale) + 2;
    public static int Border(double scale) => (int)Math.Ceiling((Room + Inside) * scale);

    /// <param name="pixels">Premultiplied BGRA.</param>
    /// <param name="scale">Pixels per unit.</param>
    /// <param name="dark">For the dark glass.</param>
    /// <param name="rgb">The colour of the shadow.</param>
    public static void Paint(Span<byte> pixels, double scale, bool dark, uint rgb)
    {
        var wide = Wide(scale);
        double middle = wide / 2.0, half = middle / scale - Room;
        for (var row = 0; row < wide; row++)
            for (var col = 0; col < wide; col++)
            {
                double x = Math.Abs((col + 0.5 - middle) / scale), y = (row + 0.5 - middle) / scale, light = 1;
                foreach (var (soft, down, strength) in Layers(dark))
                {
                    // The distance to a box with round corners.
                    double u = Math.Max(0, x - half + Inside), v = Math.Max(0, Math.Abs(y - down) - half + Inside);
                    light *= 1 - strength * Edge(Math.Sqrt(u * u + v * v) - Inside, soft);
                }
                // Nothing is cut off at the edge of the picture.
                var near = Math.Min(middle / scale - x, middle / scale - Math.Abs(y));
                var a = (1 - light) * Math.Clamp(near / 6, 0, 1);
                var at = (row * wide + col) * 4;
                for (var c = 0; c < 3; c++) pixels[at + c] = (byte)((rgb >> 8 * c & 255) * a + 0.5);
                pixels[at + 3] = (byte)(255 * a + 0.5);
            }
    }
}
