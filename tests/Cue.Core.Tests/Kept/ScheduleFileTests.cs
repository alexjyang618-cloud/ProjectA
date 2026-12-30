using System.Globalization;
using Cue.Core.Session;
using Cue.Core.Tests.Session;

namespace Cue.Core.Tests.KeptFiles;

/// <summary>What Cue does by itself is kept like timers: a held or broken file costs nothing, and the clock on the wall decides when.</summary>
public sealed class ScheduleFileTests : IDisposable
{
    private readonly DataFolders folders;
    private readonly VirtualTime time = new();
    private readonly string file;

    public ScheduleFileTests()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
        folders = new(folder, folder);
        Directory.CreateDirectory(folder);
        file = Path.Combine(folder, "schedules.json");
    }

    public void Dispose() => Directory.Delete(folders.Roaming, true);

    private sealed class Wall(VirtualTime utc, TimeZoneInfo zone) : IClock
    {
        public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Now, DateTimeKind.Utc), Zone);
        public DateTime UtcNow => DateTime.SpecifyKind(utc.Now, DateTimeKind.Utc);
        public TimeZoneInfo Zone { get; } = zone;
        public bool Hours24 => false;
    }

    private static DateTime D(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);
    private Timers Open(IClock? clock = null) => new(folders, clock ?? time, time, "schedules.json");
    private static string[] Names(Timers t) => [.. t.All.Select(x => x.Label)];
    private static TimerItem? Set(Timers t, string at, string what, Repeat every = Repeat.Daily, bool routine = true, int? day = null) => t.Add(D(at), what, true, every: every, day: day, routine: routine);

    [Fact]
    public void All_of_it_survives_a_restart_and_timers_are_another_file()
    {
        using (var timers = new Timers(folders, time, time)) timers.Add(default, "Pasta", false, TimeSpan.FromMinutes(5), after: TimeSpan.FromMinutes(5));
        IReadOnlyList<TimerItem> before;
        using (var t = Open())
        {
            Set(t, "2026-12-31 09:00", "Focus time", Repeat.Monthly, day: 31);
            Set(t, "2026-12-24 11:00", "mute the PC", routine: false);
            t.Change(t.All[0].Id, x => x with { Skip = D("2026-12-25") });
            before = t.All;
        }
        using var again = Open();
        Assert.Equal(before, again.All);
        Assert.Equal([(true, false, D("2026-12-25"), (int?)null), (true, true, null, 31)], again.All.Select(x => (x.Runs, x.Routine, x.Skip, x.Day)));
        using var other = new Timers(folders, time, time);
        Assert.Equal(["Pasta"], Names(other));
    }

    [Fact]
    public void A_file_that_was_held_at_the_start_is_not_written_over()
    {
        using (var t = Open()) { Set(t, "2026-12-24 09:00", "Focus time"); Set(t, "2026-12-24 22:00", "Wind down"); }
        File.Delete(file + ".bak");
        Timers late;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            late = Open();
            Assert.Empty(late.All);
            Set(late, "2026-12-24 12:00", "Lunch");
        }
        Set(late, "2026-12-24 13:00", "Coffee");
        string[] all = ["Focus time", "Lunch", "Coffee", "Wind down"];
        Assert.Equal(all, Names(late));
        late.Dispose();
        using var again = Open();
        Assert.Equal(all, Names(again));
    }

    [Fact]
    public void A_broken_file_gives_the_version_before()
    {
        using (var t = Open()) { Set(t, "2026-12-24 09:00", "Focus time"); Set(t, "2026-12-24 22:00", "Wind down"); }
        File.WriteAllText(file, "\0\0\0\0");
        using var again = Open();
        Assert.Equal(["Focus time"], Names(again));
        Assert.True(File.Exists(file + ".broken"));
    }

    [Fact]
    public void Nine_oclock_stays_nine_oclock_when_the_clocks_change()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        time.Now = D("2026-10-31 20:00");
        var clock = new Wall(time, zone);
        using var t = Open(clock);
        List<string> ran = [];
        t.Rang += (_, _) => ran.Add($"{clock.Now:MM-dd HH:mm} {time.Now:HH:mm}");
        Set(t, "2026-11-01 09:00", "Focus time");
        t.Start(TimeSpan.Zero);
        time.Advance(TimeSpan.FromDays(2));
        // An hour later by the sun, and the same on the wall.
        Assert.Equal(["11-01 09:00 14:00", "11-02 09:00 14:00"], ran);
        time.Now = D("2027-03-13 20:00");
        time.Advance(TimeSpan.FromMinutes(1));
        ran.Clear();
        time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(["03-14 09:00 13:00"], ran);
    }

    [Fact]
    public void The_31st_is_the_last_day_of_a_short_month()
    {
        time.Now = D("2027-01-30 12:00");
        using var t = Open();
        List<string> ran = [];
        t.Rang += (_, _) => ran.Add($"{time.Now:MM-dd HH:mm}");
        Set(t, "2027-01-31 09:00", "Focus time", Repeat.Monthly, day: 31);
        t.Start(TimeSpan.Zero);
        time.Advance(TimeSpan.FromDays(92));
        Assert.Equal(["01-31 09:00", "02-28 09:00", "03-31 09:00", "04-30 09:00"], ran);
    }
}
