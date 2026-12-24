// Adapted from Thinking Orbs 0.1.2 by Yogesh (MIT, thinking-orbs-LICENSE.txt).
using static Cue.Core.Look.OrbShapes;

namespace Cue.Core.Look;

/// <summary>What moves over the orb, each as a function of time in ms.</summary>
internal static class OrbTimes
{
    public static double Clamp(double x) => x < 0 ? 0 : x > 1 ? 1 : x;
    public static double Ease(double x) => (1 - Math.Cos(Math.PI * Clamp(x))) / 2;

    /// <summary>How long one turn of the ball takes. The ball goes on turning from look to look, only its pace changes.</summary>
    public static double Turn(OrbLook look) => look switch
    {
        OrbLook.Listening or OrbLook.Thinking => 6500,
        OrbLook.Working or OrbLook.Command => 3000,
        OrbLook.Clicking or OrbLook.Typing => 60000,
        _ => 13000,
    };

    /// <summary>Slow: the angle of a ball that turns, stops and springs back.</summary>
    public static double Rewind(double t)
    {
        const double pace = Tau / 9000, round = 3200, back = 1260 * pace, on = 2200 * pace;
        double k = Math.Floor(t / round), u = t - k * round, a;
        if (u < 2000) a = u * pace;
        else if (u < 2200) { var x = (u - 2000) / 200; a = (2000 + 200 * (x - x * x / 2)) * pace; }
        else if (u < 3000) a = 2100 * pace - back * Spring((u - 2200) / 800);
        else { var x = (u - 3000) / 200; a = 2100 * pace - back + 100 * x * x * pace; }
        return k * (on - back) + a;
    }

    private static double Spring(double x) => 1 - Math.Exp(-4.5 * x) * Math.Cos(3 * Math.PI * x) - x * Math.Exp(-4.5);

    /// <summary>The places a lens or a pointer goes to, one after the other.</summary>
    private static (double X, double Y, double Z) Spot(double k)
    {
        double around = k * 2.45 + Hash(k) * 1.5, off = (15 + 30 * Hash(k + 0.5)) * Rad;
        return (Math.Sin(off) * Math.Cos(around), Math.Sin(off) * Math.Sin(around), Math.Cos(off));
    }

    /// <summary>Searching: where the lens is. It glides to a place and looks there for a second.</summary>
    public static (double X, double Y, double Z) Lens(double t)
    {
        double k = Math.Floor(t / 1800), u = t / 1800 - k, e = u < 0.4 ? Ease(u / 0.4) : 1;
        var (a, b) = (Spot(k), Spot(k + 1));
        double x = a.X + (b.X - a.X) * e, y = a.Y + (b.Y - a.Y) * e, z = a.Z + (b.Z - a.Z) * e, n = Math.Sqrt(x * x + y * y + z * z);
        return (x / n, y / n, z / n);
    }

    /// <summary>Clicking: where the tip of the pointer is, where it clicked last, and how long ago that was.</summary>
    public static (double X, double Y, double ClickX, double ClickY, double Since) Tap(double t)
    {
        const double round = 1500;
        double k = Math.Floor(t / round), u = t / round - k, e = u < 0.35 ? Ease(u / 0.35) : 1;
        var (a, b) = (Tip(Spot(k + 57)), Tip(Spot(k + 58)));
        var click = u < 0.5 ? a : b;
        return (a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e, click.X, click.Y, (u < 0.5 ? u + 0.5 : u - 0.5) * round);
    }

    private static (double X, double Y) Tip((double X, double Y, double Z) p) => (-0.28 + 0.26 * p.X, 0.5 + 0.2 * p.Y);

    /// <summary>How far the pointer is pressed down, 0 to 1, this long after a click.</summary>
    public static double Press(double since) => since < 60 ? since / 60 : Square(Math.Max(0, 1 - (since - 60) / 240));

    /// <summary>Resting: how far the eye is open. 1.2 is all the way.</summary>
    public static double Lids(double t)
    {
        var u = t % 2600;
        return u < 120 ? 1.2 * (1 - Ease(u / 120)) : u < 180 ? 0 : u < 430 ? 1.2 * Ease((u - 180) / 250) : 1.2;
    }

    /// <summary>Open: how loud the orb takes the quiet to be. It comes and goes like a breath, and is never quite still.</summary>
    public static double Breath(double t) => 0.3 - 0.14 * Math.Cos(t / 2800 * Tau);

    /// <summary>Typing: how far dot k stands in its line, 0 to 1. The lines stand, let go of their dots, and are typed again a letter at a time.</summary>
    public static double Typed(int k, double t)
    {
        const double stand = 1500, let = 380, key = 74, round = stand + let + Crew * key + 260;
        var u = t % round;
        return u < stand ? 1 : u < stand + let ? 1 - Ease((u - stand) / let) : Ease((u - stand - let - k * key) / 240);
    }

    public static double Square(double x) => x * x;
}
