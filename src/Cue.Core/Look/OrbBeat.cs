namespace Cue.Core.Look;

/// <summary>
/// Turns the moments at which a thread wakes up for a frame into even steps. The screen shows a new picture at each refresh and at no
/// other time, but a thread wakes a millisecond early or late. If the orb turned by the time that went by for the thread, it would turn
/// a little unevenly on the screen. So each step is a whole number of refreshes, and what is left over counts for the next ones.
/// </summary>
/// <param name="refresh">Seconds from one refresh of the screen to the next.</param>
public sealed class OrbBeat(double refresh)
{
    private double owed;

    /// <summary>Seconds from one refresh to the next.</summary>
    public double Period { get; } = refresh is > 1.0 / 1000 and < 0.1 ? refresh : 1.0 / 60;

    /// <param name="seconds">Since the frame before.</param>
    /// <returns>Seconds that this frame goes on by.</returns>
    public double Step(double seconds)
    {
        if (!(seconds > 0)) return Period;
        // Nobody drew for a while: that is no error to make up for.
        if (seconds > 0.25) { owed = 0; return seconds; }
        owed += seconds;
        var step = Math.Max(1, Math.Round(owed / Period)) * Period;
        // A thread that woke too early more than once is not to stop the picture later.
        owed = Math.Clamp(owed - step, -Period, Period / 2);
        return step;
    }
}
