using Cue.Core.Session;

namespace Cue.Core.Claude;

/// <summary>What is kept between two starts. Told: the version the owner was told about.</summary>
internal sealed record Checked(string Passed = "", string Told = "");

/// <summary>
/// Claude Code updates itself. This has the self-test run once for each version, in a quiet moment, and remembers which one passed.
/// It decides when; <see cref="SelfTest"/> knows what to look at.
/// </summary>
/// <param name="test">Runs the test on a process of its own. Gives the version that process had, and what came out.</param>
/// <param name="changed">The verdict on this version is another than before.</param>
/// <param name="tell">Gets the words for the owner, once for each version.</param>
internal sealed class VersionWatch(string file, TimeSpan again, Func<CancellationToken, Task<(string? Version, Verdict Verdict)>> test, Action changed, Action<string> tell) : IDisposable
{
    /// <summary>Far more than two turns need. A test that hangs must not hold its process for ever.</summary>
    private static readonly TimeSpan Most = TimeSpan.FromMinutes(3), LongestWait = TimeSpan.FromHours(4);

    private readonly Lock gate = new();
    /// <summary>Tried since this start, well or not: a version that failed gets its next chance at the next start.</summary>
    private readonly HashSet<string> judged = [];
    /// <summary>Only the one test that runs touches it.</summary>
    private Checked? book;
    private CancellationTokenSource? running;
    private TimeSpan wait = again;
    private long notBefore = long.MinValue;
    private volatile string? doubt;
    private bool madeWay, disposed;

    /// <summary>What is wrong with the version in use, for the owner, or null.</summary>
    public string? Doubt => doubt;

    /// <summary>Nobody needs Claude now. Starts the test when this version has not passed one yet. Never waits for it.</summary>
    public void Quiet(string version)
    {
        lock (gate)
        {
            if (disposed || running is not null || judged.Contains(version) || Environment.TickCount64 < notBefore) return;
            running = new(Most);
            madeWay = false;
            _ = Task.Run(() => RunAsync(version, running));
        }
    }

    /// <summary>The owner wants something: the test makes way and comes back at the next quiet moment.</summary>
    public void MakeWay() { lock (gate) { madeWay = true; running?.Cancel(); } }

    private async Task RunAsync(string asked, CancellationTokenSource stop)
    {
        // The disk is never touched inside the lock: the owner's request passes through it.
        book ??= SmallFile.Read<Checked>(file).LastOrDefault() ?? new();
        if (book.Passed == asked)
        {
            lock (gate) { judged.Add(asked); running = null; }
            stop.Dispose();
            return;
        }
        (string? Version, Verdict Verdict) got = (null, new(null, "error"));
        try { got = await test(stop.Token).ConfigureAwait(false); }
        catch (Exception e) { Log.Error("claude self-test", e); }
        var version = got.Version ?? asked;
        string? news = null;
        lock (gate)
        {
            running = null;
            stop.Dispose();
            if (disposed) return;
            if (got.Verdict.Passed is not { } passed)
            {
                // Offline, signed out or at the limit: seldom over in a moment. Only when the owner came, the next quiet moment will do.
                if (!madeWay) { notBefore = Environment.TickCount64 + (long)wait.TotalMilliseconds; wait = wait * 2 < LongestWait ? wait * 2 : LongestWait; }
                Log.Info("claude", $"self-test of {version} did not run: {got.Verdict.What}");
                return;
            }
            Log.Info("claude", passed ? $"self-test of {version} passed" : $"self-test of {version} failed: {got.Verdict.What}");
            // Both: a process that was loaded before an update still gives the old version, and would ask for a test for ever.
            judged.Add(asked);
            judged.Add(version);
            doubt = passed ? null : Words(book.Passed.Length > 0);
            if (!passed && book.Told != version) news = doubt;
            book = passed ? book with { Passed = version } : book with { Told = version };
        }
        SmallFile.Write(file, [book]);
        changed();
        if (news is not null) tell(news);
    }

    internal static string Words(bool updated) =>
        (updated ? "Claude Code was updated and answers differently than Cue expects." : "This version of Claude Code answers differently than Cue expects.") + " Cue may make mistakes until it is updated too.";

    public void Dispose() { lock (gate) { disposed = true; running?.Cancel(); } }
}
