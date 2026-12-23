namespace Cue.Core.Session;

/// <summary>The last few requests and what came of them, for follow-ups such as "no, the other one". In memory only.</summary>
public sealed class RecentTalk(IClock clock)
{
    public const int Most = 8;
    /// <summary>After this long nobody means the last request by "that one", and it would only cost tokens.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(60);

    private readonly object gate = new();
    private Exchange[] all = [];
    private int count;

    public IReadOnlyList<Exchange> All => Volatile.Read(ref all);

    /// <summary>Oldest first, without those too old to matter.</summary>
    public IReadOnlyList<Exchange> Now()
    {
        var now = clock.Now;
        return [.. All.Where(e => now - e.At < Fresh)];
    }

    public Exchange Add(string request, string outcome, string app, string title)
    {
        lock (gate)
        {
            var e = new Exchange(++count, clock.Now, Words.Cut(request, 300), Words.Cut(outcome, 300), app, Words.Cut(title, 100));
            all = [.. all.TakeLast(Most - 1), e];
            return e;
        }
    }

    public void Clear() { lock (gate) all = []; }
}
