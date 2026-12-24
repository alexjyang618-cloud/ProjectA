namespace Cue.Core.Look;

/// <summary>
/// How far something that hangs from the top edge of the screen is from its place: 0 is there, <see cref="Up"/> is out of sight.
/// It comes like something on a spring, a little too far and back, and goes with a small dip first. It can turn round at any
/// moment and keeps the speed it had. Seconds and units; the result does not depend on how long the frames are.
/// </summary>
/// <param name="up">Where it is out of sight, below 0.</param>
/// <param name="soft">The damping of the spring: 1 does not go too far, 0.66 goes 6 % too far.</param>
/// <param name="turn">Seconds until it is as far down as it gets.</param>
/// <param name="leave">Seconds to go.</param>
public sealed class Drop(double up, double soft, double turn, double leave)
{
    private readonly double swing = Math.PI / turn, fade = Math.PI / turn * soft / Math.Sqrt(1 - soft * soft);
    private double clock, wait, from, push;
    private bool moving;

    /// <summary>May change with the height of what hangs there.</summary>
    public double Up { get; set; } = up;
    public double Value { get; private set; } = up;
    /// <summary>Units a second, downwards.</summary>
    public double Speed { get; private set; }
    /// <summary>It is down, or on its way down.</summary>
    public bool Here { get; private set; }
    /// <summary>It is on its way, down or up.</summary>
    public bool Moving => moving;
    /// <summary>Nothing of it can be seen and it is not coming.</summary>
    public bool Away => !Here && !moving;

    /// <param name="after">Seconds to wait first. Not when it is on its way: then it turns round at once.</param>
    public void Come(double after = 0) { if (!Here) Start(true, moving ? 0 : after); }
    public void Go(double after = 0) { if (Here) Start(false, moving ? 0 : after); }

    private void Start(bool here, double after) => (Here, moving, clock, wait, from, push) = (here, true, 0, after, Value, Speed);

    /// <summary>There or away at once.</summary>
    public void Jump(bool here) => (Here, moving, Speed, Value) = (here, false, 0, here ? 0 : Up);

    /// <summary>One frame. True while it moves.</summary>
    public bool Step(double dt)
    {
        if (!moving) { if (!Here) Value = Up; return false; }
        if (!(dt > 0)) return true;
        clock += dt;
        var t = clock - wait;
        if (t <= 0) return true;
        if (Here) Fall(t); else Rise(t, dt);
        return true;
    }

    private void Fall(double t)
    {
        double sideways = (push + fade * from) / swing, left = Math.Exp(-fade * t), cos = Math.Cos(swing * t), sin = Math.Sin(swing * t);
        Value = left * (from * cos + sideways * sin);
        Speed = -fade * Value + left * swing * (sideways * cos - from * sin);
        if (t > turn && Math.Abs(Value) < 0.1 && Math.Abs(Speed) < 3) (Value, Speed, moving) = (0, 0, false);
    }

    private void Rise(double t, double dt)
    {
        if (t >= leave) { (Value, Speed, moving) = (Up, 0, false); return; }
        var now = from + (Up - from) * Curve(t / leave, 0.5, -0.22, 0.78, 0.5);
        (Speed, Value) = ((now - Value) / dt, now);
    }

    /// <summary>The curve of CSS's cubic-bezier(x1, y1, x2, y2) at x.</summary>
    internal static double Curve(double x, double x1, double y1, double x2, double y2)
    {
        static double At(double a, double b, double s) => ((1 - 3 * b + 3 * a) * s + (3 * b - 6 * a)) * s * s + 3 * a * s;
        double low = 0, high = 1, s = x;
        for (var i = 0; i < 40; i++)
        {
            var off = At(x1, x2, s) - x;
            if (Math.Abs(off) < 1e-7) break;
            if (off > 0) high = s; else low = s;
            s = (low + high) / 2;
        }
        return At(y1, y2, s);
    }
}
