namespace Cue.Core.Session;

/// <summary>
/// The last few requests and what came of them, for follow-ups such as "no, the other one", and more about the last three jobs, for
/// "add one more". In memory only, and for an hour.
/// </summary>
public sealed class RecentTalk(IClock clock)
{
    public const int Most = 8, MostWorks = 3;
    /// <summary>After this long nobody means the last request by "that one", and it would only cost tokens.</summary>
    internal static readonly TimeSpan Fresh = TimeSpan.FromMinutes(60);
    /// <summary>This long after much work, or after work that stopped, whatever is said may be about it: "Eastgate is missing", "why did it stop".</summary>
    private static readonly TimeSpan Near = TimeSpan.FromMinutes(10);

    private readonly object gate = new();
    private Exchange[] all = [];
    private Work[] works = [];
    private int count, era;

    public IReadOnlyList<Exchange> All => Volatile.Read(ref all);

    /// <summary>Oldest first, without those too old to matter.</summary>
    public IReadOnlyList<Exchange> Now()
    {
        var now = clock.Now;
        return [.. All.Where(e => now - e.At < Fresh)];
    }

    /// <summary>Cue's last answer ended with a question, so the next words may be the answer to it.</summary>
    public bool JustAsked => All.LastOrDefault() is { } last && clock.Now - last.At < TimeSpan.FromMinutes(3) && last.Answer.TrimEnd(' ', '\n', '\r', '*', '_', '"', '”', ')').EndsWith('?');

    /// <summary>Whether the newest request showed the owner the way. A plain command such as "volume 30" in between is no end of that.</summary>
    public Way Way => Now().LastOrDefault()?.Way ?? Way.None;

    /// <param name="answer">What was said or written, whole: for "copy that". Only the newest is kept.</param>
    public Exchange Add(string request, string outcome, string app, string title, string answer = "", Way way = Way.None)
    {
        lock (gate)
        {
            Fade();
            var e = new Exchange(++count, clock.Now, Words.Cut(request, 300), Words.Cut(outcome, 300), app, Words.Cut(title, 100)) { Answer = answer, Way = way };
            all = [.. all.TakeLast(Most - 1).Select(x => x.Answer.Length > 0 ? x with { Answer = "" } : x), e];
            return e;
        }
    }

    // ---- jobs ----

    /// <summary>A job is over. Only what Claude worked on counts as one: "volume 30" must not push a long list out.</summary>
    /// <param name="instead">The job it went on from, which it holds whole.</param>
    public void Keep(Work work, int? instead = null)
    {
        lock (gate)
        {
            Fade();
            // Whoever went on from the first half goes on from the whole job now.
            List<Work> left = [.. works.Where(w => w.Id != instead).Select(w => instead is { } old && w.After.Contains(old) ? w with { After = [.. w.After.Select(i => i == old ? work.Id : i)] } : w)];
            // Three small questions must not push out a list that is half done.
            while (left.Count >= MostWorks) left.Remove(left.FirstOrDefault(w => !w.Unfinished && !w.Big) ?? left[0]);
            works = [.. left, work];
        }
    }

    /// <summary>Those of these jobs that are still known, oldest first.</summary>
    public IReadOnlyList<Work> Of(IReadOnlyList<int> ids) => [.. Jobs().Where(w => ids.Contains(w.Id))];

    /// <summary>What "keep going" goes on with.</summary>
    public Work? Unfinished() => Jobs().LastOrDefault(w => w.Unfinished);

    /// <summary>The newest job.</summary>
    public Work? Last() => Jobs().LastOrDefault();

    /// <summary>
    /// The jobs these words may go on from, oldest first. Words that sound like it get the newest one, and the newest with much in it when that is
    /// another, because a question about the weather may have come between. For ten minutes after much work, or after work that
    /// stopped, any words get that job. Everything else gets none, and costs what it always did.
    /// </summary>
    public IReadOnlyList<Work> For(string words)
    {
        var jobs = Jobs();
        if (jobs.Length == 0) return [];
        var meant = JustAsked || FollowUp.Matches(words);
        var heavy = jobs.LastOrDefault(w => w.Big || w.Unfinished);
        var soon = heavy is not null && clock.Now - heavy.At < Near;
        var big = meant || soon ? jobs.LastOrDefault(w => w.Big) : null;
        return [.. jobs.Where(w => w.Id == big?.Id || soon && w.Id == heavy!.Id || meant && w.Id == jobs[^1].Id)];
    }

    private Work[] Jobs() { var now = clock.Now; return [.. Volatile.Read(ref works).Where(w => now - w.At < Fresh)]; }

    // ---- forgetting ----

    /// <summary>Changes with <see cref="Clear"/>, so that what began before it is not written down after it.</summary>
    internal int Era => Volatile.Read(ref era);

    /// <summary>Does it unless the owner has said "forget what you did" since then.</summary>
    internal void Since(int then, Action add) { lock (gate) if (era == then) add(); }

    /// <summary>Lets go of what is older than an hour.</summary>
    /// <returns>In how long the next one is that old, or null when nothing is left.</returns>
    public TimeSpan? Fade()
    {
        lock (gate)
        {
            all = [.. Now()]; works = Jobs();
            DateTime? first = all.Select(e => e.At).Concat(works.Select(w => w.At)).Order().Select(at => (DateTime?)at).FirstOrDefault();
            return first is { } at ? at + Fresh - clock.Now : null;
        }
    }

    public void Clear() { lock (gate) { all = []; works = []; Volatile.Write(ref era, era + 1); } Cleared?.Invoke(); }
    /// <summary>What else remembers something forgets it too.</summary>
    internal event Action? Cleared;
}
