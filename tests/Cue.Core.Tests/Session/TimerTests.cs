using System.Globalization;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Timers and reminders against the clock: summer time, journeys, months, and the file they are kept in.</summary>
public sealed class TimerTests : IDisposable
{
    private readonly DataFolders folder = new(Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N")), "");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"), Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    public void Dispose() { try { Directory.Delete(folder.Roaming, true); } catch (IOException) { } }

    /// <summary>A clock on the wall that goes forward and back with the zone it hangs in.</summary>
    private sealed class Wall(VirtualTime utc, TimeZoneInfo zone) : IClock
    {
        public DateTime Now => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Now, DateTimeKind.Utc), Zone), DateTimeKind.Local);
        public DateTime UtcNow => DateTime.SpecifyKind(utc.Now, DateTimeKind.Utc);
        public TimeZoneInfo Zone { get; set; } = zone;
        public bool Hours24 { get; set; }
    }

    private static DateTime D(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);

    private (VirtualTime Time, Wall Clock, Timers Timers, List<(string Label, DateTime Utc, bool Late)> Rang) Start(string utc, TimeZoneInfo zone)
    {
        var time = new VirtualTime { Now = D(utc) };
        var clock = new Wall(time, zone);
        var timers = new Timers(folder, clock, time);
        var rang = new List<(string, DateTime, bool)>();
        timers.Rang += (t, late) => rang.Add((t.Label, time.Now, late));
        timers.Start(TimeSpan.Zero);
        return (time, clock, timers, rang);
    }

    [Theory]
    // Ten minutes before the clocks go back, and before they go forward.
    [InlineData("2026-11-01 05:50", "2026-11-01 01:10")]
    [InlineData("2026-03-08 06:50", "2026-03-08 03:10")]
    public void Twenty_minutes_are_twenty_minutes_when_the_clocks_change(string utc, string shows)
    {
        var (time, _, timers, rang) = Start(utc, NewYork);
        using var _t = timers;
        var item = timers.Add(default, "Tea", false, TimeSpan.FromMinutes(20), after: TimeSpan.FromMinutes(20))!;
        Assert.Equal(D(shows), item.At);
        Assert.Equal(TimeSpan.FromMinutes(20), timers.LeftOf(item));
        time.Advance(TimeSpan.FromMinutes(19.9));
        Assert.Empty(rang);
        time.Advance(TimeSpan.FromMinutes(0.2));
        Assert.False(Assert.Single(rang).Late);
    }

    [Fact]
    public void A_reminder_at_nine_is_nine_on_the_clock_on_both_sides_of_the_change()
    {
        var (time, clock, timers, rang) = Start("2026-10-31 12:00", NewYork);
        using var _t = timers;
        timers.Add(D("2026-10-31 09:00"), "Stretch", true, null, Repeat.Daily);
        time.Advance(TimeSpan.FromHours(50.1));
        Assert.Equal([D("2026-10-31 13:00"), D("2026-11-01 14:00"), D("2026-11-02 14:00")], rang.Select(r => r.Utc.AddTicks(-(r.Utc.Ticks % TimeSpan.TicksPerMinute))));
        Assert.All(rang, r => Assert.False(r.Late));
        Assert.Equal(9, timers.All.Single().At.Hour);
        Assert.True(clock.Now < timers.All.Single().At);
    }

    [Fact]
    public void A_time_that_comes_twice_rings_once_and_one_that_is_left_out_still_rings()
    {
        var (time, _, timers, rang) = Start("2026-10-31 12:00", NewYork);
        using (timers) { timers.Add(D("2026-11-01 01:30"), "twice", true, null, Repeat.Daily); time.Advance(TimeSpan.FromHours(20)); }
        Assert.Single(rang);
        Assert.Equal(5, rang[0].Utc.Hour);
        Assert.Equal(D("2026-11-02 01:30"), timers.All.Single().At);

        File.Delete(Path.Combine(folder.Roaming, "timers.json"));
        var spring = Start("2026-03-08 05:00", NewYork);
        using var _t = spring.Timers;
        spring.Timers.Add(D("2026-03-08 02:30"), "never", true);
        spring.Time.Advance(TimeSpan.FromHours(3));
        Assert.Equal((7, 30), (Assert.Single(spring.Rang).Utc.Hour, spring.Rang[0].Utc.Minute));
    }

    [Fact]
    public void After_a_journey_a_timer_keeps_its_length_and_a_reminder_its_hour()
    {
        var (time, clock, timers, rang) = Start("2026-12-23 10:00", Berlin);
        using var _t = timers;
        timers.Add(default, "Laundry", false, TimeSpan.FromHours(8), after: TimeSpan.FromHours(8));
        timers.Add(D("2026-12-23 17:00"), "Call", true);
        Assert.Equal(["Call", "Laundry"], timers.All.Select(t => t.Label));
        clock.Zone = NewYork;
        time.Advance(TimeSpan.FromSeconds(20));
        // Five in the afternoon is later there, and the laundry is done at one on that clock.
        Assert.Equal(["Laundry", "Call"], timers.All.Select(t => t.Label));
        Assert.Equal(D("2026-12-23 13:00"), timers.All[0].At);
        time.Advance(TimeSpan.FromHours(14));
        Assert.Equal([("Laundry", 18, false), ("Call", 22, false)], rang.Select(r => (r.Label, r.Utc.Hour, r.Late)));
    }

    [Theory]
    [InlineData("2026-01-31 09:00", null, "31 28 31 30 31 30 31 31 30 31 30 31")]
    [InlineData("2028-01-31 09:00", null, "31 29 31 30 31 30 31 31 30 31 30 31")]
    [InlineData("2026-01-30 09:00", null, "30 28 30 30 30 30 30 30 30 30 30 30")]
    [InlineData("2026-01-29 09:00", null, "29 28 29 29 29 29 29 29 29 29 29 29")]
    [InlineData("2028-01-29 09:00", null, "29 29 29 29 29 29 29 29 29 29 29 29")]
    [InlineData("2026-01-15 09:00", null, "15 15 15 15 15 15 15 15 15 15 15 15")]
    // Set in a month that is too short for it.
    [InlineData("2026-02-28 09:00", 31, "28 31 30 31 30 31 31 30 31 30 31 31")]
    public void Every_month_keeps_the_day_that_was_asked_for(string first, int? day, string days)
    {
        var time = new VirtualTime { Now = D(first).AddDays(-1) };
        var rang = new List<int>();
        // Over a restart in the middle of the year too.
        foreach (var months in new[] { 5, 7 })
        {
            using var timers = new Timers(folder, time, time);
            timers.Rang += (t, _) => rang.Add(t.At.Day);
            timers.Start(TimeSpan.Zero);
            if (rang.Count == 0) timers.Add(D(first), "Rent", true, null, Repeat.Monthly, day: day);
            for (var i = 0; i < months; i++)
            {
                time.Now = timers.All.Single().At.AddMinutes(-1);
                time.Advance(TimeSpan.FromMinutes(2));
            }
        }
        Assert.Equal(days, string.Join(' ', rang));
    }

    [Theory]
    [InlineData("remind me every month on the 31st to pay the rent", "2027-02-28 09:00", 31)]
    [InlineData("remind me on the last day of every month to pay the rent", "2027-02-28 09:00", 31)]
    [InlineData("remind me on the thirtieth of each month", "2027-02-28 09:00", 30)]
    [InlineData("every month on the 28th at 9:30", "2027-02-28 09:30", null)]
    [InlineData("every month on the 31st", "2027-01-31 09:00", 31)]
    [InlineData("every month on the 15th", "2027-02-15 09:00", null)]
    public void The_day_comes_from_the_owners_words(string words, string at, int? day) => Assert.Equal(day, TimerDesk.DayOf(words, D(at)));

    [Fact]
    public void A_file_from_before_is_still_read()
    {
        Directory.CreateDirectory(folder.Roaming);
        // As 0.2.65 wrote it: with the offset of the place, with none, and one that means nothing.
        File.WriteAllText(Path.Combine(folder.Roaming, "timers.json"), """
            [
              { "id": 1, "at": "2026-12-23T14:20:00.1234567-05:00", "label": "Pasta", "reminder": false, "length": "00:20:00", "every": 0, "kind": "timer" },
              { "id": 2, "at": "2026-12-24T09:00:00-05:00", "label": "Stretch", "reminder": true, "length": null, "every": 1, "kind": "reminder" },
              { "id": 3, "at": "2026-12-31T08:00:00", "label": "Rent", "reminder": true, "length": null, "every": 4, "kind": "reminder" },
              { "id": 4, "at": "soon", "label": "x", "reminder": true, "length": null, "every": 0, "kind": "reminder" },
              { "id": 5, "at": "2026-12-23T15:00:00", "label": "", "reminder": false, "length": "01:00:00", "kind": "timer" }
            ]
            """);
        // The owner has flown to Berlin since.
        var (_, _, timers, _) = Start("2026-12-23 19:01", Berlin);
        using var _t = timers;
        var by = timers.All.ToDictionary(t => t.Id);
        Assert.Equal([1, 2, 3, 5], by.Keys.Order());
        Assert.Equal(D("2026-12-23 19:20"), by[1].Due!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal((D("2026-12-24 09:00"), (DateTime?)null, Repeat.Daily), (by[2].At, by[2].Due, by[2].Every));
        Assert.Equal((D("2026-12-31 08:00"), 31, Repeat.Monthly), (by[3].At, by[3].Day, by[3].Every));
        Assert.Equal(6, timers.Add(default, "", false, after: TimeSpan.FromMinutes(1))!.Id);
    }

    [Fact]
    public void Paused_stands_still_over_a_restart_and_sorts_last()
    {
        var time = new VirtualTime();
        using (var timers = new Timers(folder, time, time))
        {
            timers.Start(TimeSpan.Zero);
            timers.Add(default, "Pasta", false, TimeSpan.FromMinutes(10), after: TimeSpan.FromMinutes(10));
            timers.Add(default, "Eggs", false, TimeSpan.FromMinutes(20), after: TimeSpan.FromMinutes(20));
            time.Advance(TimeSpan.FromMinutes(4));
            Assert.Equal("The timer for Pasta is paused with 6 minutes left.", timers.Desk.Do(new(TimerOp.Pause, new("timer", "pasta", false))));
            Assert.Equal(["Eggs", "Pasta"], timers.All.Select(t => t.Label));
        }
        time.Advance(TimeSpan.FromHours(1));
        using var again = new Timers(folder, time, time);
        var rang = new List<string>();
        again.Rang += (t, _) => rang.Add(t.Label);
        again.Start(TimeSpan.Zero);
        time.Advance(TimeSpan.FromHours(5));
        Assert.Equal(["Eggs"], rang);
        Assert.Equal("The timer for Pasta goes on, with 6 minutes left.", again.Desk.Do(new(TimerOp.Resume, new("timer", "pasta", false))));
        time.Advance(TimeSpan.FromMinutes(6.1));
        Assert.Equal(["Eggs", "Pasta"], rang);
    }

    [Theory]
    [InlineData("h:mm tt", false)]
    [InlineData("HH:mm", true)]
    [InlineData("H:mm", true)]
    [InlineData("HH 'h' mm", true)]
    [InlineData("'H' h:mm", false)]
    [InlineData("tt h:mm", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Windows_says_how_times_are_written(string? pattern, bool hours24) => Assert.Equal(hours24, TimePattern.Hours24(pattern));

    [Fact]
    public void Times_are_written_as_windows_writes_them()
    {
        var clock = new Wall(new VirtualTime(), TimeZoneInfo.Utc);
        Assert.Equal("at 5:05 PM", Spoken.Say(D("2026-12-23 17:05"), clock));
        Assert.Equal("tomorrow at 9:00 AM", Spoken.Say(D("2026-12-24 09:00"), clock));
        var router = new Router(() => [], null, new RecentTalk(clock), clock);
        Assert.Equal(new Step.Say("It is 2:00 PM."), router.Match("what time is it", null)!.Steps.Single());
        clock.Hours24 = true;
        Assert.Equal("at 17:05", Spoken.Say(D("2026-12-23 17:05"), clock));
        Assert.Equal("tomorrow at 09:00", Spoken.Say(D("2026-12-24 09:00"), clock));
        Assert.Equal(new Step.Say("It is 14:00."), router.Match("what time is it", null)!.Steps.Single());
    }

    [Theory]
    [InlineData(new uint[] { 5 }, new uint[] { 5, 6 }, true)]
    [InlineData(new uint[] { 5 }, new uint[] { 6 }, false)]
    [InlineData(new uint[] { 9 }, new uint[] { 9 }, false)]
    [InlineData(new uint[] { 0 }, new uint[] { 0 }, false)]
    [InlineData(new uint[0], new uint[] { 6 }, false)]
    public void A_call_takes_sound_in_and_gives_it_out(uint[] listening, uint[] playing, bool call) => Assert.Equal(call, Calls.InCall(listening, playing, 9));
}
