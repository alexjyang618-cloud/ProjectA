using Cue.Core.Claude;
using Cue.Core.Session;
using Cue.Core.Tests.Session;

namespace Cue.Core.Tests.KeptFiles;

/// <summary>Facts, timers and the usage: nothing of them gets lost because a file was broken or held for a moment.</summary>
public sealed class KeptFilesTests : IDisposable
{
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(30), Never = TimeSpan.FromHours(1);
    private readonly DataFolders folders;
    private readonly VirtualTime time = new();
    private readonly string facts, timers;

    public KeptFilesTests()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
        folders = new(folder, folder);
        Directory.CreateDirectory(folder);
        (facts, timers) = (Path.Combine(folder, "facts.json"), Path.Combine(folder, "timers.json"));
    }

    public void Dispose() => Directory.Delete(folders.Roaming, true);

    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    private static async Task Until(Func<bool> done) { for (var n = 0; n < 500 && !done(); n++) await Task.Delay(20); Assert.True(done()); }
    private FactBook Book(TimeSpan? again = null) => new(folders, time, again ?? Never);
    private FactBook Filled(params string[] texts) { var b = Book(); foreach (var t in texts) Assert.True(b.Remember(t).Ok); return b; }

    [Fact]
    public void Facts_in_a_file_that_was_held_at_the_start_are_not_written_over()
    {
        Filled("My sister is Anna", "I take the 8:10 train", "My car is blue");
        File.Delete(facts + ".bak");
        FactBook book;
        using (Hold(facts))
        {
            book = Book();
            Assert.Empty(book.All);
            Assert.True(book.Remember("I like tea").Ok);
            Assert.Equal(["I like tea"], book.Texts);
        }
        Assert.True(book.Remember("I drink it black").Ok);
        string[] all = ["My sister is Anna", "I take the 8:10 train", "My car is blue", "I like tea", "I drink it black"];
        Assert.Equal(all, book.Texts);
        Assert.Equal(all, Book().Texts);
    }

    [Fact]
    public async Task A_held_file_is_read_later_by_itself()
    {
        Filled("My sister is Anna");
        FactBook book;
        var told = 0;
        using (Hold(facts)) { book = Book(Soon); book.Changed += () => told++; Assert.True(book.Remember("I like tea").Ok); }
        await Until(() => book.All.Count == 2 && told >= 2);
        Assert.Equal(["My sister is Anna", "I like tea"], Book().Texts);
    }

    [Fact]
    public void Forgetting_looks_into_the_file_first_and_counts_for_it()
    {
        Filled("My sister is Anna", "My car is blue");
        File.Delete(facts + ".bak");
        FactBook book;
        using (Hold(facts)) book = Book();
        Assert.True(book.Forget("my sister").Ok);
        Assert.Equal(["My car is blue"], Book().Texts);
    }

    [Fact]
    public void What_was_taken_away_while_the_file_was_held_does_not_come_back()
    {
        Filled("One is one", "Two is two", "Three is three");           // the .bak has the first two
        FactBook book;
        using (Hold(facts))
        {
            book = Book();
            Assert.Equal(["One is one", "Two is two"], book.Texts);
            Assert.True(book.Forget("one").Ok);
        }
        book.Remember("Four is four");
        Assert.Equal(["Two is two", "Three is three", "Four is four"], Book().Texts);
    }

    [Fact]
    public void A_broken_file_gives_the_version_before_and_is_never_the_version_before()
    {
        Filled("My sister is Anna", "My car is blue");
        File.WriteAllText(facts, "\0\0\0\0\0\0");
        var book = Book();
        Assert.Equal(["My sister is Anna"], book.Texts);
        Assert.True(File.Exists(facts + ".broken"));
        book.Remember("I like tea");
        Assert.Contains("Anna", File.ReadAllText(facts + ".bak"));
        Assert.Equal(["My sister is Anna", "I like tea"], Book().Texts);
    }

    [Fact]
    public void One_broken_entry_costs_only_itself()
    {
        File.WriteAllText(facts, """[{ "text": "My sister is Anna", "at": "2026-12-01T10:00:00" }, { "text": 5 }, 7, null, { "text": "I like tea", "at": "2026-12-02T10:00:00" }]""");
        Assert.Equal(["My sister is Anna", "I like tea"], Book().Texts);
        Assert.True(File.Exists(facts + ".broken"));
    }

    [Fact]
    public void Writing_the_same_again_keeps_the_version_before()
    {
        SmallFile.Write(facts, ["a"]); SmallFile.Write(facts, ["a", "b"]); SmallFile.Write(facts, ["a", "b"]);
        Assert.Equal(["a"], SmallFile.Read<string>(facts + ".bak"));
    }

    [Fact]
    public void Timers_in_a_file_that_was_held_are_kept()
    {
        using (var first = new Timers(folders, time, time)) { first.Add(time.Now.AddHours(1), "Pasta", false); first.Add(time.Now.AddHours(2), "Call Mia", true); }
        File.Delete(timers + ".bak");
        Timers late;
        using (Hold(timers)) late = new Timers(folders, time, time);
        late.Add(time.Now.AddHours(3), "Water", true);
        late.Dispose();
        using var again = new Timers(folders, time, time);
        Assert.Equal(["Pasta", "Call Mia", "Water"], again.All.Select(t => t.Label));
    }

    [Fact]
    public void Timers_in_a_file_that_was_held_outlive_the_second_change_too()
    {
        using (var first = new Timers(folders, time, time)) { first.Add(time.Now.AddHours(1), "Pasta", false); first.Add(time.Now.AddHours(2), "Call Mia", true); }
        Timers late;
        using (Hold(timers)) late = new Timers(folders, time, time);           // the .bak has only the first
        late.Add(time.Now.AddHours(3), "Water", true);
        late.Add(time.Now.AddHours(4), "Tea", true);
        Assert.Equal(["Pasta", "Call Mia", "Water", "Tea"], late.All.Select(t => t.Label));
        Assert.Equal(4, late.All.Select(t => t.Id).Distinct().Count());
        late.Dispose();
        using var again = new Timers(folders, time, time);
        Assert.Equal(["Pasta", "Call Mia", "Water", "Tea"], again.All.Select(t => t.Label));
    }

    [Fact]
    public void A_reminder_in_a_file_that_was_held_rings_without_another_change()
    {
        using (var first = new Timers(folders, time, time)) first.Add(time.Now.AddMinutes(10), "Call Mia", true);
        Timers late;
        using (Hold(timers)) late = new Timers(folders, time, time);
        using (late)
        {
            var rang = new List<string>();
            late.Rang += (t, _) => rang.Add(t.Label);
            late.Start(TimeSpan.Zero);
            for (var n = 0; n < 50; n++) time.Advance(TimeSpan.FromSeconds(15));
            Assert.Equal(["Call Mia"], rang);
        }
    }

    [Fact]
    public void Routines_in_a_file_that_was_held_are_kept_and_what_was_deleted_stays_deleted()
    {
        var first = new RoutineBook(folders, time);
        first.Save("One", ["mute"]); first.Save("Two", ["mute"]); first.Save("Three", ["mute"]);     // the .bak has the first two
        RoutineBook late;
        using (Hold(Path.Combine(folders.Roaming, "routines.json"))) late = new RoutineBook(folders, time);
        Assert.Null(late.Remove("One"));
        Assert.Null(late.Save("Two", ["volume 20"]));
        Assert.Null(late.Save("Four", ["mute"]));
        var again = new RoutineBook(folders, time);
        Assert.Equal(["Four", "Three", "Two"], again.All.Select(r => r.Name).Order());
        Assert.Equal(["volume 20"], again.Get("Two")!.Steps);
    }

    [Fact]
    public void Names_in_a_file_that_was_held_are_kept()
    {
        var first = new NameBook(folders, time);
        first.Yes("via", "Dia"); first.Yes("clawed", "Claude");
        NameBook late;
        using (Hold(Path.Combine(folders.Roaming, "names.json"))) late = new NameBook(folders, time);
        late.Yes("spot if i", "Spotify"); late.Yes("via", "Dia");
        var again = new NameBook(folders, time);
        Assert.Equal(["clawed", "spot if i", "via"], again.All.Select(p => p.Heard).Order());
        Assert.Equal(2, again.Of("via")!.Times);
    }

    // ---- forgetting ----

    [Theory]
    [InlineData("everything about my sister", 1)]
    [InlineData("everything you know about my sister", 1)]
    [InlineData("all the things I told you about my sister", 1)]
    [InlineData("anything about Anna", 1)]
    [InlineData("everything", 3)]
    [InlineData("Everything.", 3)]
    [InlineData("all facts", 3)]
    [InlineData("everything about me", 3)]
    [InlineData("all you know about me", 3)]
    [InlineData("everything that you know", 3)]
    [InlineData("everything about my brother", 0)]
    [InlineData("all of that", 0)]
    [InlineData("everything about it", 0)]
    [InlineData("what I told you", 0)]
    [InlineData("the thing", 0)]
    public void Forgetting_everything_about_one_thing(string about, int gone)
    {
        var book = Filled("My sister is Anna", "My car is blue", "I like tea");
        Assert.Equal(gone > 0, book.Forget(about).Ok);
        Assert.Equal(3 - gone, book.All.Count);
    }

    [Fact]
    public void What_was_forgotten_can_be_brought_back_for_five_minutes()
    {
        var book = Filled("My sister is Anna", "My car is blue", "I like tea");
        Assert.Equal(0, book.Restore());
        book.Forget("everything");
        time.Advance(TimeSpan.FromMinutes(1));
        book.Remember("I like coffee");
        Assert.Equal(3, book.Restore());
        string[] all = ["My sister is Anna", "My car is blue", "I like tea", "I like coffee"];
        Assert.Equal(all.Order(), Book().Texts.Order());
        Assert.Equal(0, book.Restore());
        book.Forget("tea");
        time.Advance(TimeSpan.FromMinutes(6));
        Assert.Null(book.Forgot);
        Assert.Equal(0, book.Restore());
    }

    [Fact]
    public async Task Undo_that_brings_facts_back_only_right_after_they_went()
    {
        using var rig = new Rig();
        rig.Conductor.Facts.Remember("My sister is Anna");
        rig.Conductor.Facts.Remember("My car is blue");
        rig.Brain.Then(new Step.Forget("everything"), new Step.Done());
        await rig.Ask("forget everything you know about me");
        Assert.Empty(rig.Conductor.Facts.All);
        await rig.Ask("undo that");
        Assert.Equal(2, rig.Conductor.Facts.All.Count);
        Assert.Equal("Okay, I know all 2 things again.", rig.Stage.Now.Line);

        rig.Brain.Then(new Step.Forget("sister"), new Step.Done());
        await rig.Ask("forget my sister");
        await rig.Ask("volume 30");
        rig.Brain.Then(new Step.Say("Which one?"), new Step.Done());
        await rig.Ask("undo that");
        Assert.Single(rig.Conductor.Facts.All);
    }

    [Fact]
    public void The_question_says_how_many()
    {
        var safety = new Cue.Core.Language.Safety { Known = () => 14 };
        Assert.Equal("Forget all 14 things I know about you?", safety.Check(new Step.Forget("everything"), ScreenState.None, null, "forget everything", new()).What);
        safety.Known = () => 1;
        Assert.Equal(Ruling.Ask, safety.Check(new Step.Forget("everything"), ScreenState.None, null, "forget everything", new()).Ruling);
        // Then the answer is that there is nothing, and a question would be odd.
        safety.Known = () => 0;
        Assert.Equal(Ruling.Allow, safety.Check(new Step.Forget("everything"), ScreenState.None, null, "forget everything", new()).Ruling);
    }

    // ---- the calculator ----

    [Theory]
    [InlineData("sum(450,300,125)", "875")]
    [InlineData("SUM (450,300,125)", "875")]
    [InlineData("sum($450,$300,$125)", "875")]
    [InlineData("avg(100,200,300)", "200")]
    [InlineData("max(100,250)", "250")]
    [InlineData("min(100,250) + 1,200", "1,300")]
    [InlineData("sum(4500,300)", "4,800")]
    [InlineData("sum(1, 200)", "201")]
    [InlineData("sum(1,200, 300)", "1,500")]
    [InlineData("sum(1,200.50, 300)", "1,500.5")]
    [InlineData("sum(1,200; 300)", "1,500")]
    [InlineData("sum((1,200 + 300), 100)", "1,600")]
    [InlineData("sum(max(100,200),300)", "500")]
    [InlineData("1,200 + 300", "1,500")]
    [InlineData("(1,200 + 300) * 2", "3,000")]
    [InlineData("1,234,567 - 67", "1,234,500")]
    [InlineData("sqrt(1,600)", "40")]
    [InlineData("round(1,234.5)", "1,235")]
    [InlineData("round(2.345, 2)", "2.35")]
    [InlineData("1200,300 + 5", null)]
    [InlineData("sum(1,2))", null)]
    public void Commas(string sum, string? result) => Assert.Equal(result, Calculator.Solve(sum));

    // ---- usage ----

    private UsageLedger Ledger() => new(folders, time);
    private string Usage => Path.Combine(folders.Local, "usage.json");
    private static TurnUsage Turn => new("haiku", 10, 100, 20, 30, 0.01, 500, 800);

    [Theory]
    [InlineData("""{ "version": 1, "days": [{ "day": "DAY" }, { "day": "DAY", "lines": null }, null, 5, { "lines": [] }, { "day": "DAY", "lines": [null, 3, { "model": null }, { "model": "x", "tier": "Unheard" }, { "model": "haiku", "tier": "Quick", "requests": 2, "turns": 2 }] }] }""", 2)]
    [InlineData("""{ "version": 7, "days": [{ "day": "DAY", "lines": [{ "model": "haiku", "tier": "Quick", "requests": 4 }] }] }""", 4)]
    [InlineData("""{ "version": 1 }""", 0)]
    [InlineData("""{ "version": 1, "days": {} }""", 0)]
    [InlineData("[]", 0)]
    [InlineData("null", 0)]
    [InlineData("", 0)]
    public void A_usage_file_with_holes_never_stops_the_start(string json, int requests)
    {
        File.WriteAllText(Usage, json.Replace("DAY", time.Now.ToString("yyyy-MM-dd")));
        var ledger = Ledger();
        Assert.Equal(requests, ledger.Today.Requests);
        ledger.Add(Tier.Quick, Turn, true);
        ledger.Flush();
        Assert.Equal(requests + 1, Ledger().Today.Requests);
    }

    [Fact]
    public void Usage_in_a_file_that_was_held_is_added()
    {
        var first = Ledger();
        first.Add(Tier.Quick, Turn, true); first.Add(Tier.Smart, Turn with { Model = "sonnet" }, true);
        first.Flush();
        UsageLedger ledger;
        using (Hold(Usage))
        {
            ledger = Ledger();
            ledger.Add(Tier.Quick, Turn, true);
            ledger.Flush();
        }
        Assert.Equal(1, ledger.Today.Requests);
        ledger.Flush();
        Assert.Equal((3, 0.03), (ledger.Today.Requests, Math.Round(ledger.Today.Dollars, 6)));
        Assert.Equal(3, Ledger().Today.Requests);
    }
}
