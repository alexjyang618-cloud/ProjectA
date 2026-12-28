namespace Cue.Core.Look;

/// <summary>
/// Paints the dots as small discs. How much of a pixel a disc covers is worked out exactly, not sampled, so dots of a pixel
/// or two stay round and move smoothly. Allocates nothing.
/// </summary>
public static class OrbPaint
{
    /// <summary>The ball is this much of the orb, across.</summary>
    private const double Ball = 0.8;
    /// <summary>In units of a 60 unit orb. A smaller dot would only flicker.</summary>
    private const double SmallestRadius = 0.45;
    /// <summary>In pixels. No dot of an orb of up to 1200 pixels comes near it.</summary>
    private const double LargestRadius = 64;

    /// <param name="dots">What <see cref="OrbField.Dots"/> holds. Dots that are no numbers or lie outside are left out.</param>
    /// <param name="pixels">Premultiplied BGRA, cleared here first. The middle of the picture is the middle of the orb.</param>
    /// <param name="width">In pixels, as is the height.</param>
    /// <param name="height">Rows from the top.</param>
    /// <param name="stride">Bytes from one row to the next.</param>
    /// <param name="scale">Pixels per unit of a 60 unit orb.</param>
    /// <param name="argb">The colour of the dots.</param>
    public static void Dots(ReadOnlySpan<OrbDot> dots, Span<byte> pixels, int width, int height, int stride, double scale, uint argb)
    {
        pixels.Clear();
        Add(dots, pixels, width, height, stride, scale, argb);
    }

    /// <summary>The same, over what is in the picture already.</summary>
    public static void Add(ReadOnlySpan<OrbDot> dots, Span<byte> pixels, int width, int height, int stride, double scale, uint argb)
    {
        if (width <= 0 || height <= 0 || !(scale > 0) || !double.IsFinite(scale)) return;
        if (stride < width * 4L || pixels.Length < (height - 1) * (long)stride + width * 4L) throw new ArgumentException("The picture does not fit into the pixels.", nameof(pixels));

        const int edges = 2 * (int)LargestRadius + 3;
        Span<double> across = stackalloc double[edges], above = stackalloc double[edges];
        double middleX = width / 2.0, middleY = height / 2.0, reach = 30 * Ball * scale, strength = argb >> 24;
        uint b = argb & 255, g = argb >> 8 & 255, r = argb >> 16 & 255;
        foreach (var dot in dots)
        {
            double x = middleX + dot.X * reach, y = middleY - dot.Y * reach, size = Math.Min(LargestRadius, Math.Max(SmallestRadius, dot.R) * scale), alpha = Math.Min(1, dot.A) * strength;
            // Written so that what is not a number fails, too.
            if (!(dot.A >= 0.02 && size > 0 && x + size > 0 && x - size < width && y + size > 0 && y - size < height)) continue;

            int left = Math.Max(0, (int)Math.Floor(x - size)), right = Math.Min(width, (int)Math.Ceiling(x + size));
            int top = Math.Max(0, (int)Math.Floor(y - size)), bottom = Math.Min(height, (int)Math.Ceiling(y + size));
            // Per corner of the pixels, how much of the disc lies above and to the left of it. Four corners give one pixel.
            for (var i = left; i <= right; i++) across[i - left] = Before(i - x, size);
            for (var i = left; i <= right; i++) above[i - left] = Corner(i - x, top - y, size, across[i - left], Before(top - y, size));
            for (var row = top; row < bottom; row++)
            {
                double under = row + 1 - y, all = Before(under, size), up = above[0], down = Corner(left - x, under, size, across[0], all);
                above[0] = down;
                var line = pixels.Slice(row * stride + left * 4, (right - left) * 4);
                for (var i = 1; i <= right - left; i++)
                {
                    double nextUp = above[i], nextDown = Corner(left + i - x, under, size, across[i], all);
                    var cover = (uint)(alpha * Math.Clamp(nextDown - down - nextUp + up, 0, 1) + 0.5);
                    (up, down) = (nextUp, nextDown);
                    above[i] = nextDown;
                    if (cover == 0) continue;
                    var pixel = line.Slice((i - 1) * 4, 4);
                    pixel[0] = Over(b, pixel[0], cover);
                    pixel[1] = Over(g, pixel[1], cover);
                    pixel[2] = Over(r, pixel[2], cover);
                    pixel[3] = Over(255, pixel[3], cover);
                }
            }
        }
    }

    private static byte Over(uint colour, uint under, uint cover) => (byte)((colour * cover + under * (255 - cover) + 127) / 255);

    /// <summary>The area of a disc around 0 that lies before a line at x.</summary>
    private static double Before(double x, double r)
    {
        if (x <= -r) return 0;
        if (x >= r) return Math.PI * r * r;
        return Math.PI * r * r / 2 + x * Math.Sqrt(r * r - x * x) + r * r * Math.Asin(x / r);
    }

    /// <summary>The area of the disc that lies before x and above y, from what lies before x and what lies above y.</summary>
    private static double Corner(double x, double y, double r, double beforeX, double aboveY)
    {
        if (x * x + y * y < r * r) return (beforeX + aboveY) / 2 - Math.PI * r * r / 4 + x * y;
        if (x < 0) return y < 0 ? 0 : beforeX;
        return y < 0 ? aboveY : Math.Max(0, beforeX + aboveY - Math.PI * r * r);
    }
}
