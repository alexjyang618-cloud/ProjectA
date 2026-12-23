namespace Cue.App.Ui;

/// <summary>
/// A value that follows its target like a critically damped spring: no overshoot, and a new target in the middle of a move
/// keeps the speed it had. Used for everything that changes size or place.
/// </summary>
internal struct Glide(double value, double time)
{
    private double speed;
    public double Value = value;
    public double Target = value;
    /// <summary>Roughly the seconds it lags behind; it is settled after about three times this.</summary>
    public double Time = time;

    public readonly bool Moving => Value != Target;

    public void Jump(double to) { Value = Target = to; speed = 0; }

    /// <summary>One frame. True while it still moves.</summary>
    public bool Step(double dt, double settled = 0.25)
    {
        if (Value == Target) return false;
        var omega = 2 / Math.Max(0.001, Time);
        var x = omega * dt;
        var fade = 1 / (1 + x + 0.48 * x * x + 0.235 * x * x * x);
        var off = Value - Target;
        var push = (speed + omega * off) * dt;
        speed = (speed - omega * push) * fade;
        Value = Target + (off + push) * fade;
        if (Math.Abs(Value - Target) < settled && Math.Abs(speed) < settled * 20) { Value = Target; speed = 0; }
        return true;
    }
}

internal static class Ease
{
    public static double Clamp(double t) => t < 0 ? 0 : t > 1 ? 1 : t;
    public static double InOut(double t) { t = Clamp(t); return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2; }
    public static double Out(double t) { t = 1 - Clamp(t); return 1 - t * t * t; }
    /// <summary>0 at or below a, 1 at or above b, smooth between.</summary>
    public static double Between(double a, double b, double x) { var t = Clamp((x - a) / (b - a)); return t * t * (3 - 2 * t); }
}
