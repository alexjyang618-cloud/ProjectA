using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What stays of a request once it is over, and who gets to see it.</summary>
public class MemoryTests
{
    private const string Long = "enter every vendor from my notes into the desk";

    private static Work Last(Rig rig) => rig.Conductor.Recent.Last() ?? throw new InvalidOperationException("no job was kept");

    [Fact]
    public async Task A_job_is_kept_with_where_it_was_and_what_it_found()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Screens.Editor() with { Url = "https://desk.example/list" };
        rig.Pc.OnStep = (s, _) => s switch { Step.Find => StepResult.Did("found 1 file", "C:\\vendors.txt"), Step.Open => StepResult.Did("opened vendors.txt"), Step.Click { N: 3 } => StepResult.Miss("that control is gone"), _ => StepResult.Did("ok") };
        rig.Brain.Then(new Step.Find("vendors")).Then(new Step.Open("vendors.txt"), new Step.Note("row 3 has no state"), new Step.Click(3, "Cancel"))
            .Then(new Step.Ask("Which desk?")).Then(new Step.Click(1, "Save"), new Step.Say("All are in."), new Step.Done());
        rig.Speak(Long);
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak("the big one");
        await rig.Until(() => !rig.Conductor.Busy);
        var work = Last(rig);
        Assert.Equal((Long, Ending.Done, "", "All are in.", Tier.Quick, rig.Conductor.Recent.All[^1].Id), (work.Request, work.Ending, work.Why, work.Said, work.Tier, work.Id));
        Assert.Equal([("Which desk?", "the big one")], work.Answers);
        Assert.Equal([("Notepad", "notes.txt", "https://desk.example/list", 100L)], work.Places);
        Assert.Equal(["found 1 file", "opened vendors.txt"], work.Other);
        Assert.Equal(["did not work: that control is gone"], work.Missed);
        Assert.Equal(["note: row 3 has no state"], work.Notes);
        Assert.Equal("C:\\vendors.txt", work.Data?.Text);
    }

    private static string[] Put(Work w) => [.. w.Put.Select(p => $"{p.Into} x{p.Count}: {string.Join(" | ", p.Values)}")];

    [Fact]
    public async Task What_was_typed_is_kept_by_field_and_clicks_are_counted()
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (s, _) => s is Step.Type { Text: "Nope" } ? StepResult.Miss("that field is gone") : StepResult.Did("ok");
        rig.Brain.Then(new Step.Type(2, "Acme"), new Step.Type(4, "Texas\n"), new Step.Click(2, "Name"), new Step.Click(1, "Save"), new Step.Look())
            .Then(new Step.Type(2, "Borealis"), new Step.Type(4, "Ohio"), new Step.Click(1, "Save"), new Step.Type(null, "and a line"), new Step.Click(3, "Cancel"), new Step.Type(2, "Nope")).Then(new Step.Done());
        await rig.Ask(Long);
        // What did not work was not entered, and a click into a field is no button.
        Assert.Equal(["Name x2: Acme | Borealis", "Search x2: Texas | Ohio", " x1: and a line"], Put(Last(rig)));
        Assert.Equal([("Save", 2), ("Cancel", 1)], Last(rig).Clicked);
        Assert.True(Last(rig).Big);
    }

    [Fact]
    public async Task Card_numbers_and_keys_that_were_typed_are_not_kept()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Screens.Of("Shop", "shop.exe", 5, "Pay", ("field", "Card number"), ("field", "Name"), ("textarea", "Comment"));
        rig.Brain.Then(new Step.Type(1, "12 34"), new Step.Type(2, "Alex Kim"), new Step.Type(3, "4111 1111 1111 1111"), new Step.Done());
        await rig.Ask(Long);
        Assert.Equal(["Card number x1: (filled in)", "Name x1: Alex Kim", "Comment x1: (filled in)"], Put(Last(rig)));
    }

    [Fact]
    public void A_long_list_keeps_its_beginning_and_its_end()
    {
        var on = Screens.Editor();
        var tally = new Tally();
        for (var i = 1; i <= 85; i++) tally = tally.With(new Step.Type(2, $"v{i} " + new string('x', 700)), on.Find(2), on).With(new Step.Click(1), on.Find(1), on).With(new Step.Click(1), new Control(9, "row", "Row " + i, default), on);
        var (_, values, count) = Assert.Single(tally.Put);
        Assert.Equal((85, 30), (count, values.Count));
        Assert.Equal(["v1", "v5", "v61", "v85"], new[] { 0, 4, 5, 29 }.Select(i => values[i].Split(' ')[0]));
        Assert.All(values, v => Assert.InRange(v.Length, 1, 60));
        // The rows are different ones each time. The button is still there.
        Assert.Contains(("Save", 85), tally.Clicked);
        Assert.Equal(20, tally.Clicked.Count);
        // One letter in one field is kept nearly whole.
        Assert.Equal(600, new Tally().With(new Step.Type(2, new string('x', 700)), on.Find(2), on).Put[0].Values[0].Length);
    }

    [Fact]
    public void Cells_are_told_by_column_and_a_choice_belongs_to_its_list()
    {
        var sheet = Screens.Of("Excel", "excel.exe", 5, "a.xlsx", ("field", "A6"), ("field", "B6"), ("field", "A7"), ("popup", "Office"), ("listitem", "Boston"));
        var tally = new Tally();
        foreach (var (n, text) in new[] { (1, "Taxi"), (2, "120"), (3, "Bus") }) tally = tally.With(new Step.Type(n, text), sheet.Find(n), sheet);
        foreach (var n in new[] { 4, 5, 5 }) tally = tally.With(new Step.Click(n), sheet.Find(n), sheet);
        Assert.Equal(["column A: A6: Taxi | A7: Bus", "column B: B6: 120", "Office: Boston"], tally.Put.Select(p => $"{p.Into}: {string.Join(" | ", p.Values)}"));
        // Without an open list it is a row that was clicked.
        Assert.Equal([("Office", 1), ("Boston", 1)], tally.Clicked);
        tally = tally.With(new Step.Pick(4, "Berlin"), sheet.Find(4), sheet).With(new Step.Check(9, "Laptop"), null, sheet).With(new Step.Check(9, "Laptop", false), null, sheet).With(new Step.Check(9, "Laptop", false), null, sheet);
        Assert.Equal(["Boston", "Berlin"], tally.Put[^1].Values);
        Assert.Equal([("Laptop on", 1), ("Laptop off", 2)], tally.Clicked.Skip(2));
        // A message that was typed is only sent once Enter was pressed, and that must not get lost.
        tally = tally.With(new Step.Key(["ctrl", "a"]), null, sheet).With(new Step.Key(["enter"]), null, sheet);
        Assert.Equal(("Enter key", 1), tally.Clicked[^1]);
    }

    /// <summary>"Keep going" and "and also ..." both take over what was entered, so the record is that of the whole job.</summary>
    [Theory]
    [InlineData("keep going")]
    [InlineData("and also Cedar from Utah")]
    public async Task A_job_in_two_halves_is_kept_whole(string more)
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Type(2, "Acme"), new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak(Long);
        await rig.Until(() => rig.Pc.Did.Count == 2);
        if (more == "keep going") { rig.Keys.Esc(); await rig.Until(() => !rig.Conductor.Busy); }
        rig.Brain.Then(new Step.Type(2, "Borealis"), new Step.Click(1, "Save"), new Step.Done());
        rig.Speak(more);
        await rig.Until(() => rig.Pc.Did.Count == 4 && !rig.Conductor.Busy);
        Assert.Equal(["Name x2: Acme | Borealis"], Put(Last(rig)));
        Assert.Equal([("Save", 2)], Last(rig).Clicked);
        Assert.Equal(Ending.Done, Last(rig).Ending);
        Assert.Single(rig.Conductor.Recent.For("and again", ScreenState.None));
        Assert.Null(rig.Conductor.Recent.Unfinished());
    }

    [Fact]
    public async Task Only_what_claude_worked_on_is_a_job()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        for (var i = 20; i < 26; i++) await rig.Ask("volume " + i);
        Assert.Equal(Long, Last(rig).Request);
        rig.Brain.Then(new Step.Done());
        await rig.Ask("and add one more for me");
        Assert.Equal([Long], rig.Prompt.Turns[^1].Works.Select(w => w.Request));
    }

    [Fact]
    public async Task A_request_of_its_own_is_told_nothing_of_the_job_before()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        rig.Pc.Screen = Screens.Of("Spotify", "spotify.exe", 777, "Spotify", ("button", "Play"));
        rig.Brain.Then(new Step.Say("Lima."), new Step.Done());
        await rig.Ask("what is the capital of peru");
        Assert.Empty(rig.Prompt.Turns[^1].Works);
    }

    /// <summary>What comes on top of a running request does not make it a follow-up to the job before that.</summary>
    [Fact]
    public async Task Words_added_to_a_request_bring_no_older_job()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        rig.Pc.Screen = Screens.Of("Spotify", "spotify.exe", 777, "Spotify", ("button", "Play"));
        rig.Brain.Then(new Step.Click(1, "Play"), new TaskCompletionSource().Task).Then(new Step.Done());
        rig.Speak("find something calm for the evening");
        await rig.Until(() => rig.Pc.Did.Count == 2);
        rig.Speak("and also make it quieter in here");
        await rig.Until(() => rig.Prompt.Turns.Count == 3 && !rig.Conductor.Busy);
        Assert.Empty(rig.Prompt.Turns[2].Works);
    }

    [Fact]
    public async Task A_stop_in_the_middle_of_a_step_is_noted()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(new Step.Click(1, "Save"));
        rig.Speak(Long);
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal((Ending.Stopped, "the owner stopped it"), (Last(rig).Ending, Last(rig).Why));
        Assert.StartsWith("stopped in the middle of: Clicking", Assert.Single(Last(rig).Missed));
        Assert.EndsWith("so that may be half done", Last(rig).Facts[^1]);
    }

    [Fact]
    public async Task Keys_and_passwords_that_a_step_found_are_not_kept()
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (_, _) => StepResult.Did("read the clipboard", "password: hunter2");
        rig.Brain.Then(new Step.Clipboard()).Then(new Step.Say("A password."), new Step.Done());
        await rig.Ask("what did i copy just now");
        Assert.Null(Last(rig).Data);
    }

    [Theory]
    [InlineData("forget what you did")]
    [InlineData("Forget everything you just did.")]
    [InlineData("please forget the last job")]
    [InlineData("forget your last jobs")]
    [InlineData("forget what we did")]
    [InlineData("forget this conversation")]
    public async Task Forget_what_you_did_clears_the_jobs_and_nothing_else(string words)
    {
        using var rig = new Rig();
        rig.Conductor.Facts.Remember("my sister is Anna");
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Say("Saved."), new Step.Done());
        await rig.Ask(Long);
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now.Line.StartsWith("Okay, I forgot") && !rig.Conductor.Busy);
        Assert.Null(rig.Conductor.Recent.Last());
        Assert.Empty(rig.Conductor.Recent.All);
        Assert.Single(rig.Conductor.Facts.All);
        rig.Brain.Then(new Step.Done());
        await rig.Ask("and add one more for me");
        Assert.Empty(rig.Prompt.Turns[^1].Works);
        Assert.Empty(rig.Prompt.Turns[^1].Recent);
    }

    [Theory]
    [InlineData("forget it")]
    [InlineData("forget that my car is blue")]
    [InlineData("forget everything")]
    [InlineData("forget my last address")]
    [InlineData("forget the last thing i told you")]
    [InlineData("forget what i said about dana")]
    public void Forgetting_a_fact_is_something_else(string words) =>
        Assert.NotEqual(InstantAct.ForgetJobs, new Router(() => [], null, new RecentTalk(new VirtualTime()), new VirtualTime()).Match(words, ScreenState.None)?.Act ?? InstantAct.None);

    /// <summary>"Forget ..." takes back what runs, and then that is forgotten too.</summary>
    [Fact]
    public async Task A_job_that_runs_is_stopped_and_forgotten_as_well()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak(Long);
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("forget what you did");
        await rig.Until(() => rig.Stage.Now.Line.StartsWith("Okay, I forgot") && !rig.Conductor.Busy);
        Assert.Null(rig.Conductor.Recent.Last());
        Assert.Empty(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task After_an_hour_and_when_cue_closes_nothing_is_left()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        rig.Time.Advance(TimeSpan.FromMinutes(30));
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long + " again");
        rig.Time.Advance(TimeSpan.FromMinutes(31));
        await rig.Conductor.SettledAsync();
        Assert.Equal([Long + " again"], rig.Conductor.Recent.All.Select(e => e.Request));
        rig.Conductor.Dispose();
        await rig.Conductor.SettledAsync();
        Assert.Empty(rig.Conductor.Recent.All);
        Assert.Null(rig.Conductor.Recent.Last());
    }
}
