namespace Cue.Core.Session;

/// <summary>One time that something rang.</summary>
/// <param name="Utc">When.</param>
/// <param name="Heard">Somebody answered it, or was told of it.</param>
public sealed record Rung(int N, TimerItem Item, DateTime Utc, bool Late, bool Heard = false)
{
    /// <summary>With <see cref="TimerItem.Runs"/>: why it was not done at its time.</summary>
    public WhyNot Not { get; init; }
}

/// <summary>
/// What rang, and what still does. It sounds every ten seconds for a minute, then once a minute, and after ten minutes it only stands on
/// the screen. What nobody answered is kept for half a day, also over a restart, for "what did I miss?".
/// </summary>
public sealed class Rings : IDisposable
{
    internal static readonly TimeSpan Often = TimeSpan.FromSeconds(10), OftenFor = TimeSpan.FromMinutes(1), Seldom = TimeSpan.FromMinutes(1), Longest = TimeSpan.FromMinutes(10);
    /// <summary>The owner was talking, or Cue: the sound comes a little later instead.</summary>
    internal static readonly TimeSpan Soon = TimeSpan.FromSeconds(4);
    internal static readonly TimeSpan Remembered = TimeSpan.FromHours(12);
    /// <summary>So long after it was answered, "five more minutes" still means it.</summary>
    internal static readonly TimeSpan JustNow = TimeSpan.FromMinutes(3);
    private const int Most = 20;

    private readonly object gate = new();
    private readonly IClock clock;
    private readonly TimeProvider time;
    private readonly string path;
    private readonly ITimer next;
    private Rung[] all;
    /// <summary>The numbers of those on the screen.</summary>
    private HashSet<int> up = [];
    private long since;
    /// <summary>Those that were taken from the screen last, and when.</summary>
    private (Rung[] Which, long At) ended = ([], 0);
    private bool loud, closed;
    private int count;

    /// <summary>What is on the screen changed, or fell silent. On any thread.</summary>
    public event Action? Changed;
    /// <summary>Time for a sound. On a worker thread.</summary>
    public event Action? Chime;

    internal Rings(DataFolders folders, IClock clock, TimeProvider time)
    {
        this.clock = clock; this.time = time;
        path = Path.Combine(folders.Roaming, "rings.json");
        // The numbers start again, so that a file somebody has edited cannot have two of one.
        all = [.. SmallFile.Read<Kept>(path).Where(k => k.Label is not null).TakeLast(Most).Select(k => new Rung(++count, new TimerItem(0, k.At, k.Label!, k.Reminder, k.Length, k.Every) { Runs = k.Not != WhyNot.None, Routine = k.Routine }, k.Utc.ToUniversalTime(), k.Late, k.Heard) { Not = k.Not })];
        next = time.CreateTimer(_ => Due(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    internal sealed record Kept(DateTime Utc, DateTime At, string? Label, bool Reminder, TimeSpan? Length, Repeat Every, bool Late, bool Heard)
    {
        public WhyNot Not { get; init; }
        public bool Routine { get; init; }
    }

    /// <summary>On the screen now, oldest first.</summary>
    public IReadOnlyList<Rung> Up { get { lock (gate) return [.. all.Where(r => up.Contains(r.N))]; } }
    /// <summary>What "five more minutes" means: what is on the screen, or was a moment ago.</summary>
    internal IReadOnlyList<Rung> Current { get { lock (gate) return up.Count > 0 ? Up : ended.Which.Length > 0 && time.GetElapsedTime(ended.At) < JustNow ? ended.Which : []; } }
    /// <summary>It rings again later, or was started anew: nothing is left to snooze.</summary>
    internal void Settled() { lock (gate) ended = ([], 0); }
    /// <summary>It still makes a sound, so "okay" is most likely said to it.</summary>
    public bool Loud { get { lock (gate) return loud; } }
    /// <summary>Those of the last twelve hours, oldest first.</summary>
    public IReadOnlyList<Rung> Lately { get { lock (gate) return [.. Fresh()]; } }
    public IReadOnlyList<Rung> Missed => [.. Lately.Where(r => !r.Heard)];

    private IEnumerable<Rung> Fresh() { var now = clock.UtcNow; return all.Where(r => now - r.Utc is var ago && ago < Remembered && ago > -Remembered); }

    /// <summary>It rings from now on.</summary>
    internal Rung Add(TimerItem item, bool late)
    {
        Rung rung;
        lock (gate)
        {
            // Yesterday's "stretch" that nobody answered need not stand beside today's.
            up.RemoveWhere(n => all.FirstOrDefault(r => r.N == n) is not { } r || r.Item.Every != Repeat.Once && r.Item.Id == item.Id);
            rung = new Rung(++count, item, clock.UtcNow, late);
            all = [.. Fresh().TakeLast(Most - 1), rung];
            up.Add(rung.N);
            since = time.GetTimestamp();
            loud = !closed;
            Save();
            if (!closed) next.Change(Often, Timeout.InfiniteTimeSpan);
        }
        Changed?.Invoke();
        return rung;
    }

    /// <summary>Something that should have been done by itself was not. It makes no sound and is not on the screen, but "what did I miss?" names it.</summary>
    internal void Missing(TimerItem item, WhyNot why)
    {
        lock (gate)
        {
            all = [.. Fresh().TakeLast(Most - 1), new Rung(++count, item, clock.UtcNow, false) { Not = why }];
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Takes these from the screen. The sound ends with the last one.</summary>
    /// <param name="heard">False: it only goes, and "what did I miss?" still names it.</param>
    internal void End(IEnumerable<Rung> which, bool heard = true)
    {
        lock (gate)
        {
            var gone = which.Select(r => r.N).ToHashSet();
            if (gone.Count == 0) return;
            ended = ([.. all.Where(r => gone.Contains(r.N) && up.Contains(r.N))], time.GetTimestamp());
            up.ExceptWith(gone);
            if (up.Count == 0) { loud = false; if (!closed) next.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); }
            if (heard) { all = [.. all.Select(r => gone.Contains(r.N) && !r.Heard ? r with { Heard = true } : r)]; Save(); }
        }
        Changed?.Invoke();
    }

    /// <summary>The sound could not be made now.</summary>
    internal void Again() { lock (gate) if (loud && !closed) next.Change(Soon, Timeout.InfiniteTimeSpan); }

    private void Due()
    {
        var sound = false;
        lock (gate)
        {
            if (closed || !loud) return;
            var gone = time.GetElapsedTime(since);
            if (gone >= Longest) loud = false;
            else { sound = true; next.Change(gone < OftenFor ? Often : Seldom, Timeout.InfiniteTimeSpan); }
        }
        try { if (sound) Chime?.Invoke(); else Changed?.Invoke(); }
        catch (Exception e) { Log.Error("rings", e); }
    }

    private void Save() => SmallFile.Write(path, [.. all.Select(r => new Kept(DateTime.SpecifyKind(r.Utc, DateTimeKind.Utc), r.Item.At, r.Item.Label, r.Item.Reminder, r.Item.Length, r.Item.Every, r.Late, r.Heard) { Not = r.Not, Routine = r.Item.Routine })]);

    public void Dispose() { lock (gate) { closed = true; loud = false; next.Dispose(); } }
}
