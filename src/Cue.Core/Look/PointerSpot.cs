namespace Cue.Core.Look;

/// <summary>
/// Where Cue's own pointer stands and which way it points, in screen pixels: with its tip on the very point that Cue presses, and at a corner
/// of the ring where the owner is shown something. docs/DESIGN.md has the sizes.
/// </summary>
/// <param name="X">Its tip.</param>
/// <param name="Heading">Degrees, clockwise: 0 points to the right, 90 down.</param>
public readonly record struct PointerSpot(double X, double Y, double Heading)
{
    /// <summary>The arrow, in units: from its tip to the ends of its wings, half of its width, and how deep its back is cut in.</summary>
    public const double Long = 24, Half = 10, Notch = 6;
    /// <summary>Where it presses it points up and to the left, as every cursor does: so many degrees from the right.</summary>
    private const double Up = -122;
    /// <summary>Of the light around it: so much is not cut off by the edge of the screen.</summary>
    private const double Light = 3;
    /// <summary>From its tip to each side of its window, in units: room for all of it whichever way it points, its light, and the ripple at the click.</summary>
    public const double Reach = 52;

    /// <summary>The control's outline stands so far off it, in units.</summary>
    private const double Off = RingSpot.Gap + RingSpot.Thick;

    private static double Px(double units, double scale) => Math.Round(units * scale, MidpointRounding.AwayFromZero);

    /// <summary>On the point of a click, lying below it to the right as every cursor does. Where the screen ends there it turns to a side that has room.</summary>
    /// <param name="screen">The whole monitor of that point, in pixels.</param>
    public static PointerSpot On(double x, double y, Box screen, double scale)
    {
        // At the very edge no way has room for all of its light, so the one that shows most of it is taken, the usual one first.
        return new[] { Up, -180 - Up, -Up, 180 + Up }.Select(way => new PointerSpot(Math.Round(x), Math.Round(y), way)).MaxBy(s => Shows(s.Body(scale), screen));

        static double Shows(Box a, Box b) =>
            Math.Round(Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y)));
    }

    /// <summary>
    /// Just outside the outline of a control, pointing at it: at an upper corner, the nearer one first. Where that is off the screen or on the
    /// words, at a lower corner or beside it. In a control as large as the screen it points into the middle.
    /// </summary>
    /// <param name="words">Where the words of the ring stand, or empty.</param>
    /// <param name="fromX">Where it comes from.</param>
    /// <param name="was">Where it pointed before the control moved: it keeps its corner as long as there is room.</param>
    public static PointerSpot At(Box control, Box words, Box screen, double scale, double fromX, PointerSpot? was = null)
    {
        var off = Px(Off, scale);
        double left = Math.Floor(control.X) - off, right = Math.Ceiling(control.Right) + off, top = Math.Floor(control.Y) - off, bottom = Math.Ceiling(control.Bottom) + off, midY = Math.Round(control.MidY);
        // What is small and in the corner of the screen has its middle too near to the edge.
        double room = Math.Floor((Half + Light) * scale) + 1, beside = Math.Max(screen.Y + room, Math.Min(midY, screen.Bottom - room));
        PointerSpot topLeft = new(left, top, 45), topRight = new(right, top, 135), footLeft = new(left, bottom, -45), footRight = new(right, bottom, -135), onLeft = new(left, beside, 0), onRight = new(right, beside, 180);
        var near = fromX <= control.MidX;
        PointerSpot[] places = near ? [topLeft, topRight, footLeft, footRight, onLeft, onRight] : [topRight, topLeft, footRight, footLeft, onRight, onLeft];
        if (was is { } old && places.FirstOrDefault(p => p.Heading == old.Heading) is { X: var x } kept && x != 0 && Inside(kept.Body(scale), screen)) return kept;
        foreach (var place in places)
            if (place.Body(scale) is var body && Inside(body, screen) && (words.Empty || !body.Hits(words))) return place;
        return new(Math.Round(control.MidX), midY, -135);
    }

    /// <summary>What the line goes around, in screen pixels: the heart, where it goes around the heart and not around the button that holds it.</summary>
    /// <param name="line">The line in pixels from the control's top left corner, or null when it is the rounded box around all of the control.</param>
    public static Box Shown(Box control, Outline? line, double scale)
    {
        if (line is null) return control;
        var (b, off) = (line.Bounds, Tracer.Off * scale);
        return new(control.X + b.X + off, control.Y + b.Y + off, Math.Max(1, b.W - 2 * off), Math.Max(1, b.H - 2 * off));
    }

    /// <summary>The words are what the ring's window covers and the ring itself does not.</summary>
    /// <param name="all">The ring and its words together, in pixels.</param>
    public static Box Words(Box control, Box all, double scale)
    {
        // A little more than the outline, so that rounding never makes words of it. The words stand a gap further out.
        double ring = Px(Off, scale) + 2, off = Px(Off, scale) + Px(RingSpot.Between, scale) - 1;
        if (all.Empty) return default;
        if (all.Bottom > control.Bottom + ring) return new(all.X, control.Bottom + off, all.W, all.Bottom - control.Bottom - off);
        if (all.Y < control.Y - ring) return new(all.X, all.Y, all.W, control.Y - off - all.Y);
        if (all.Right > control.Right + ring) return new(control.Right + off, all.Y, all.Right - control.Right - off, all.H);
        return all.X < control.X - ring ? new(all.X, all.Y, control.X - off - all.X, all.H) : default;
    }

    /// <summary>Where the work in a field shows when nothing was clicked there: at its end, in the middle of its height.</summary>
    public static (int X, int Y) In(Box field, double scale) => ((int)Math.Round(field.Right - Math.Min(field.W / 2, 28 * scale)), (int)Math.Round(field.MidY));

    /// <summary>The middle of the orb, under the upper edge of the free part of its monitor.</summary>
    public static (double X, double Y) Orb(Box work, double scale) => (Math.Round(work.MidX), Math.Round(work.Y + 44 * scale));

    /// <summary>The window around it: whole pixels, with the tip in the middle.</summary>
    public static Box Window(double x, double y, double scale)
    {
        var half = Math.Ceiling(Reach * scale);
        return new(Math.Round(x) - half, Math.Round(y) - half, 2 * half, 2 * half);
    }

    /// <summary>What it covers, in pixels.</summary>
    public Box Body(double scale)
    {
        var (sin, cos) = Math.SinCos(Heading * Math.PI / 180);
        double Along(double side, double back) => -back * cos - side * sin;
        double Down(double side, double back) => -back * sin + side * cos;
        double[] xs = [0, Along(Half, Long), Along(-Half, Long)], ys = [0, Down(Half, Long), Down(-Half, Long)];
        return new(X + (xs.Min() - Light) * scale, Y + (ys.Min() - Light) * scale, (xs.Max() - xs.Min() + 2 * Light) * scale, (ys.Max() - ys.Min() + 2 * Light) * scale);
    }

    private static bool Inside(Box a, Box b) => a.X >= b.X && a.Y >= b.Y && a.Right <= b.Right && a.Bottom <= b.Bottom;

    /// <summary>One corner of the outline: a line to <see cref="From"/>, then a curve to <see cref="To"/> that bends towards <see cref="Bend"/>.</summary>
    public readonly record struct Corner((double X, double Y) From, (double X, double Y) Bend, (double X, double Y) To);

    /// <summary>
    /// The arrow with its round corners, in units, pointing to the right with its tip at 0, 0: two wings and a back that is cut in, so that nobody
    /// takes it for a mark of the page. The first corner is the tip.
    /// </summary>
    public static IReadOnlyList<Corner> Shape { get; } = Round();

    private static Corner[] Round()
    {
        // The tip is the sharpest, so that it is seen which way it points.
        double[] cuts = [2.6, 3.6, 3, 3.6];
        // A round corner ends before the sharp one would, by this much at the tip.
        var early = cuts[0] * Long / Math.Sqrt(Long * Long + Half * Half) / 2;
        (double X, double Y)[] points = [(early, 0), (early - Long, Half), (early - Long + Notch, 0), (early - Long, -Half)];
        static (double, double) Towards((double X, double Y) a, (double X, double Y) b, double cut)
        {
            var part = cut / Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            return (a.X + (b.X - a.X) * part, a.Y + (b.Y - a.Y) * part);
        }
        return [.. points.Select((p, i) => new Corner(Towards(p, points[(i + 3) % 4], cuts[i]), p, Towards(p, points[(i + 1) % 4], cuts[i])))];
    }
}
