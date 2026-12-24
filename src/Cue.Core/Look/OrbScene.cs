// The looks are adapted from Thinking Orbs 0.1.2 by Yogesh (MIT, thinking-orbs-LICENSE.txt).
using static Cue.Core.Look.OrbShapes;
using static Cue.Core.Look.OrbTimes;

namespace Cue.Core.Look;

/// <summary>One dot while it is worked out. Lit says how much it stands out from the others, 0 to 1.</summary>
internal struct OrbMark { public double X, Y, R, A, Lit; }

/// <summary>What a look does with the ball. <see cref="Begin"/> works out once a frame what all dots share, <see cref="Place"/> the rest.</summary>
internal sealed class OrbScene
{
    /// <summary>The size of a dot, in units of a 60 unit orb.</summary>
    public static readonly double Unit = Math.Pow(60.0 / 64, 0.6) * 0.806;
    private const int Trail = 16;

    private OrbLook look;
    private double time, clock, yaw, loud;
    private double sinPitch, cosPitch, twist, cosRoll, sinRoll, lids;
    private (double X, double Y, double Z) lens;
    private (double X, double Y, double ClickX, double ClickY, double Since) tap;
    // Thinking: the dots the spark touched, the last one last, and how bright each dot of the ball glows from it.
    private readonly int[] walk = new int[Trail + 1];
    private readonly double[] glow = new double[OrbField.Count];
    private int walked;
    private double hops;

    /// <param name="next">The look.</param>
    /// <param name="since">How long it has been there, in ms.</param>
    /// <param name="now">The clock that all looks share.</param>
    /// <param name="turned">How far the ball has turned.</param>
    /// <param name="level">How loud it is, 0 to 1.</param>
    public void Begin(OrbLook next, double since, double now, double turned, double level)
    {
        (look, time, clock, yaw, loud) = (next, since, now, turned, level);
        double tip = 0;
        twist = 0;
        switch (look)
        {
            case OrbLook.Thinking: Spark(); break;
            case OrbLook.Searching: lens = Lens(time); break;
            case OrbLook.Clicking: tap = Tap(time + 1500 * 0.62); break;
            case OrbLook.Rest: lids = Lids(time + 700); break;
            case OrbLook.Open: loud = Breath(time); break;
            case OrbLook.Command:
                var swing = time / 5000 * Tau;
                twist = 0.5 * Math.Sin(time / 2600 * Tau);
                tip = 10 * Math.Sin(swing);
                var roll = 12 * Math.Sin(swing) * Rad;
                (sinRoll, cosRoll) = (Math.Sin(roll), Math.Cos(roll));
                break;
        }
        var pitch = (20 + tip) * Rad;
        (sinPitch, cosPitch) = (Math.Sin(pitch), Math.Cos(pitch));
    }

    /// <summary>The spark of thinking starts again, from the dot in front.</summary>
    public void Restart() => walked = 0;

    /// <summary>Thinking: a spark that hops to a neighbour every 220 ms; the last dots it touched still glow.</summary>
    private void Spark()
    {
        double beat = Math.Floor(time / 220), want = beat + 6, f = time / 220 - beat, sy = Math.Sin(yaw), cy = Math.Cos(yaw);
        double up = Math.Sin(20 * Rad), front = Math.Cos(20 * Rad);
        double Facing(int k) { var p = Ball[k]; return p.Y * up + (-p.X * sy + p.Z * cy) * front; }

        if (walked == 0)
        {
            var first = 0;
            for (var k = 1; k < Ball.Length; k++) if (Facing(k) > Facing(first)) first = k;
            (walk[0], walked, hops) = (first, 1, 0);
        }
        for (; hops < want; hops++)
        {
            var near = Near[walk[walked - 1]];
            var recent = walk.AsSpan(Math.Max(0, walked - 8), Math.Min(8, walked));
            var (best, score) = (near[0], double.NegativeInfinity);
            for (var j = 0; j < near.Length; j++)
            {
                // It stays in front, and does not go straight back.
                var v = Facing(near[j]) + 0.35 * Hash(hops * 31 + j);
                if (v > score && !recent.Contains(near[j])) (best, score) = (near[j], v);
            }
            walk[walked++] = best;
            if (walked > Trail) { walk.AsSpan(1).CopyTo(walk); walked--; }
        }
        Array.Clear(glow);
        for (var j = 4; j >= 0; j--) glow[walk[walked - 1 - j]] = j > 0 ? 1 - (j - 1 + f) / 5 : Ease(Math.Min(1, f * 2));
    }

    /// <summary>Place j of the ball in this look: where it is seen (in radii, y up), how large and how bright.</summary>
    public OrbMark Place(int j)
    {
        var (x, y, z) = look == OrbLook.Scene ? Arms[j] : Ball[j];
        double turn = yaw + (twist != 0 ? 1.4 * twist * y : 0), sy = Math.Sin(turn), cy = Math.Cos(turn), toUs = -x * sy + z * cy;
        double vx = x * cy + z * sy, vy = y * cosPitch - toUs * sinPitch, vz = y * sinPitch + toUs * cosPitch;
        var d = (vz + 1) / 2;                                        // 1 in front, 0 at the back
        double r = (0.5 + 1.4 * d) * Unit, a = Math.Max(0, (d - 0.3) / 0.7), lit = 0;
        switch (look)
        {
            case OrbLook.Thinking:
                lit = glow[j];
                a *= 0.5; r *= 1 + 0.8 * lit; a += (1 - a) * lit;
                break;

            case OrbLook.Searching:
            {
                var off = Math.Acos(Math.Min(1, vx * lens.X + vy * lens.Y + vz * lens.Z));
                var w = off < 0.6 ? Square(1 - Square(off / 0.6)) : 0;
                a *= 1 - 0.55 * (1 - w);
                vx *= 1 + 0.12 * w; vy *= 1 + 0.12 * w;
                vx += (vx - lens.X) * 0.35 * w; vy += (vy - lens.Y) * 0.35 * w;
                r *= 1 + 0.9 * w; a += (1 - a) * w; lit = w;
                break;
            }

            case OrbLook.Reading:                                    // a beam goes round a leaning axis and leaves a glow behind it
            {
                const double lr = 0.5, lc = 0.866;
                double across = vx * lc - vy * lr, toward = -sinPitch * (vx * lr + vy * lc) + cosPitch * vz;
                double q = Math.Atan2(across, toward) - ((time + 1050) / 2500 % 1 * Tau - Math.PI), ahead = ((q + Math.PI) % Tau + Tau) % Tau - Math.PI;
                var beam = ahead < 0 ? Math.Max(0, 1 + ahead / (Math.PI / 2)) : Math.Exp(-Square(ahead / 0.45));
                var w = beam * (0.25 + 0.75 * Clamp((d - 0.4) / 0.3));
                a *= 0.5; r *= 1 + 0.6 * w; a += (1 - a) * w; lit = d > 0.55 ? w : 0;
                break;
            }

            case OrbLook.Working:                                    // a ring of light runs down; what it passed is drawn in a little
            {
                double u = time % 1700, ring = 1.3 - 2.6 * Ease(u / 1200), q = vx * -0.15 + vy * 0.853 + vz * 0.5;
                var w = u < 1200 ? Math.Exp(-Square((q - ring) / 0.2)) : 0;
                var past = Clamp((q - ring) / 0.2) * (u < 1200 ? 1 : 1 - Math.Min(1, 1.6 * ((u - 1200) / 800)));
                r *= (1 + 0.6 * w) * (1 - 0.15 * past); a += (1 - a) * w;
                vx *= 1 - 0.08 * past; vy *= 1 - 0.08 * past; lit = d > 0.5 ? w : 0;
                break;
            }

            case OrbLook.Waiting:                                    // a comet goes round, from near one pole to near the other
            {
                const double pace = Tau / 2000, ahead = pace + Tau / 13000;
                double lat = Math.Asin(y), lon = Math.Atan2(z, x), t = time + 900, head = t * pace + yaw;
                var o = Math.Atan2(Math.Sin(lon - head), Math.Cos(lon - head));
                double at = 70 * Rad * (1 - 2 * (((t + o / ahead) % 6000 + 6000) % 6000) / 6000), al = o * Math.Cos(lat);
                var shine = Math.Min(1, 3 * Math.Sin(Math.PI * (t % 6000 / 6000)));
                var w = shine * Math.Pow(Math.Exp(-Square((lat - at) / 0.28)) * Math.Exp(-Square(al / (o > 0 ? 0.12 : 1))), 0.6);
                a = a * 0.5 + (1 - a * 0.5) * w * Clamp((d - 0.15) / 0.3); r *= 1 + 1.1 * w; lit = d > 0.5 ? w : 0;
                break;
            }

            case OrbLook.Clicking:                                   // the ball dims, and each click sends a ring over it
            {
                double run = Math.Min(1, tap.Since / 620), dx = vx - tap.ClickX - 0.1, dy = vy - tap.ClickY + 0.1;
                var w = Math.Exp(-Square((Math.Sqrt(dx * dx + dy * dy) - 1.7 * (1 - Square(1 - run))) / 0.2)) * Math.Pow(1 - run, 1.5);
                a *= 0.34; a += (1 - a) * 0.5 * w * Clamp(d * 2 - 0.6); r *= 0.92 + 0.35 * w;
                break;
            }

            case OrbLook.Typing: a *= 0.32; r *= 0.92; break;

            case OrbLook.Rest:
            {
                var edge = lids < 1.2 ? Math.Exp(-Square((Math.Abs(vy) - lids) / 0.06)) : 0;
                a *= Clamp((lids - Math.Abs(vy)) / 0.08); r *= 1 + 0.4 * edge; a += (1 - a) * edge * Clamp((d - 0.4) / 0.3);
                break;
            }

            case OrbLook.Listening or OrbLook.Open:                  // open: the same swell, slow and small, without a voice
            {
                double w = Math.Sin(Math.Sqrt(vx * vx + vy * vy) * 5.6 - clock / (look == OrbLook.Open ? 420 : 95)) * 0.5 + 0.5, k = 1 + loud * 0.17 * w;
                vx *= k; vy *= k; r *= 1 - loud * 0.2 + loud * 0.75 * w;
                a = Math.Min(1, a * (1 - loud * 0.25) + loud * 0.4 * w * (a > 0 ? 1 : 0));
                break;
            }

            case OrbLook.Command: (vx, vy) = (vx * cosRoll - vy * sinRoll, vx * sinRoll + vy * cosRoll); break;
        }
        return new() { X = vx, Y = vy, R = r, A = a, Lit = lit };
    }

    /// <summary>Where dot k of the crew stands when its shape is there.</summary>
    public (double X, double Y) Goal(int k, bool pressed)
    {
        if (look == OrbLook.Typing) return Lines[k];
        var small = pressed ? 1 - 0.14 * Press(tap.Since) : 1;
        return (tap.X + Arrow[k].X * small, tap.Y - Arrow[k].Y * small);
    }

    /// <summary>Takes dot k of the crew from its place on the ball to its place in the arrow or the lines.</summary>
    public void Join(int k, ref OrbMark m)
    {
        var e = look == OrbLook.Typing ? Typed(k, time) : 1;
        var (x, y) = Goal(k, pressed: true);
        m.X += (x - m.X) * e; m.Y += (y - m.Y) * e;
        m.R += (Unit * 1.62 - m.R) * e; m.A += (1 - m.A) * e; m.Lit = Math.Max(m.Lit, e);
    }
}
