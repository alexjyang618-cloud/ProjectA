namespace Cue.Core.Session;

/// <param name="Length">The time it was set for; null for a reminder at a clock time.</param>
public sealed record TimerItem(int Id, DateTime At, string Label, bool Reminder, TimeSpan? Length, Repeat Every = Repeat.Once)
{
    /// <summary>"timer", "reminder" or "alarm", as the owner calls it.</summary>
    public string Kind => !Reminder ? "timer" : Label == "Alarm" ? "alarm" : "reminder";
}

/// <summary>
/// Timers and reminders. They are kept in timers.json, so they survive a restart; one that was due while Cue was closed or the
/// PC slept rings as soon as it can, marked late.
/// </summary>
public sealed class Timers : IDisposable
{
    public const int Most = 50;
    /// <summary>A sleeping PC and a changed clock both move the due time, so the clock is looked at again at least this often.</summary>
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LateAfter = TimeSpan.FromSeconds(60);

    private readonly string path;
    private readonly IClock clock;
    private readonly TimeProvider time;
    private readonly object gate = new();
    private readonly ITimer alarm;
    private TimerItem[] all;
    private bool started, closed;

    /// <summary>Raised on a worker thread, once per timer. True: it is late.</summary>
    public event Action<TimerItem, bool>? Rang;
    public event Action? Changed;

    public Timers(DataFolders folders, IClock clock) : this(folders, clock, TimeProvider.System) { }

    internal Timers(DataFolders folders, IClock clock, TimeProvider time)
    {
        this.clock = clock; this.time = time;
        path = Path.Combine(folders.Roaming, "timers.json");
        all = [.. SmallFile.Read<TimerItem>(path).Where(t => t.Label is not null).OrderBy(t => t.At).Take(Most)];
        alarm = time.CreateTimer(_ => Check(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Soonest first.</summary>
    public IReadOnlyList<TimerItem> All => Volatile.Read(ref all);

    /// <summary>Starts ringing, after a moment so that the first late one finds the screen ready.</summary>
    public void Start(TimeSpan after)
    {
        lock (gate) { if (started || closed) return; started = true; alarm.Change(after, Timeout.InfiniteTimeSpan); }
    }

    /// <summary>Null when there are already too many.</summary>
    public TimerItem? Add(DateTime at, string label, bool reminder, TimeSpan? length = null, Repeat every = Repeat.Once)
    {
        TimerItem item;
        lock (gate)
        {
            if (all.Length >= Most) return null;
            item = new TimerItem(all.Select(t => t.Id).DefaultIfEmpty(0).Max() + 1, at, Words.Cut(label.Trim(), 120), reminder, length, every);
            all = [.. all.Append(item).OrderBy(t => t.At)];
            SmallFile.Write(path, all);
            Arm();
        }
        Changed?.Invoke();
        return item;
    }

    public bool Cancel(int id)
    {
        lock (gate)
        {
            if (all.All(t => t.Id != id)) return false;
            all = [.. all.Where(t => t.Id != id)];
            SmallFile.Write(path, all);
            Arm();
        }
        Changed?.Invoke();
        return true;
    }

    public void Dispose() { lock (gate) { closed = true; alarm.Dispose(); } }

    /// <summary>The first time after 'now'. "Every month" on the 31st means the last day of a shorter month.</summary>
    internal static DateTime Next(DateTime at, Repeat every, DateTime now)
    {
        var next = at;
        for (var n = 1; next <= now || every == Repeat.Weekdays && next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday; n++)
            next = every switch { Repeat.Weekly => at.AddDays(7 * n), Repeat.Monthly => at.AddMonths(n), _ => at.AddDays(n) };
        return next;
    }

    private void Arm()
    {
        if (!started || closed) return;
        if (all.Length == 0) { alarm.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); return; }
        var wait = all[0].At - clock.Now;
        alarm.Change(wait < TimeSpan.Zero ? TimeSpan.Zero : wait > Look ? Look : wait + TimeSpan.FromMilliseconds(5), Timeout.InfiniteTimeSpan);
    }

    private void Check()
    {
        try
        {
            TimerItem[] due;
            var now = clock.Now;
            lock (gate)
            {
                if (closed) return;
                due = [.. all.Where(t => t.At <= now)];
                if (due.Length > 0)
                {
                    // One that comes back was perhaps missed more than once while the PC slept. It rings once and goes on from now.
                    var again = due.Where(t => t.Every != Repeat.Once).Select(t => t with { At = Next(t.At, t.Every, now) });
                    all = [.. all.Where(t => t.At > now).Concat(again).OrderBy(t => t.At)];
                    SmallFile.Write(path, all);
                }
                Arm();
            }
            foreach (var t in due) Rang?.Invoke(t, now - t.At > LateAfter);
            if (due.Length > 0) Changed?.Invoke();
        }
        catch (Exception e) { Log.Error("timers", e); }
    }
}
