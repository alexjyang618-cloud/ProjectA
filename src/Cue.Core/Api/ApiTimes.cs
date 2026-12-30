using System.Diagnostics;
using Cue.Core.Claude;

namespace Cue.Core.Api;

/// <summary>The numbers of the brain, so tests can change them.</summary>
internal sealed record ApiTimes
{
    public Func<Tier, bool, TurnLimits> Limits { get; init; } = TurnLimits.For;
    /// <summary>The waits before another try when the API is overloaded. Together about as long as Claude Code is given.</summary>
    public IReadOnlyList<TimeSpan> Waits { get; init; } = [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];
    /// <summary>A pause that the API asks for and that is no longer than this is simply taken.</summary>
    public TimeSpan ShortPause { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>The line stays open for some minutes; it is not tried again when it was used so shortly ago.</summary>
    public TimeSpan WarmFor { get; init; } = TimeSpan.FromSeconds(90);
    /// <summary>The free call that opens the line and shows whether the key works.</summary>
    public TimeSpan Check { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Without a connection: how often it is looked at again.</summary>
    public TimeSpan Look { get; init; } = TimeSpan.FromSeconds(30);

    public ApiPatience Patience() => new(this);
}

/// <summary>Whether one more try makes sense, and after how long. One for each turn. Only asked while Claude has not said a line.</summary>
internal sealed class ApiPatience(ApiTimes times)
{
    private readonly long began = Stopwatch.GetTimestamp();
    private int busy;
    private bool again, paused;

    public TimeSpan? Next(Failure why, TimeSpan? retryAfter)
    {
        // The tries themselves take time as well: nobody waits half a minute for a server that says "overloaded" slowly.
        if (why == Failure.Busy && busy < times.Waits.Count && Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(4)) return times.Waits[busy++];
        if (why.Again && !again) { again = true; return TimeSpan.Zero; }
        if (why.State == BrainState.LimitReached && !paused && retryAfter is { } wait && wait <= times.ShortPause) { paused = true; return wait > TimeSpan.Zero ? wait : TimeSpan.Zero; }
        return null;
    }
}
