namespace Cue.Core.Look;

/// <summary>
/// One flight of Cue's pointer, in pixels and seconds: slow, fast, slow, in a gentle arc, and a touch too far at its end. It begins with the
/// speed that is left of the one before, so a new target halfway is no jolt.
/// </summary>
public sealed class Flight
{
    /// <summary>It goes too far by this much, in units, and comes back in this time.</summary>
    private const double Over = 2.5, Back = 0.14;
    /// <summary>The arc: a part of the way, and never more than this, in units.</summary>
    private const double Bow = 0.12, MostBow = 70;

    private readonly double fromX, fromY, toX, toY, pushX, pushY, bowX, bowY, overX, overY;
    private readonly bool dragged;

    /// <summary>Until it is there, and until it stands still.</summary>
    public double Time { get; }
    public double Ends { get; }
    /// <summary>The way as the crow flies, in degrees.</summary>
    public double Course { get; }

    private Flight(double fromX, double fromY, double toX, double toY, double time, double pushX = 0, double pushY = 0, double bow = 0, double over = 0, bool dragged = false)
    {
        (this.fromX, this.fromY, this.toX, this.toY, this.pushX, this.pushY, this.dragged, Time) = (fromX, fromY, toX, toY, pushX * time, pushY * time, dragged, time);
        double x = toX - fromX, y = toY - fromY, far = Math.Sqrt(x * x + y * y);
        Course = Math.Atan2(y, x) * 180 / Math.PI;
        Ends = time + (over > 0 ? Back : 0);
        if (far < 1) return;
        (x, y) = (x / far, y / far);
        (overX, overY, bowX, bowY) = (x * over, y * over, -y * bow, x * bow);
    }

    /// <summary>How long it takes to show something, by the way in units.</summary>
    public static double Showing(double far) => 0.35 + 0.25 * Math.Clamp((far - 200) / 1000, 0, 1);

    /// <summary>To the point of a click, by the way in units. The press waits until it is there, so it is quick, and still long enough to be seen.</summary>
    public static double Pressing(double far) => far < 60 ? 0.08 : 0.13 + 0.11 * Math.Clamp((far - 60) / 1000, 0, 1);

    /// <summary>In an arc. Going down it leaves downwards, so from under the orb it never goes behind the edge; else it bows upwards.</summary>
    /// <param name="screen">The monitor of the target. The arc turns to the other side when it would leave that.</param>
    public static Flight Arc(double fromX, double fromY, double toX, double toY, double scale, Box screen, double pushX = 0, double pushY = 0)
    {
        double x = toX - fromX, y = toY - fromY, far = Math.Sqrt(x * x + y * y), bow = Math.Min(far * Bow, MostBow * scale);
        // Seen along the way, bow > 0 lies to its right on the screen: for a way to the right that is below.
        var side = y > 0 ? Math.Sign(x) : -Math.Sign(x);
        if (side == 0) side = 1;
        if (far >= 1)
        {
            double midX = (fromX + toX) / 2 - y / far * bow * side, midY = (fromY + toY) / 2 + x / far * bow * side, edge = PointerSpot.Long * scale;
            if (midX < screen.X + edge || midX > screen.Right - edge || midY < screen.Y + edge || midY > screen.Bottom - edge) side = -side;
        }
        return new(fromX, fromY, toX, toY, Showing(far / scale), pushX, pushY, bow * side, Math.Min(Over * scale, far * 0.05));
    }

    /// <summary>Straight, slow at both ends: to a click, and after a control that moves.</summary>
    public static Flight Straight(double fromX, double fromY, double toX, double toY, double time, double pushX = 0, double pushY = 0) => new(fromX, fromY, toX, toY, time, pushX, pushY);

    /// <summary>While something is dragged: the same curve as Hands gives the real pointer, which has to do that.</summary>
    public static Flight Dragged(double fromX, double fromY, double toX, double toY, double time) => new(fromX, fromY, toX, toY, time, dragged: true);

    /// <summary>Where it is after so many seconds.</summary>
    public (double X, double Y) At(double seconds)
    {
        if (seconds >= Ends) return (toX, toY);
        double t = Math.Clamp(seconds / Time, 0, 1), over = 0;
        if (Ends > Time && seconds > Time * 0.7)
        {
            // Begins while it still flies and is over a moment after, with no jolt at either end.
            var s = Math.Sin(Math.PI * (seconds - Time * 0.7) / (Ends - Time * 0.7));
            over = s * s;
        }
        var bow = 16 * t * t * (1 - t) * (1 - t);
        return (Go(fromX, toX, pushX, t) + bowX * bow + overX * over, Go(fromY, toY, pushY, t) + bowY * bow + overY * over);
    }

    /// <summary>Pixels a second.</summary>
    public (double X, double Y) Speed(double seconds)
    {
        const double step = 0.0005;
        if (seconds >= Ends) return (0, 0);
        var (a, b) = (At(Math.Max(0, seconds - step)), At(seconds + step));
        var time = seconds + step - Math.Max(0, seconds - step);
        return ((b.X - a.X) / time, (b.Y - a.Y) / time);
    }

    /// <summary>The smoothest way from a place and a speed to a place at rest.</summary>
    private double Go(double from, double to, double push, double t)
    {
        var way = to - from;
        if (dragged) return from + way * (1 - (1 - t) * (1 - t) * (1 - t));
        return from + push * t + t * t * t * (10 * way - 6 * push + t * (-15 * way + 8 * push + t * (6 * way - 3 * push)));
    }
}
