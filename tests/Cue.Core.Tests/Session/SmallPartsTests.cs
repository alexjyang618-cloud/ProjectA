using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

public class SmallPartsTests
{
    private static DataFolders Folder() { var f = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N")); return new DataFolders(f, f); }

    // ---- spoken numbers and times ----

    [Theory]
    [InlineData("forty two", 42)]
    [InlineData("forty-two", 42)]
    [InlineData("a hundred", 100)]
    [InlineData("one hundred and five", 105)]
    [InlineData("two thousand three hundred", 2300)]
    [InlineData("3.5", 3.5)]
    [InlineData("three point one four", 3.14)]
    [InlineData("1,200", 1200)]
    [InlineData("2 million", 2000000)]
    [InlineData("nineteen", 19)]
    public void Numbers(string text, double value) => Assert.Equal((decimal)value, Spoken.Whole(text));

    [Theory]
    [InlineData("five five")]
    [InlineData("twenty eleven")]
    [InlineData("a")]
    [InlineData("hundred")]
    [InlineData("")]
    [InlineData("ten to")]
    public void Not_a_number(string text) => Assert.Null(Spoken.Whole(text));

    [Theory]
    [InlineData("in an hour", "12-23 15:00")]
    [InlineData("at 5:30", "12-23 17:30")]
    [InlineData("at five thirty pm", "12-23 17:30")]
    [InlineData("at five oh five", "12-23 17:05")]
    [InlineData("at 17:45", "12-23 17:45")]
    [InlineData("at quarter to six", "12-23 17:45")]
    [InlineData("at a quarter past six", "12-23 18:15")]
    [InlineData("tonight at eight", "12-23 20:00")]
    [InlineData("at eight in the evening", "12-23 20:00")]
    [InlineData("tomorrow morning at seven", "12-24 07:00")]
    [InlineData("this evening at seven", "12-23 19:00")]
    [InlineData("in the morning at nine", "12-24 09:00")]
    [InlineData("in the evening at 8:30", "12-23 20:30")]
    [InlineData("tomorrow at three", "12-24 15:00")]
    [InlineData("at noon", "12-24 12:00")]
    [InlineData("tomorrow at noon", "12-24 12:00")]
    [InlineData("at midnight", "12-24 00:00")]
    [InlineData("monday at 9 am", "12-28 09:00")]
    [InlineData("in 2 days", "12-25 14:00")]
    [InlineData("at 9 am", "12-24 09:00")]
    [InlineData("at 5 o'clock", "12-23 17:00")]
    public void Moments(string text, string when) => Assert.Equal("2026-" + when, Spoken.When(text, new DateTime(2026, 12, 23, 14, 0, 0))?.ToString("yyyy-MM-dd HH:mm"));

    [Theory]
    [InlineData("at two")]
    [InlineData("tomorrow")]
    [InlineData("tomorrow at seven")]
    [InlineData("today at 9 am")]
    [InlineData("at 25:00")]
    [InlineData("at half to six")]
    [InlineData("in five")]
    [InlineData("wednesday at 5 pm")]
    [InlineData("this morning at seven")]
    [InlineData("this afternoon at 1")]
    [InlineData("in the park at 5 pm")]
    [InlineData("in the morning")]
    [InlineData("soon")]
    public void Unsure_moments(string text) => Assert.Null(Spoken.When(text, new DateTime(2026, 12, 23, 14, 0, 0)));

    [Theory]
    [InlineData("tonight at 12")]
    [InlineData("at 12:30 tonight")]
    [InlineData("tonight at one")]
    [InlineData("at 12 pm tonight")]
    [InlineData("at twelve in the evening")]
    public void The_middle_of_the_night_is_no_noon(string text) => Assert.Null(Spoken.When(text, new DateTime(2026, 12, 23, 9, 0, 0)));

    [Fact]
    public void Lengths_and_moments_are_said_plainly()
    {
        Assert.Equal("1 hour 30 minutes", Spoken.Say(TimeSpan.FromMinutes(90)));
        Assert.Equal("45 seconds", Spoken.Say(TimeSpan.FromSeconds(45)));
        var now = new DateTime(2026, 12, 23, 14, 0, 0);
        Assert.Equal("tomorrow at 9:00 AM", Spoken.Say(now.Date.AddHours(33), now));
    }

    // ---- facts ----

    [Theory]
    [InlineData("My password is hunter2")]
    [InlineData("the wifi passcode is 1234")]
    [InlineData("PIN 4711")]
    [InlineData("my pin code is 4711")]
    [InlineData("Card 4111 1111 1111 1111")]
    [InlineData("4242-4242-4242-4242")]
    [InlineData("four two four two four two four two four two four two four two four two")]
    [InlineData("The CVV is 123")]
    [InlineData("SSN 078-05-1120")]
    [InlineData("key sk-abcdefghijkl123")]
    [InlineData("api key for the shop")]
    [InlineData("login xK9vQ2mR7pLw")]
    public void Secrets_are_never_kept(string text)
    {
        var book = new FactBook(Folder(), new VirtualTime());
        Assert.False(book.Remember(text).Ok);
        Assert.Empty(book.All);
    }

    [Theory]
    [InlineData("My dentist is Dr. Lee, 617 555 0123")]
    [InlineData("I use 1Password as my password manager")]
    [InlineData("The project lives in C:\\Users\\Me2024\\OneDrive\\ThesisV2")]
    [InlineData("My order number is 1234567890123")]
    [InlineData("Pin the weekly notes on Monday")]
    [InlineData("I play Overwatch2 with Sam")]
    public void Ordinary_facts_are_kept(string text) => Assert.True(new FactBook(Folder(), new VirtualTime()).Remember(text).Ok);

    [Fact]
    public void The_book_stays_small_survives_a_restart_and_forgets()
    {
        var folder = Folder();
        var book = new FactBook(folder, new VirtualTime());
        for (var i = 0; i < 70; i++) book.Remember($"Fact number {i} of many");
        Assert.Equal(FactBook.Most, book.All.Count);
        book.Remember("My sister is Anna");
        book.Remember("my sister is anna.");
        Assert.Single(book.All, f => f.Text.Contains("anna", StringComparison.OrdinalIgnoreCase));

        var again = new FactBook(folder, new VirtualTime());
        Assert.Equal(FactBook.Most, again.All.Count);
        Assert.False(again.Forget("my brother").Ok);
        Assert.False(again.Forget("the").Ok);
        Assert.True(again.Forget("what I said about my sister").Ok);
        Assert.Equal(FactBook.Most - 1, again.All.Count);
        Assert.True(again.Forget("everything").Ok);
        Assert.Empty(new FactBook(folder, new VirtualTime()).All);
        Assert.Equal(FactBook.Longest, Remembered(new string('x', 500)).Length);
    }

    private static string Remembered(string text) { var b = new FactBook(Folder(), new VirtualTime()); b.Remember(text); return b.All.Single().Text; }

    [Fact]
    public void A_broken_file_is_kept_aside_and_does_not_stop_anything()
    {
        var folder = Folder();
        Directory.CreateDirectory(folder.Roaming);
        File.WriteAllText(Path.Combine(folder.Roaming, "facts.json"), "[{ broken");
        File.WriteAllText(Path.Combine(folder.Roaming, "timers.json"), "null");
        var book = new FactBook(folder, new VirtualTime());
        Assert.Empty(book.All);
        Assert.True(book.Remember("It works").Ok);
        Assert.True(File.Exists(Path.Combine(folder.Roaming, "facts.json.broken")));
        using var timers = new Timers(folder, new VirtualTime(), new VirtualTime());
        Assert.Empty(timers.All);
    }

    // ---- timers ----

    [Fact]
    public void Timers_ring_once_in_order()
    {
        var time = new VirtualTime();
        using var timers = new Timers(Folder(), time, time);
        var rang = new List<(string, bool)>();
        timers.Rang += (t, late) => rang.Add((t.Label, late));
        timers.Start(TimeSpan.Zero);
        timers.Add(time.Now.AddMinutes(5), "later", false);
        timers.Add(time.Now.AddMinutes(1), "soon", false);
        var gone = timers.Add(time.Now.AddMinutes(2), "gone", false);
        time.Advance(TimeSpan.FromSeconds(59));
        Assert.Empty(rang);
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal([("soon", false)], rang);
        Assert.True(timers.Cancel(gone!.Id));
        Assert.False(timers.Cancel(gone.Id));
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal([("soon", false), ("later", false)], rang);
        Assert.Empty(timers.All);
    }

    [Fact]
    public void Timers_survive_a_restart_and_late_ones_say_so()
    {
        var folder = Folder(); var time = new VirtualTime();
        using (var first = new Timers(folder, time, time)) { first.Add(time.Now.AddMinutes(10), "missed", true); first.Add(time.Now.AddHours(3), "ahead", true); }
        time.Advance(TimeSpan.FromHours(1));
        using var second = new Timers(folder, time, time);
        var rang = new List<(string, bool)>();
        second.Rang += (t, late) => rang.Add((t.Label, late));
        second.Start(TimeSpan.FromSeconds(3));
        Assert.Empty(rang);
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal([("missed", true)], rang);
        Assert.Equal("ahead", second.All.Single().Label);
    }

    [Fact]
    public void A_pc_that_slept_rings_soon_after_it_wakes()
    {
        var time = new VirtualTime();
        using var timers = new Timers(Folder(), time, time);
        var late = false;
        timers.Rang += (_, l) => late = l;
        timers.Start(TimeSpan.Zero);
        timers.Add(time.Now.AddHours(1), "x", false);
        time.Advance(TimeSpan.FromSeconds(1));
        // Asleep: the wall clock jumps, the timer's own clock does not notice.
        time.Now += TimeSpan.FromHours(2);
        time.Advance(TimeSpan.FromSeconds(16));
        Assert.True(late);
    }

    [Theory]
    [InlineData(Repeat.Daily, "2026-12-24 09:00", "2026-12-25 09:00")]
    [InlineData(Repeat.Weekdays, "2026-12-24 09:00", "2026-12-25 09:00")]
    [InlineData(Repeat.Weekdays, "2026-12-25 09:00", "2026-12-28 09:00")]
    [InlineData(Repeat.Weekly, "2026-12-24 09:00", "2026-12-31 09:00")]
    [InlineData(Repeat.Monthly, "2026-12-31 09:00", "2027-01-31 09:00")]
    [InlineData(Repeat.Monthly, "2027-01-31 09:00", "2027-02-28 09:00")]
    public void What_repeats_goes_on(Repeat every, string at, string next)
    {
        static DateTime D(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(D(next), Timers.Next(D(at), every, D(at)));
        Assert.Equal(D(at), Timers.Next(D(at), every, D(at).AddMinutes(-1)));
    }

    [Fact]
    public void A_reminder_that_repeats_rings_once_after_a_long_sleep_and_survives_a_restart()
    {
        var time = new VirtualTime();
        var folder = Folder();
        var rang = new List<DateTime>();
        using (var timers = new Timers(folder, time, time))
        {
            timers.Rang += (t, _) => rang.Add(t.At);
            timers.Start(TimeSpan.Zero);
            timers.Add(new(2026, 12, 24, 9, 0, 0), "Stretch", true, null, Repeat.Daily);
            time.Now = new(2026, 12, 28, 12, 0, 0);
            time.Advance(TimeSpan.FromSeconds(16));
        }
        Assert.Equal([new DateTime(2026, 12, 24, 9, 0, 0)], rang);
        using var again = new Timers(folder, time, time);
        Assert.Equal((new DateTime(2026, 12, 29, 9, 0, 0), Repeat.Daily, "reminder"), (again.All.Single().At, again.All.Single().Every, again.All.Single().Kind));
    }

    [Fact]
    public void There_is_a_most_of_timers()
    {
        var time = new VirtualTime();
        using var timers = new Timers(Folder(), time, time);
        for (var i = 0; i < Timers.Most; i++) Assert.NotNull(timers.Add(time.Now.AddHours(1), "t", false));
        Assert.Null(timers.Add(time.Now.AddHours(1), "t", false));
    }

    // ---- the rest ----

    [Fact]
    public void Recent_talk_keeps_eight_for_an_hour()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        for (var i = 0; i < 12; i++) talk.Add("r" + i, "done", "App", "Title");
        Assert.Equal(8, talk.All.Count);
        Assert.Equal((12, "r11"), (talk.All[^1].Id, talk.All[^1].Request));
        time.Advance(TimeSpan.FromMinutes(61));
        talk.Add("new", "done", "", "");
        Assert.Equal("new", talk.Now().Single().Request);
    }

    // ---- the last jobs ----

    private static Work Job(RecentTalk talk, VirtualTime time, string request, int entered = 0, Ending ending = Ending.Done) =>
        new(talk.Add(request, "done", "App", "Title").Id, time.Now, request, ending) { Put = entered == 0 ? [] : [("Name", ["a", "b"], entered)], Places = [("App", "Title", "", 100)] };

    private static string[] For(RecentTalk talk, string words) => [.. talk.For(words).Select(w => w.Request)];

    [Fact]
    public void Three_jobs_are_kept_for_an_hour()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        for (var i = 0; i < 5; i++) talk.Keep(Job(talk, time, "job " + i, entered: 9 - i));
        // The newest, and the newest with much in it: that is the same one here.
        Assert.Equal(["job 4"], For(talk, "and again"));
        time.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(["job 4"], For(talk, "and again"));
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Empty(For(talk, "and again"));
        // They do not wait in memory for the next request either.
        Assert.NotEmpty(talk.All);
        talk.Fade();
        Assert.Empty(talk.All);
        Assert.Null(talk.Last());
    }

    [Fact]
    public void A_big_job_is_found_behind_small_ones()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        talk.Keep(Job(talk, time, "enter the vendors", entered: 12));
        talk.Keep(Job(talk, time, "what is the capital of peru"));
        Assert.Equal(["enter the vendors", "what is the capital of peru"], For(talk, "add one more"));
        talk.Keep(Job(talk, time, "enter the members", entered: 4));
        Assert.Equal(["enter the members"], For(talk, "add one more"));
        Assert.Equal("enter the members", talk.Last()!.Request);
    }

    [Fact]
    public void Words_on_their_own_get_a_job_only_right_after_much_work_or_a_question()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        Assert.Empty(For(talk, "and again"));
        const string own = "what is the capital of peru";
        // A small job is told by its line.
        talk.Keep(Job(talk, time, "sum up this page"));
        Assert.Empty(For(talk, own));
        Assert.Equal(["sum up this page"], For(talk, "do that again"));
        talk.Keep(Job(talk, time, "enter the vendors", entered: 12));
        talk.Keep(Job(talk, time, "who wrote it"));
        // "Eastgate is missing", "add Eastgate, Utah": for ten minutes no word list is needed.
        Assert.Equal(["enter the vendors"], For(talk, own));
        Assert.Equal(["enter the vendors", "who wrote it"], For(talk, "do that again"));
        time.Advance(TimeSpan.FromMinutes(11));
        Assert.Empty(For(talk, own));
        Assert.NotEmpty(For(talk, "add one more"));
        talk.Keep(Job(talk, time, "delete the old mails", ending: Ending.Stopped));
        Assert.Equal(["enter the vendors", "delete the old mails"], For(talk, own));
        time.Advance(TimeSpan.FromMinutes(11));
        talk.Add("book it", "said: Which day?", "App", "Title", "**Which day?**");
        Assert.NotEmpty(For(talk, "tuesday"));
        // A question mark somewhere is no question.
        talk.Add("find it", "x", "App", "Title", "See [this](https://x.example/a?b=1).");
        Assert.Empty(For(talk, "tuesday"));
        talk.Add("book it", "said: Which day?", "App", "Title", "Which day?");
        time.Advance(TimeSpan.FromMinutes(4));
        Assert.Empty(For(talk, "tuesday"));
    }

    [Fact]
    public void Small_questions_do_not_push_out_what_is_unfinished_or_big()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        talk.Keep(Job(talk, time, "half", ending: Ending.Stopped)); talk.Keep(Job(talk, time, "big", entered: 40));
        for (var i = 0; i < 5; i++) talk.Keep(Job(talk, time, "q" + i));
        Assert.Equal("half", talk.Unfinished()!.Request);
        Assert.Equal(["big", "q4"], For(talk, "do that again"));
        // Only when all are worth keeping does the oldest go.
        talk.Keep(Job(talk, time, "big 2", entered: 40)); talk.Keep(Job(talk, time, "big 3", entered: 40));
        Assert.Null(talk.Unfinished());
    }

    [Fact]
    public void A_job_that_went_on_is_still_the_one_that_another_came_after()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        talk.Keep(Job(talk, time, "vendors", ending: Ending.Stopped)); var first = talk.Last()!;
        talk.Keep(Job(talk, time, "also active") with { After = [first.Id] });
        talk.Keep(Job(talk, time, "vendors, all"), first.Id);
        var child = talk.For("do that again").Concat(talk.Of([1, 2, 3])).First(w => w.Request == "also active");
        Assert.Equal("vendors, all", talk.Of(child.After).Single().Request);
    }

    [Fact]
    public void The_newest_job_that_stopped_is_known_until_it_went_on()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        talk.Keep(Job(talk, time, "a", ending: Ending.Paused)); talk.Keep(Job(talk, time, "b", ending: Ending.Declined)); talk.Keep(Job(talk, time, "c"));
        var left = talk.Unfinished()!;
        Assert.Equal("a", left.Request);
        talk.Keep(Job(talk, time, "a"), left.Id);
        Assert.Null(talk.Unfinished());
        // It took the place of the first half, so nothing else had to go.
        Assert.Equal("a", talk.Last()!.Request);
        talk.Keep(Job(talk, time, "d", ending: Ending.Failed)); talk.Keep(Job(talk, time, "e", ending: Ending.Stopped));
        Assert.Equal("e", talk.Unfinished()!.Request);
        time.Advance(TimeSpan.FromMinutes(61));
        Assert.Null(talk.Unfinished());
    }

    [Fact]
    public void What_is_forgotten_does_not_come_back()
    {
        var time = new VirtualTime(); var talk = new RecentTalk(time);
        talk.Keep(Job(talk, time, "enter the vendors", entered: 12));
        var era = talk.Era;
        talk.Clear();
        Assert.Empty(talk.All);
        Assert.Null(talk.Last());
        talk.Since(era, () => talk.Keep(Job(talk, time, "began before that")));
        Assert.Null(talk.Last());
        talk.Since(talk.Era, () => talk.Keep(Job(talk, time, "began after it")));
        Assert.Equal("began after it", talk.Last()!.Request);
    }

    [Fact]
    public async Task The_mailbox_runs_everything_once_one_at_a_time_and_survives_errors()
    {
        var box = new Mailbox("test"); int inside = 0, most = 0, n = 0;
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 500; i++)
                box.Post(() => { most = Math.Max(most, ++inside); n++; if (n % 100 == 0) { inside--; throw new InvalidOperationException(); } inside--; });
        })));
        var done = new TaskCompletionSource(); box.Post(done.SetResult); await done.Task.WaitAsync(Speed.Enough);
        Assert.Equal((4000, 1), (n, most));
        var order = new List<int>();
        box.Post(() => { box.Post(() => order.Add(2)); order.Add(1); });
        Assert.Equal([1, 2], order);
    }

    [Fact]
    public void Cut_never_halves_a_character()
    {
        Assert.Equal("abc", Words.Cut("abc", 3));
        Assert.Equal("ab…", Words.Cut("abcd", 3));
        Assert.DoesNotContain(Words.Cut("ab😀😀", 4), char.IsHighSurrogate);
    }
}
