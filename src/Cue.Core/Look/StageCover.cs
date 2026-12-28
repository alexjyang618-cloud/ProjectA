namespace Cue.Core.Look;

/// <summary>
/// The places on the screen where the overlay draws: its orb, and its panes with their shadows. The window that it hangs in is much
/// larger and mostly clear, and what shows through there is not Cue's.
/// </summary>
public static class StageCover
{
    /// <summary>A pane of glass, in units of the overlay.</summary>
    /// <param name="Moves">It drops in or leaves, so it can be anywhere between the upper edge and its place.</param>
    public readonly record struct Pane(Box At, bool Moves);

    /// <param name="strip">The window of the overlay, in pixels of the screen.</param>
    /// <param name="scale">Pixels per unit.</param>
    /// <param name="orb">The middle of the orb when it hangs still, in units, or null when it is away.</param>
    /// <param name="panes">The panes that are there or on their way.</param>
    public static List<Box> Of(Box strip, double scale, (double X, double Y)? orb, IEnumerable<Pane> panes)
    {
        var places = new List<Box>();
        void Add(double left, double top, double right, double bottom)
        {
            double x = Math.Floor(Math.Max(strip.X, strip.X + left * scale)), y = Math.Floor(Math.Max(strip.Y, strip.Y + top * scale));
            double r = Math.Ceiling(Math.Min(strip.Right, strip.X + right * scale)), b = Math.Ceiling(Math.Min(strip.Bottom, strip.Y + bottom * scale));
            if (r > x && b > y) places.Add(new(x, y, r - x, b - y));
        }
        // It comes from above the edge, and stands so near to it that the way there is hardly larger than the place.
        if (orb is { } o) Add(o.X - OrbBody.Half, 0, o.X + OrbBody.Half, o.Y + OrbBody.Half);
        foreach (var (at, moves) in panes)
            if (!at.Empty) Add(at.X - GlassShade.Room, moves ? 0 : at.Y - GlassShade.Room, at.Right + GlassShade.Room, at.Bottom + GlassShade.Room);
        return places;
    }
}
