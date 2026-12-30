using System.Collections.Concurrent;

namespace Cue.Core.Sight;

/// <summary>
/// Which windows are read with one question, and which are too big or too busy for it. One slow answer says little: a page was loading, or the
/// PC was busy. So the question is tried again behind a read that is finished, where nobody waits for it, and the window goes back to it as
/// soon as the answer is quick. A window that stays slow is tried less and less often, because each try keeps its app busy. Safe from any thread.
/// </summary>
public sealed class Pace
{
    /// <summary>After this time without a try the question is asked in a read again, as in any other window.</summary>
    public const int ForgetMs = 60_000;
    private const int FirstMs = 2500, LongestMs = 40_000, MostWindows = 200;

    /// <param name="Times">How often in a row it was slow.</param>
    /// <param name="Until">Until then it is not asked in a read.</param>
    /// <param name="Next">Not tried before.</param>
    private sealed record Mark(int Times, long Until, long Next, long Last);
    private readonly ConcurrentDictionary<long, Mark> marks = new();

    /// <summary>The read may begin with the one question.</summary>
    public bool Asks(long window, long now) => !marks.TryGetValue(window, out var m) || now >= m.Until;

    /// <summary>The answer did not come in time.</summary>
    public void Slow(long window, long now)
    {
        if (marks.Count > MostWindows) marks.Clear();
        marks.AddOrUpdate(window, _ => After(1, now), (_, m) => After(now - m.Last > ForgetMs ? 1 : m.Times + 1, now));
    }

    /// <summary>A read of this window is finished, and now is the time to try the question again. True once for each try.</summary>
    public bool Due(long window, long now) =>
        marks.TryGetValue(window, out var m) && now < m.Until && now >= m.Next && marks.TryUpdate(window, m with { Next = now + ForgetMs }, m);

    /// <summary>The try did not come about, because the window is being read again. The end of that read is the next chance.</summary>
    public void Postpone(long window, long now) { if (marks.TryGetValue(window, out var m)) marks.TryUpdate(window, m with { Next = now }, m); }

    /// <summary>The try was answered in good time. How often it was slow is remembered, so that one that is quick only in between is not believed for ever.</summary>
    public void Quick(long window, long now) { if (marks.TryGetValue(window, out var m)) marks.TryUpdate(window, m with { Until = now, Next = now }, m); }

    /// <summary>Something else is in the window now.</summary>
    public void Forget(long window) => marks.TryRemove(window, out _);

    // The first try comes at once: mostly it was a moment. The last ones come before the time to forget, so that a window that is always slow costs no read.
    private static Mark After(int times, long now) => new(times, now + ForgetMs, now + (times == 1 ? 0 : Math.Min(LongestMs, FirstMs << Math.Min(times - 2, 8))), now);
}
