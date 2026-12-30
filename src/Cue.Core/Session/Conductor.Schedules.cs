using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Does at its time what the owner has scheduled, as if they had just said the words. First a chime and a few seconds in which Esc and "stop"
/// call it off. Then it is a request or a routine like any other: each step is judged when it runs, and the saved words are no yes.
/// </summary>
/// <remarks>
/// It begins within <see cref="Window"/> of its time or not at all. Until then it waits while the screen is locked, in a call, and while
/// the owner or Cue is busy. What did not begin is kept with the missed rings, for "what did I miss?".
/// </remarks>
public sealed partial class Conductor
{
    /// <summary>Later than this, the moment that it was meant for is over, and nobody expects it any more.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    /// <summary>Long enough to look up, read one line and press Esc.</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(4);
    /// <summary>After the owner has begun to talk or type and said nothing of it: the time to look at the line again.</summary>
    private static readonly TimeSpan GraceAgain = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(3), PutOff = TimeSpan.FromMinutes(10), LongestPutOff = TimeSpan.FromHours(24);
    /// <summary>A question that came up by itself must not lie over the owner's work for ten minutes.</summary>
    internal static readonly TimeSpan LongestAlone = TimeSpan.FromMinutes(2);
    internal const string CallOffLine = "Esc or “stop” calls it off.";

    // Only touched from inside the mailbox.
    private readonly List<Coming> coming = [];
    /// <summary>The one whose few seconds are running.</summary>
    private Coming? announced;
    private ITimer? looks, grace;
    /// <summary>The owner was talking or typing when the seconds were over.</summary>
    private bool held;

    /// <param name="item">With the time that it is due for now, and not the next one.</param>
    private sealed class Coming(TimerItem item, DateTime utc)
    {
        public TimerItem Item { get; } = item;
        public DateTime Utc { get; } = utc;
        /// <summary>What was in its way last. None: it was never looked at in time.</summary>
        public WhyNot Why;
    }

    /// <summary>What Cue does by itself, and when. In a file of its own beside the timers.</summary>
    public Timers Schedules { get; }

    /// <summary>For the settings window: what, and when in plain words. The next one first.</summary>
    public IReadOnlyList<(int Id, string Name, string When)> Scheduled() => [.. Schedules.All.Select(t => (t.Id, ScheduleWords.Title(t), Spoken.Upper(ScheduleWords.When(t, clock))))];

    /// <summary>The screen is locked or another user has it. Called on a worker thread. Null: nobody can tell.</summary>
    public Func<bool>? Locked { get; set; }

    /// <summary>The owner has paused Cue: then nothing begins by itself either.</summary>
    public bool Paused { get => paused; set => paused = value; }
    private volatile bool paused;

    /// <summary>The screen is being locked or the PC goes to sleep. Everything stops, but nobody has called off what was about to begin.</summary>
    public void Away()
    {
        box.Post(() => { if (announced is not null) Unannounce(); });
        Cancel();
    }

    /// <summary>A routine that is deleted takes its times along. With a new name it keeps them.</summary>
    private void OnRoutineMoved(string name, string? now)
    {
        foreach (var t in Schedules.All.Where(t => t.Routine && RoutineWords.Key(t.Label) == RoutineWords.Key(name)))
            if (now is null) Schedules.Cancel(t.Id); else Schedules.Change(t.Id, old => old with { Label = now });
    }

    // ---- due ----

    /// <summary>On a worker thread.</summary>
    private void OnDue(TimerItem item, bool late)
    {
        var (wall, utc) = (clock.Now, clock.UtcNow);
        var at = item.At;
        // The PC slept over more than one of them. The last one counts: it may be only a minute ago.
        if (item.Every != Repeat.Once) while (Timers.Next(at, item.Every, at, item.Day) is var next && next <= wall) at = next;
        var due = item.Due ?? clock.Utc(at);
        box.Post(() =>
        {
            if (closed) return;
            if (item.Every != Repeat.Once && item.Skip?.Date == at.Date) { Log.Info("schedule", "left out, as the owner said"); return; }
            coming.Add(new(item with { At = at }, due < utc ? due : utc));
            Look(TimeSpan.Zero);
        });
    }

    private void Look(TimeSpan after)
    {
        looks?.Dispose();
        looks = closed || coming.Count == 0 ? null : time.CreateTimer(_ =>
        {
            // Both may take a moment, and nothing in the mailbox waits.
            var (away, calling) = (IsLocked(), Calling());
            box.Post(() => Begin(away, calling));
        }, null, after, Timeout.InfiniteTimeSpan);
    }

    private bool IsLocked()
    {
        if (Locked is not { } ask) return false;
        // Whoever cannot tell gets no answer that lets something run unseen.
        try { var asked = Task.Run(ask); return !asked.Wait(CallLimit) || asked.Result; }
        catch (AggregateException e) { Log.Error("locked", e.InnerException ?? e); return true; }
    }

    /// <summary>Announces the next one, when nothing is in its way.</summary>
    private void Begin(bool away, bool calling)
    {
        if (closed || announced is not null) return;
        var why = paused ? WhyNot.Paused : away ? WhyNot.Locked : calling ? WhyNot.Call : Taken ? WhyNot.Busy : WhyNot.None;
        foreach (var c in coming.ToList())
        {
            if (clock.UtcNow - c.Utc > Window) { coming.Remove(c); Miss(c, c.Why == WhyNot.None ? WhyNot.Late : c.Why); }
            else if (why != WhyNot.None) c.Why = why;
        }
        if (coming.Count == 0) return;
        if (why != WhyNot.None) { Look(LookAgain); return; }
        var now = coming[0];
        coming.RemoveAt(0);
        if (Unfit(now.Item) is { } no) { Miss(now, no); Look(TimeSpan.Zero); return; }
        Announce(now);
    }

    /// <summary>The owner is talking, typing or dictating, or Cue is doing or saying something.</summary>
    private bool Taken => active is not null || going is not null || numbered is not null || Attended;
    private bool Attended => listen is not null || typing || saying && voice is ISpeaks || !written.IsCompleted;

    /// <summary>Asked again each time: the file and the routine can have changed since.</summary>
    private WhyNot? Unfit(TimerItem item)
    {
        if (!item.Routine) return router.EndsSession(item.Label) ? WhyNot.Power : null;
        return Routines.Get(item.Label) is not { } routine ? WhyNot.Gone : routine.Steps.Any(router.EndsSession) ? WhyNot.Power : null;
    }

    private void Miss(Coming c, WhyNot why)
    {
        Log.Info("schedule", $"not done: {why}, {(clock.UtcNow - c.Utc).TotalSeconds:0} s after its time");
        Timers.Rings.Missing(c.Item, why);
        // Somebody is there, and waits for it perhaps. A locked screen and a PC that slept have nobody to tell.
        if (why is WhyNot.Busy or WhyNot.Call or WhyNot.Power or WhyNot.Gone) stage.Toast("Cue", ScheduleWords.Missed(Timers.Rings.Lately[^1], clock));
    }

    // ---- the few seconds before it ----

    private void Announce(Coming c)
    {
        Log.Info("schedule", $"{(c.Item.Routine ? "a routine" : "a command")} is due, {(clock.UtcNow - c.Utc).TotalSeconds:0} s after its time");
        announced = c;
        held = false;
        parked = null; reply = false; follow = null;
        Render(Announced(c));
        (stage as IRingStage)?.Chime();
        Wait(Grace);
    }

    private Show Announced(Coming c) => new() { Mode = Mode.Thinking, Heard = Due(c), Line = $"{Words.Cut(Due(c), 40)}. {CallOffLine}" };
    /// <summary>"9:00 AM, Focus time".</summary>
    private string Due(Coming c) => $"{clock.Time(c.Item.At)}, {ScheduleWords.Title(c.Item)}";

    private void Wait(TimeSpan after)
    {
        grace?.Dispose();
        var mine = announced;
        grace = time.CreateTimer(_ => box.Post(() => { if (!closed && mine is not null && announced == mine) GraceOver(mine); }), null, after, Timeout.InfiniteTimeSpan);
    }

    private void GraceOver(Coming c)
    {
        // Whoever begins to talk now most likely says "stop".
        if (Attended) { held = true; Wait(TimeSpan.FromSeconds(1)); return; }
        if (held) { held = false; Render(Announced(c)); Wait(GraceAgain); return; }
        announced = null;
        if (clock.UtcNow - c.Utc > Window + LongestAlone) { Hide(); Miss(c, WhyNot.Busy); Look(TimeSpan.Zero); return; }
        // Again, because the few seconds can have become minutes.
        if (paused) { coming.Insert(0, c); Hide(); Look(TimeSpan.Zero); return; }
        if (Unfit(c.Item) is { } no) { Hide(); Miss(c, no); Look(TimeSpan.Zero); return; }
        Start(c);
    }

    private void Start(Coming c)
    {
        announced = null;
        grace?.Dispose();
        Log.Info("schedule", "begins");
        doing = c;
        if (c.Item.Routine)
        {
            EndRoutine();
            going = new Going(Routines.Get(c.Item.Label)!, handsFree: false, spoken: false) { Scheduled = true };
            Step(going, null);
        }
        else Begin(c.Item.Label, handsFree: false, null, scheduled: true);
        Look(LookAgain);
    }

    /// <summary>The one that runs, or ran last.</summary>
    private Coming? doing;

    /// <summary>Back into the queue: nobody has said anything about it.</summary>
    private void Unannounce()
    {
        if (announced is not { } c) return;
        announced = null;
        grace?.Dispose();
        coming.Insert(0, c);
        Look(LookAgain);
    }

    /// <summary>The owner does not want it this time. The next one comes as always.</summary>
    private Show? CallOff()
    {
        if (announced is not { } c) return null;
        announced = null;
        grace?.Dispose();
        Log.Info("schedule", "called off");
        Look(LookAgain);
        return new Show { Mode = Mode.Answer, Heard = Due(c), Line = c.Item.Every == Repeat.Once ? "Okay, I leave it." : "Okay, not this time." };
    }

    /// <summary>What the owner says in the few seconds. True: that was all.</summary>
    private bool ToSchedule(string words)
    {
        if (announced is not { } c) return false;
        var low = Spoken.Phrase(Spoken.Clean(words));
        if (Router.IsStop(words, busy: true) || Declines(words))
        {
            var off = CallOff()!;
            EndRings(Timers.Rings.Up);
            Hush();
            Rest(off);
            return true;
        }
        if (OffFor(low) is { } wait)
        {
            announced = null;
            grace?.Dispose();
            Hush();
            var again = Schedules.Add(clock.Now + wait, c.Item.Label, true, after: wait, routine: c.Item.Routine);
            Log.Info("schedule", $"put off by {wait.TotalMinutes:0} minutes");
            Look(LookAgain);
            Rest(new Show { Mode = Mode.Answer, Heard = words, Line = again is null ? $"{Timers.Most} things are scheduled, and that is the most, so I left it out." : $"Okay, in {Spoken.Say(wait)}." }, answer: true);
            return true;
        }
        if (Router.IsNod(words) || Router.YesOrNo(words) == true || GoOn().IsMatch(low)) { Hush(); Start(c); return true; }
        // Something new comes first, and then this is announced again.
        Unannounce();
        return false;
    }

    /// <summary>"Later", "in ten minutes", "snooze". Null: it was something else.</summary>
    private static TimeSpan? OffFor(string low)
    {
        if (TimerWords.ToSnooze(low) is { Pick: null } snooze) return snooze.By is { } by ? by <= LongestPutOff ? by : null : PutOff;
        return low.StartsWith("in ", StringComparison.Ordinal) && Spoken.Length(low[3..]) is { } length && length <= LongestPutOff ? length : null;
    }

    /// <summary>"Not now" to something that has begun by itself means what "stop" means.</summary>
    private bool StopsScheduled(string words) => (active is { Run.Scheduled: true } || going is { Scheduled: true }) && Declines(words);

    /// <summary>By its bare words: a phrase loses the "now" at its end.</summary>
    private static bool Declines(string words) => NotNow().IsMatch(string.Join(' ', Spoken.Tokens(words)));

    /// <summary>Nobody answered what a scheduled run asked. So it was not done, and whoever comes back can hear of it.</summary>
    private void NobodyThere(Run run) { if (run is { Scheduled: true, Abandoned: true } && doing is { } c) { doing = null; Timers.Rings.Missing(c.Item, WhyNot.NoAnswer); } }

    [GeneratedRegex(@"^(?:not (?:now|today|this time|yet today|tonight)|skip(?: (?:it|this|that|this one|this time|today))?|leave it(?: out)?|leave (?:that|this)|(?:call|turn) it off|no thanks|no thank you|do not|dont|not again)$", RegexOptions.CultureInvariant)] private static partial Regex NotNow();
    [GeneratedRegex(@"^(?:go|go ahead|go on|do it|do it now|run it|start|start it|now|continue)$", RegexOptions.CultureInvariant)] private static partial Regex GoOn();
}
