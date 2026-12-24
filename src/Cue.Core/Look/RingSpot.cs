namespace Cue.Core.Look;

/// <summary>
/// Where the ring and its words stand on the screen, in whole pixels. The words stand below the ring; above it, beside it or in it where
/// there is no room. docs/DESIGN.md has the sizes.
/// </summary>
/// <param name="Ring">The outer edge of the ring.</param>
/// <param name="Corner">Its radius, in pixels.</param>
/// <param name="Side">Where the words stand, seen from the ring: (0, 1) is below, (0, 0) in it.</param>
public readonly record struct RingSpot(Box Ring, double Corner, Box Words, (int X, int Y) Side)
{
    /// <summary>In units: between the control and the ring, how thick the ring is with both its light lines, between the ring and the words, to the edge of the screen.</summary>
    public const double Gap = 4, Thick = 4.5, Between = 8, Rim = 2, Edge = 8;
    /// <summary>The corners, as those of the pill. What is smaller is round.</summary>
    public const double Round = 18;

    /// <param name="control">In screen pixels.</param>
    /// <param name="screen">The free part of its monitor, in pixels.</param>
    /// <param name="wide">The words on their glass, in units.</param>
    public static RingSpot Of(Box control, Box screen, double scale, double wide, double tall)
    {
        double Px(double units) => Math.Round(units * scale, MidpointRounding.AwayFromZero);
        double Within(double at, double size, double from, double to, double edge) => Math.Max(from + edge, Math.Min(at, to - edge - size));

        double off = Px(Gap) + Px(Thick), rim = Px(Rim);
        // A control at the edge of the screen, and one as large as the screen, still have a whole ring.
        double left = Math.Max(screen.X + rim, Math.Floor(control.X) - off), top = Math.Max(screen.Y + rim, Math.Floor(control.Y) - off);
        double right = Math.Min(screen.Right - rim, Math.Ceiling(control.Right) + off), bottom = Math.Min(screen.Bottom - rim, Math.Ceiling(control.Bottom) + off);
        var least = 2 * off;
        var ring = new Box(Math.Min(left, screen.Right - rim - least), Math.Min(top, screen.Bottom - rim - least), Math.Max(least, right - left), Math.Max(least, bottom - top));

        double w = Math.Ceiling(wide * scale), h = Math.Ceiling(tall * scale), between = Px(Between), edge = Px(Edge);
        (int X, int Y) side = ring.Bottom + between + h + edge <= screen.Bottom ? (0, 1)
            : ring.Y - between - h - edge >= screen.Y ? (0, -1)
            : ring.Right + between + w + edge <= screen.Right ? (1, 0)
            : ring.X - between - w - edge >= screen.X ? (-1, 0) : (0, 0);
        double x = side.X switch { 1 => ring.Right + between, -1 => ring.X - between - w, _ => Within(Math.Round(ring.MidX - w / 2), w, screen.X, screen.Right, edge) };
        double y = side switch { (0, 1) => ring.Bottom + between, (0, -1) => ring.Y - between - h, (0, 0) => ring.Bottom - Px(Thick) - between - h, _ => Within(Math.Round(ring.MidY - h / 2), h, screen.Y, screen.Bottom, edge) };
        return new(ring, Math.Min(Px(Round), Math.Min(ring.W, ring.H) / 2), new(x, y, w, h), side);
    }
}
