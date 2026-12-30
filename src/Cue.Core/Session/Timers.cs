using System.Globalization;

namespace Cue.Core.Session;

/// <param name="At">When it rings, on the clock on the wall here.</param>
/// <param name="Length">The time it was set for; null for a reminder at a clock time.</param>
public sealed record TimerItem(int Id, DateTime At, string Label, bool Reminder, TimeSpan? Length, Repeat Every = Repeat.Once)
{
    /// <summary>The moment itself, in UTC, for what rings after so long: neither summer time nor a journey changes how long ten minutes are. Null: at a time on the clock.</summary>
    public DateTime? Due { get; init; }
    /// <summary>What was left when it was paused. Null: it runs.</summary>
    public TimeSpan? Left { get; init; }
    /// <summary>Every month: the day the owner asked for, which a short month does not have.</summary>
    public int? Day { get; init; }
    /// <summary>What it was set for before more was added: the owner may still call it the ten minute timer.</summary>
    public TimeSpan? Was { get; init; }
    /// <summary>It does not ring: at that time Cue does what <see cref="Label"/> says (<see cref="Schedules"/>).</summary>
    public bool Runs { get; init; }
    /// <summary>With <see cref="Runs"/>: the label is the name of a routine, and else a plain command.</summary>
    public bool Routine { get; init; }
    /// <summary>With <see cref="Runs"/>: the one day on which it is left out.</summary>
    public DateTime? Skip { get; init; }

    /// <summary>"timer", "reminder" or "alarm", as the owner calls it.</summary>
    public string Kind => Runs ? "schedule" : !Reminder ? "timer" : Label == "Alarm" ? "alarm" : "reminder";
    public bool Paused => Left is not null;
}

/// <summary>
/// Timers and reminders. They are kept in timers.json, so they survive a restart; one that was due while Cue was closed or the
/// PC slept rings as soon as it can, marked late. A timer counts the time that goes by; a reminder waits for a time on the clock.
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
    private readonly bool borrowed;
    private int ids;

    /// <summary>Raised on a worker thread, once per timer. True: it is late.</summary>
    public event Action<TimerItem, bool>? Rang;
    public event Action? Changed;

    public Timers(DataFolders folders, IClock clock) : this(folders, clock, TimeProvider.System) { }

    /// <param name="shared">The rings of other timers, which take in what these missed. Null: rings of their own.</param>
    internal Timers(DataFolders folders, IClock clock, TimeProvider time, string file = "timers.json", Rings? shared = null)
    {
        this.clock = clock; this.time = time;
        path = Path.Combine(folders.Roaming, file);
        all = [.. Sorted(SmallFile.Read<Kept>(path).Select(Read).OfType<TimerItem>()).Take(Most)];
        ids = all.Select(t => t.Id).DefaultIfEmpty(0).Max();
        alarm = time.CreateTimer(_ => Check(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Rings = shared ?? new Rings(folders, clock, time);
        borrowed = shared is not null;
        Desk = new TimerDesk(this, clock);
    }

    /// <summary>What has rung, and what still does.</summary>
    public Rings Rings { get; }
    /// <summary>What the owner says about timers, and the answer.</summary>
    internal TimerDesk Desk { get; }

    /// <summary>The one that was set, changed or rang last, when, and whether it rang: "that timer" means it.</summary>
    internal (int Id, DateTime At, bool Rang)? Touched { get { lock (gate) return touched; } }
    private (int Id, DateTime At, bool Rang)? touched;

    /// <summary>Soonest first, those that are paused last.</summary>
    public IReadOnlyList<TimerItem> All => Volatile.Read(ref all);

    /// <summary>Starts ringing, after a moment so that the first late one finds the screen ready.</summary>
    public void Start(TimeSpan after)
    {
        lock (gate) { if (started || closed) return; started = true; alarm.Change(after, Timeout.InfiniteTimeSpan); }
    }

    /// <summary>Null when there are already too many.</summary>
    /// <param name="after">In so long, whatever 'at' says. A timer always counts like that.</param>
    /// <param name="day">Every month: the day that was asked for, when 'at' lies in a month that is too short for it.</param>
    /// <param name="routine">It runs instead of ringing: the label is a routine (true) or a plain command (false). Null: it rings.</param>
    public TimerItem? Add(DateTime at, string label, bool reminder, TimeSpan? length = null, Repeat every = Repeat.Once, TimeSpan? after = null, int? day = null, bool? routine = null)
    {
        TimerItem item;
        lock (gate)
        {
            if (all.Length >= Most) return null;
            DateTime? due = after is { } wait ? clock.UtcNow + wait : reminder ? null : clock.UtcNow + (at - clock.Now);
            item = new TimerItem(++ids, due is { } utc ? clock.Local(utc) : at, Words.Cut(label.Trim(), 120), reminder, length, every) { Due = due, Day = every == Repeat.Monthly ? day ?? at.Day : null, Runs = routine is not null, Routine = routine == true };
            touched = (item.Id, clock.Now, false);
            Keep(all.Append(item));
        }
        Changed?.Invoke();
        return item;
    }

    /// <summary>Changes one that is still there. Null: it is gone, or 'how' does not want to.</summary>
    internal TimerItem? Change(int id, Func<TimerItem, TimerItem?> how)
    {
        TimerItem? made;
        lock (gate)
        {
            if (all.FirstOrDefault(t => t.Id == id) is not { } old || how(old) is not { } now) return null;
            made = now.Due is { } utc ? now with { At = clock.Local(utc) } : now;
            touched = (id, clock.Now, false);
            Keep(all.Select(t => t.Id == id ? made : t));
        }
        Changed?.Invoke();
        return made;
    }

    /// <summary>How long until it rings. What is paused stands still.</summary>
    public TimeSpan LeftOf(TimerItem t) => t.Left ?? Moment(t) - clock.UtcNow;

    private DateTime Moment(TimerItem t) => t.Due ?? clock.Utc(t.At);
    private IEnumerable<TimerItem> Sorted(IEnumerable<TimerItem> items) => items.OrderBy(t => t.Paused).ThenBy(Moment);

    /// <summary>Only inside the gate.</summary>
    private void Keep(IEnumerable<TimerItem> items)
    {
        all = [.. Sorted(items)];
        Kept[] mine = [.. all.Select(Write)];
        if (SmallFile.Write(path, mine, out var whole) && whole is not null)
        {
            // The file could not be read at the start. What it holds besides counts too, with numbers that nothing here has yet.
            TimerItem[] more = [.. whole.Except(mine).Select(Read).OfType<TimerItem>().Select(t => t with { Id = ++ids })];
            all = [.. Sorted(all.Concat(more))];
            SmallFile.Write(path, [.. all.Select(Write)]);
        }
        Arm();
    }

    public bool Cancel(int id)
    {
        lock (gate)
        {
            if (all.All(t => t.Id != id)) return false;
            Keep(all.Where(t => t.Id != id));
        }
        Changed?.Invoke();
        return true;
    }

    public void Dispose() { lock (gate) { closed = true; alarm.Dispose(); } if (!borrowed) Rings.Dispose(); }

    /// <summary>The first time after 'now'. "Every month" on the 31st means the last day of a shorter month, and the 31st again after it.</summary>
    /// <param name="day">Every month: the day that was asked for. 'at' may lie in a short month.</param>
    internal static DateTime Next(DateTime at, Repeat every, DateTime now, int? day = null)
    {
        var next = at;
        for (var n = 1; next <= now || every == Repeat.Weekdays && next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday; n++)
            next = every switch { Repeat.Weekly => at.AddDays(7 * n), Repeat.Monthly => Month(at, n, day ?? at.Day), _ => at.AddDays(n) };
        return next;
    }

    private static DateTime Month(DateTime at, int n, int day)
    {
        var first = at.AddDays(1 - at.Day).AddMonths(n);
        return first.AddDays(Math.Clamp(day, 1, DateTime.DaysInMonth(first.Year, first.Month)) - 1);
    }

    private void Arm()
    {
        if (!started || closed) return;
        // A file that could not be read is tried again.
        if (all.Length == 0 || all[0].Paused) { alarm.Change(SmallFile.Unread(path) ? Look : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); return; }
        var wait = LeftOf(all[0]);
        alarm.Change(wait < TimeSpan.Zero ? TimeSpan.Zero : wait > Look ? Look : wait + TimeSpan.FromMilliseconds(5), Timeout.InfiniteTimeSpan);
    }

    private void Check()
    {
        try
        {
            TimerItem[] due;
            var moved = false;
            var (now, utc) = (clock.Now, clock.UtcNow);
            lock (gate)
            {
                if (closed) return;
                // A reminder in a file that could not be read at the start would never ring.
                var late = SmallFile.Unread(path);
                if (late) Keep(all);
                // In another time zone the same moment has another time on the clock, and nine o'clock is another moment.
                TimerItem[] here = [.. Sorted(all.Select(t => t is { Due: { } at, Paused: false } && clock.Local(at) is var wall && wall != t.At ? t with { At = wall } : t))];
                moved = late || !here.SequenceEqual(all);
                due = [.. here.Where(t => !t.Paused && Moment(t) <= utc)];
                if (due.Length > 0 || moved)
                {
                    // One that comes back was perhaps missed more than once while the PC slept. It rings once and goes on from now.
                    var again = due.Where(t => t.Every != Repeat.Once).Select(t => t with { At = Next(t.At, t.Every, now > t.At ? now : t.At, t.Day), Due = null });
                    if (due.Length > 0) touched = (due[^1].Id, now, true);
                    Keep(here.Except(due).Concat(again));
                }
                else Arm();
            }
            foreach (var t in due) Rang?.Invoke(t, utc - Moment(t) > LateAfter);
            if (due.Length > 0 || moved) Changed?.Invoke();
        }
        catch (Exception e) { Log.Error("timers", e); }
    }

    // ---- on disk ----

    /// <summary>
    /// One line of timers.json. 'At' is text, because it says more than a date can hold: a file from before 0.2.66 has the offset of the
    /// place where the timer was set behind the time, and for a reminder the time on the clock is what counts.
    /// </summary>
    internal sealed record Kept(int Id, string? At, string? Label, bool Reminder, TimeSpan? Length, Repeat Every = Repeat.Once)
    {
        public DateTime? Due { get; init; }
        public TimeSpan? Left { get; init; }
        public int? Day { get; init; }
        public TimeSpan? Was { get; init; }
        public bool Runs { get; init; }
        public bool Routine { get; init; }
        public DateTime? Skip { get; init; }
    }

    private static Kept Write(TimerItem t) => new(t.Id, DateTime.SpecifyKind(t.At, DateTimeKind.Unspecified).ToString("O", CultureInfo.InvariantCulture), t.Label, t.Reminder, t.Length, t.Every)
    { Due = t.Due is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null, Left = t.Left, Day = t.Day, Was = t.Was, Runs = t.Runs, Routine = t.Routine, Skip = t.Skip };

    private TimerItem? Read(Kept k)
    {
        if (k.Label is null || k.At is null || !DateTime.TryParse(k.At, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var said)) return null;
        // "2026-12-23T14:00:00-08:00": the time as it is written, and the moment that it means.
        var whole = said.Kind != DateTimeKind.Unspecified && DateTimeOffset.TryParse(k.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var with) ? with : (DateTimeOffset?)null;
        var wall = whole?.DateTime ?? said;
        DateTime? due = k.Due is { } d ? d.ToUniversalTime() : k.Reminder ? null : whole?.UtcDateTime ?? clock.Utc(wall);
        return new TimerItem(k.Id, due is { } utc ? clock.Local(utc) : wall, k.Label, k.Reminder, k.Length, k.Every)
        { Due = due, Left = k.Left, Day = k.Every == Repeat.Monthly ? k.Day ?? wall.Day : null, Was = k.Was, Runs = k.Runs, Routine = k.Routine, Skip = k.Skip };
    }
}
