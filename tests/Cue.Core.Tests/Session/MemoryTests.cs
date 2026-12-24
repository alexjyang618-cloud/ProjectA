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
        Assert.Equal([("Enter key", 1), ("Save", 2), ("Cancel", 1)], Last(rig).Clicked);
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

    /// <summary>What <see cref="Rounds"/> knows of a sheet, a choice and a message, as a later request gets it.</summary>
    [Fact]
    public void Cells_are_told_by_column_and_the_enter_that_sent_a_message_is_kept()
    {
        var sheet = Screens.Of("Excel", "excel.exe", 5, "a.xlsx", ("field", "A6"), ("field", "B6"), ("field", "A7"), ("popup", "Office"), ("checkbox", "Laptop"));
        var rounds = new Rounds();
        foreach (var step in (Step[])[new Step.Type(1, "Taxi"), new Step.Type(2, "120"), new Step.Type(3, "Bus"), new Step.Pick(4, "Berlin"), new Step.Check(5), new Step.Key(["ctrl", "a"]), new Step.Key(["enter"])])
            rounds.Did(step, step switch { Step.Type t => sheet.Find(t.N ?? 0), Step.Pick p => sheet.Find(p.N), Step.Check c => sheet.Find(c.N), _ => null }, Effect.Small, sheet);
        Assert.Equal(["column A: A6: Taxi | A7: Bus", "column B: B6: 120", "Office: Berlin", "Laptop: on"], rounds.Entered.Fields.Select(f => $"{f.Field}: {string.Join(" | ", f.Values)}"));
        Assert.Equal([new("Enter key", 1)], rounds.Entered.Clicks);
        // In a form the same name is a question.
        var form = Screens.Of("Survey", "survey.exe", 6, "Survey", ("field", "Q1"), ("field", "Q2"));
        rounds = new Rounds();
        foreach (var n in new[] { 1, 2 }) rounds.Did(new Step.Type(n, "yes " + n), form.Find(n), Effect.Small, form);
        Assert.Equal(["Q1", "Q2"], rounds.Entered.Fields.Select(f => f.Field));
    }

    [Theory]
    [InlineData("slack.exe", "textarea", 1)]
    [InlineData("desk.exe", "field", 1)]
    [InlineData("notepad.exe", "textarea", 0)]
    public void A_line_break_at_the_end_sends_where_enter_does(string exe, string role, int sent)
    {
        var on = Screens.Of("App", exe, 5, "x", (role, "Message Sam"));
        var rounds = new Rounds();
        rounds.Did(new Step.Type(1, "On my way\n"), on.Find(1), Effect.Large, on);
        Assert.Equal(sent, rounds.Entered.Clicks.Sum(c => c.Count));
    }

    /// <summary>The first note is most often the list that is worked through.</summary>
    [Fact]
    public async Task Of_many_notes_the_first_and_the_newest_are_kept()
    {
        using var rig = new Rig();
        rig.Brain.Then([.. Enumerable.Range(1, 40).Select(i => new Step.Note("n" + i + new string('x', i == 1 ? 2_000 : 0))), new Step.Click(1, "Save"), new Step.Done()]);
        await rig.Ask(Long);
        Assert.Equal(["n1x", "n34", "n40"], new[] { 0, 1, 7 }.Select(i => Last(rig).Notes[i][6..].TrimEnd('…')).Select(n => n.Length > 9 ? n[..3] : n));
        Assert.True(Last(rig).Facts[0].Length > 2_000);
        Assert.All(Last(rig).Notes, n => Assert.InRange(n.Length, 1, 300));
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
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        // What is entered is told once: as the ledger of this request, and not in the record of the first half as well.
        // It was stopped before anybody had looked at the form.
        Assert.Equal(["1. Acme -> Save (not confirmed)"], rig.Prompt.Turns[1].Entered);
        Assert.All(rig.Prompt.Turns[1].Works, w => Assert.Empty(w.Lines));
        await rig.Until(() => rig.Pc.Did.Count == 4 && !rig.Conductor.Busy);
        Assert.Equal(["Name x2: Acme | Borealis"], Put(Last(rig)));
        Assert.Equal([("Save", 2)], Last(rig).Clicked);
        Assert.Equal(["1. Acme -> Save (not confirmed)", "2. Borealis -> Save"], Last(rig).Lines);
        Assert.Equal(Ending.Done, Last(rig).Ending);
        Assert.Single(rig.Conductor.Recent.For("and again"));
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

    /// <summary>The key or the number goes, wherever it stands, and the words around it stay.</summary>
    [Fact]
    public async Task Keys_and_passwords_are_kept_nowhere()
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (s, _) => s is Step.Clipboard ? StepResult.Did("read the clipboard", "user alex, password: hunter2") : s is Step.Click { N: 3 } ? StepResult.Miss("no button for 4111 1111 1111 1111") : StepResult.Did("ok");
        rig.Brain.Then(new Step.Note("the card is 4111 1111 1111 1111, from Dana"), new Step.Ask("Is it 4111 1111 1111 1111?")).Then(new Step.Clipboard()).Then(new Step.Click(3, "Cancel"))
            .Then(new Step.Say("It says password: hunter2"), new Step.Done());
        rig.Speak("log me in at the shop, my password is swordfish");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak("no, 4111 1111 1111 1111");
        await rig.Until(() => !rig.Conductor.Busy);
        var w = Last(rig);
        Assert.Equal("log me in at the shop, my password is (filled in)", w.Request);
        Assert.Equal(["note: the card is (filled in), from Dana"], w.Notes);
        Assert.Equal([("Is it (filled in)?", "no, (filled in)")], w.Answers);
        Assert.Equal("user alex, password: (filled in)", w.Data?.Text);
        Assert.Equal("It says password: (filled in)", w.Said);
        var all = string.Join('\n', [w.Request, w.Why, w.Said, w.Data!.Value.Text, .. w.Notes, .. w.Missed, .. w.Facts, .. w.Other, .. w.Answers.Select(a => a.Question + a.Answer), .. rig.Conductor.Recent.All.Select(e => e.Request + e.Outcome)]);
        foreach (var secret in new[] { "4111", "hunter2", "swordfish" }) Assert.DoesNotContain(secret, all);
    }

    /// <summary>The first turn of a request that has nothing to do with the small job before it is the text of a request without any.</summary>
    [Fact]
    public async Task After_a_long_answer_another_question_in_the_same_window_costs_nothing_more()
    {
        using var rig = Real();
        rig.Pc.OnStep = (s, _) => s is Step.Find ? StepResult.Did("found files", string.Concat(Enumerable.Repeat("C:\\docs\\some file.txt\n", 80))) : StepResult.Did("ok");
        rig.Brain.Then(new Step.Find("x")).Then(new Step.Card(string.Concat(Enumerable.Repeat("The French Revolution began in 1789. ", 60))), new Step.Done());
        await rig.Ask("tell me about the french revolution");
        foreach (var words in new[] { "what is the capital of peru", "now play some jazz", "also what's the weather", "what time do they close" })
        {
            rig.Brain.Then(new Step.Done());
            await rig.Ask(words);
            var turn = rig.Prompt.Turns[^1];
            Assert.Empty(turn.Works);
            Assert.Equal(new Cue.Core.Language.Prompt().Turn(turn with { Works = [], Answers = [] }), new Cue.Core.Language.Prompt().Turn(turn));
        }
    }

    private static Rig Real() { var rig = new Rig(); rig.Safety.Real = new Cue.Core.Language.Safety(); return rig; }

    /// <summary>A box that is ticked in the empty form, and the owner named others.</summary>
    [Theory]
    [InlineData("add one more: Zoe Park, laptop and phone", true)]
    [InlineData("add one more: Zoe Park, laptop and a lunch card", false)]
    [InlineData("add one more: Zoe Park", false)]
    [InlineData("does it have a laptop", false)]
    public async Task A_box_that_is_on_and_was_not_named_is_told_once(string words, bool told)
    {
        using var rig = new Rig();
        var form = Screens.Of("Hire", "hire.exe", 5, "New hire", ("field", "Name"), ("checkbox", "Laptop"), ("checkbox", "Phone"), ("checkbox", "Lunch card"), ("checkbox", "Newsletter"), ("checkbox", "Active"), ("button", "Save"));
        rig.Pc.Screen = form with { Controls = [.. form.Controls.Select(c => c.Role == "checkbox" ? c with { On = c.N is 2 or 4 or 5 or 6 } : c)] };
        IReadOnlyList<string> on = ["on", "off"];
        rig.Conductor.Recent.Keep(new(rig.Conductor.Recent.Add("enter the list", "x", "", "").Id, rig.Time.Now, "enter the list") { Put = [("Name", ["Ann", "Bob"], 12), ("Laptop", on, 12), ("Phone", on, 12), ("Lunch card", on, 12), ("Active", ["on", "on"], 12)] });
        rig.Brain.Then(new Step.Read()).Then(new Step.Done());
        await rig.Ask(words);
        var hints = rig.Prompt.Turns.SelectMany(t => t.Done).Where(d => d.StartsWith("on already in this form")).ToList();
        Assert.Equal(told ? 1 : 0, hints.Count);
        // Not the newsletter: the list never touched it. And not what was on for everybody.
        if (told) Assert.Contains("name it: 4 \"Lunch card\". The", hints[0]);
    }

    /// <summary>"Also set them all to active" and "keep going": without the list before it nobody knows who "them" is.</summary>
    [Fact]
    public async Task A_follow_up_that_goes_on_keeps_what_it_followed()
    {
        using var rig = new Rig();
        var e = rig.Conductor.Recent.Add("enter the vendors", "x", "", "");
        rig.Conductor.Recent.Keep(new(e.Id, rig.Time.Now, "enter the vendors") { Put = [("Name", ["Acme"], 9)] });
        for (var i = 0; i < 2; i++)
        {
            rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
            var did = rig.Pc.Did.Count;
            rig.Speak(i == 0 ? "also set them all to active" : "keep going");
            await rig.Until(() => rig.Pc.Did.Count == did + 1);
            rig.Keys.Esc();
            await rig.Until(() => !rig.Conductor.Busy);
        }
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("keep going");
        await rig.Until(() => rig.Prompt.Turns.Count == 3 && !rig.Conductor.Busy);
        Assert.All(rig.Prompt.Turns, t => Assert.Equal("enter the vendors", t.Works[0].Request));
        Assert.Equal(["enter the vendors", "also set them all to active"], rig.Prompt.Turns[2].Works.Select(w => w.Request));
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
        // Asleep for a night: the timer has not moved, the clock on the wall has.
        rig.Time.Now = rig.Time.Now.AddHours(9);
        rig.Conductor.Woke();
        await rig.Conductor.SettledAsync();
        Assert.Empty(rig.Conductor.Recent.All);
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        rig.Conductor.Dispose();
        await rig.Conductor.SettledAsync();
        Assert.Empty(rig.Conductor.Recent.All);
        Assert.Null(rig.Conductor.Recent.Last());
    }
}
