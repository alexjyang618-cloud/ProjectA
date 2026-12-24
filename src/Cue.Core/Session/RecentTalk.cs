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
    /// <summary>This long, words in the window of a job are likely to be about it.</summary>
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

    /// <summary>Cue's last answer was a question, so the next words may be the answer to it.</summary>
    public bool JustAsked => All.LastOrDefault() is { } last && clock.Now - last.At < TimeSpan.FromMinutes(3) && last.Answer.Contains('?', StringComparison.Ordinal);

    /// <param name="answer">What was said or written, whole: for "copy that". Only the newest is kept.</param>
    public Exchange Add(string request, string outcome, string app, string title, string answer = "")
    {
        lock (gate)
        {
            Fade();
            var e = new Exchange(++count, clock.Now, Words.Cut(request, 300), Words.Cut(outcome, 300), app, Words.Cut(title, 100)) { Answer = answer };
            all = [.. all.TakeLast(Most - 1).Select(x => x.Answer.Length > 0 ? x with { Answer = "" } : x), e];
            return e;
        }
    }

    // ---- jobs ----

    /// <summary>A job is over. Only what Claude worked on counts as one: "volume 30" must not push a long list out.</summary>
    /// <param name="instead">The job it went on from, which it holds whole.</param>
    public void Keep(Work work, int? instead = null)
    {
        lock (gate) { Fade(); works = [.. works.Where(w => w.Id != instead).TakeLast(MostWorks - 1), work]; }
    }

    /// <summary>What "keep going" goes on with.</summary>
    public Work? Unfinished() => Jobs().LastOrDefault(w => w.Unfinished);

    /// <summary>The newest job.</summary>
    public Work? Last() => Jobs().LastOrDefault();

    /// <summary>
    /// The jobs these words may go on from: none for most requests, and those then cost what they always did. Otherwise the newest one, and the
    /// newest with much in it when that is another, because a question about the weather may have come between.
    /// </summary>
    public IReadOnlyList<Work> For(string words, ScreenState screen)
    {
        var jobs = Jobs();
        if (jobs is not [.., var newest]) return [];
        var here = clock.Now - newest.At < Near && newest.Places.Any(p => At(p, screen));
        if (!here && !JustAsked && !FollowUp.Matches(words)) return [];
        var big = jobs.LastOrDefault(w => w.Big);
        return big is null || big.Id == newest.Id ? [newest] : [big, newest];
    }

    /// <summary>A browser is one window for everything, so there the site has to be the same as well.</summary>
    private static bool At((string App, string Title, string Url, long Handle) place, ScreenState screen) =>
        place.Handle != 0 && place.Handle == screen.Handle && Words.Host(place.Url) == Words.Host(screen.Url ?? "");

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

    public void Clear() { lock (gate) { all = []; works = []; Volatile.Write(ref era, era + 1); } }
}
