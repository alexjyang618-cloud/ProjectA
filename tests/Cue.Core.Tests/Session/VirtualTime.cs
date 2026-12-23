namespace Cue.Core.Tests.Session;

/// <summary>A clock that only moves when a test moves it. Timers, delays and time limits all run on it.</summary>
internal sealed class VirtualTime : TimeProvider, IClock
{
    private readonly object gate = new();
    private readonly List<Alarm> alarms = [];
    private DateTime now = new(2026, 12, 23, 14, 0, 0, DateTimeKind.Unspecified);

    public DateTime Now { get { lock (gate) return now; } set { lock (gate) now = value; } }
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Now.Ticks;
    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var a = new Alarm(this, callback, state);
        a.Change(dueTime, period);
        lock (gate) alarms.Add(a);
        return a;
    }

    public void Advance(TimeSpan by)
    {
        var end = Now + by;
        while (true)
        {
            Alarm? next;
            lock (gate)
            {
                next = alarms.Where(a => a.Due is not null && a.Due <= end).MinBy(a => a.Due);
                if (next is null) { now = end; return; }
                if (next.Due > now) now = next.Due!.Value;
                next.Due = next.Period > TimeSpan.Zero ? now + next.Period : null;
            }
            next.Fire();
        }
    }

    private sealed class Alarm(VirtualTime time, TimerCallback callback, object? state) : ITimer
    {
        public DateTime? Due;
        public TimeSpan Period;
        public void Fire() => callback(state);
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time.gate) { Due = dueTime == Timeout.InfiniteTimeSpan ? null : time.now + dueTime; Period = period == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : period; }
            return true;
        }
        public void Dispose() { lock (time.gate) { Due = null; time.alarms.Remove(this); } }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
