using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What the runner does when the quick model stops halfway, slips, or writes something that is not quite a step.</summary>
public class HalfwayTests
{
    private const string Long = "please do the thing with the notes";

    private static ScreenState List() => Screens.Of("Mail", "mail.exe", 7, "Inbox", ("row", "Invoice"), ("row", "Lunch"), ("button", "Delete"), ("button", "Reply"));
    private static ScreenState Letter() => Screens.Of("Mail", "mail.exe", 7, "New message", ("field", "To"), ("field", "Subject"), ("textarea", "Message"), ("button", "Send"));
    private static ScreenState Tabs() => Screens.Of("Google Chrome", "chrome.exe", 9, "News", ("tab", "News"), ("tab", "Shop"), ("field", "Address and search bar")) with { Url = "https://news.example/" };

    [Fact]
    public async Task An_answer_that_stops_at_an_action_gets_one_more_turn()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Open("lease.pdf")).Then(new Step.Read()).Then(new Step.Say("Until May."), new Step.Done());
        await rig.Ask("until when does my lease run");
        Assert.Equal("Until May.", rig.Stage.Now.Line);
        Assert.Equal(3, rig.Prompt.Turns.Count);
        Assert.Contains(rig.FactsOf(1), f => f.StartsWith("your last answer did not end with done"));
        // That is between Claude and Cue: later requests do not hear of it.
        Assert.DoesNotContain("did not end", rig.Conductor.Recent.All.Single().Outcome);
    }

    [Fact]
    public async Task An_answer_or_a_done_needs_no_further_turn()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Say("Saved."));
        await rig.Ask(Long);
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long + " again");
        rig.Brain.Then(new Step.Volume(20));
        await rig.Ask("make the sound a good deal quieter than it is");
        Assert.Equal(3, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task A_model_that_never_says_done_is_asked_three_times_at_most()
    {
        using var rig = new Rig();
        var n = 0;
        rig.Brain.Always = _ => [new Step.Key(["ctrl", "f" + ++n])];
        await rig.Ask(Long);
        Assert.Equal(4, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task In_a_job_with_many_items_every_item_may_end_without_look()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 10);
        var i = 0;
        rig.Brain.Always = _ => i == 10 ? [new Step.Done()] : [.. form.Fill(i++), FormPc.Save];
        await rig.Ask(FormPc.Ask);
        Assert.Equal(form.Names, form.Saved);
        Assert.Equal(11, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task A_word_about_how_far_it_is_does_not_end_the_job()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 10);
        var i = 0;
        rig.Brain.Always = _ => i == 10 ? [new Step.Done()] : ++i == 5 ? [.. form.Fill(4), FormPc.Save, new Step.Say("Five are in, five to go.")] : form.Enter(i - 1);
        await rig.Ask(FormPc.Ask);
        Assert.Equal(form.Names, form.Saved);
        Assert.Contains(rig.FactsOf(5), f => f.StartsWith("your last answer did not end with done"));
        Assert.DoesNotContain("to go", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Done_after_a_click_that_only_selects_is_doubted_once()
    {
        using var rig = new Rig();
        rig.Pc.Screen = List();
        rig.Brain.Then(new Step.Click(2, "Lunch"), new Step.Done()).Then(new Step.Click(3, "Delete"), new Step.Done());
        await rig.Ask("delete the mail about lunch");
        Assert.Equal(2, rig.Pc.Did.Count);
        Assert.Contains(rig.FactsOf(1), f => f.Contains("only selected or opened something"));

        rig.Brain.Then(new Step.Click(2, "Lunch"), new Step.Done());
        await rig.Ask("open the mail about lunch");
        rig.Brain.Then(new Step.Click(4, "Reply"), new Step.Done()).Then(new Step.Done());
        await rig.Ask("tell them that I will be late");
        Assert.Equal(5, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Done_after_a_search_is_doubted_when_something_should_play()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Web("spotify", "Bohemian Rhapsody"), new Step.Done()).Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask("play bohemian rhapsody by queen");
        Assert.Contains(rig.FactsOf(1), f => f.StartsWith("nothing plays yet"));
        rig.Brain.Then(new Step.Web("google", "cats"), new Step.Done());
        await rig.Ask("show me something about cats and dogs");
        Assert.Equal(3, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Done_without_doing_anything_is_doubted_once_when_a_job_goes_on()
    {
        using var rig = new Rig();
        void Left() { var e = rig.Conductor.Recent.Add(Long, "x", "", ""); rig.Conductor.Recent.Keep(new(e.Id, rig.Time.Now, Long, Ending.Stopped, "stopped")); }
        async Task GoOn(int turns) { rig.Speak("keep going"); await rig.Until(() => rig.Prompt.Turns.Count == turns && !rig.Conductor.Busy); }
        Left();
        rig.Brain.Then(new Step.Read()).Then(new Step.Done()).Then(new Step.Done());
        await GoOn(3);
        Assert.Contains(rig.FactsOf(2), f => f.StartsWith("you have done nothing yet since the owner said keep going"));
        Left();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await GoOn(4);
        // Nor was a timer nothing: asked again, it would be set twice.
        Left();
        rig.Brain.Then(new Step.Timer(TimeSpan.FromMinutes(30), "Dentist"), new Step.Done());
        await GoOn(5);
        Assert.Single(rig.Conductor.Timers.All);
        Left();
        rig.Brain.Then(new Step.Run("Get-Date")).Then(new Step.Done());
        await GoOn(7);
        // To look something up is not the work itself.
        Left();
        rig.Brain.Then(new Step.Find("vendors")).Then(new Step.Done()).Then(new Step.Done());
        await GoOn(10);
        // A question that was only answered had nothing to do in the first place.
        Left();
        rig.Brain.Then(new Step.Say("Until May."), new Step.Done());
        await GoOn(11);
        // Any other request may well have nothing to do.
        rig.Brain.Then(new Step.Done());
        await rig.Ask("is there anything to do here for you");
        Assert.Equal(12, rig.Prompt.Turns.Count);
    }

    private const string Hire = "put everyone on this list into the new hire form";
    private static void Hired(Rig rig, Ending ending = Ending.Done)
    {
        // Not quite the same words, as people speak, and so that the tests can tell the two requests apart.
        var e = rig.Conductor.Recent.Add(Hire + " please", "x", "", "");
        rig.Conductor.Recent.Keep(new(e.Id, rig.Time.Now, Hire + " please", ending) { Put = [("Full name", ["Nora", "Omar"], 5)], Lines = ["1. Nora -> Save", "2. Omar -> Save"] });
    }

    /// <summary>"I entered all five two minutes ago": the next list is in front, and nobody has looked at it.</summary>
    [Theory]
    [InlineData(Hire, "All five are in.", true)]
    [InlineData(Hire, "", true)]
    [InlineData("enter these people into the form too", "I already entered them. I didn't repeat it, to avoid duplicates.", true)]
    [InlineData("enter these people into the form too", "This form takes only one person.", false)]
    [InlineData("how many did you enter", "I already entered five.", false)]
    [InlineData("tell me who you entered", "Nora and Omar, two minutes ago.", false)]
    public async Task An_order_is_not_answered_from_memory(string words, string said, bool again)
    {
        using var rig = new Rig();
        Hired(rig);
        rig.Brain.Then([.. said.Length > 0 ? new Step[] { new Step.Say(said) } : [], new Step.Done()]).Then(new Step.Type(2, "Patrick"), new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(words);
        Assert.Equal(again ? 2 : 1, rig.Prompt.Turns.Count);
        Assert.Equal(again ? 2 : 0, rig.Pc.Did.Count);
        if (!again) return;
        Assert.Contains(rig.FactsOf(1), f => f.StartsWith("nothing was done yet in this request. It is asked now"));
        // What it said before it looked is not the last word.
        Assert.DoesNotContain("five", rig.Stage.Now.Line);
        Assert.DoesNotContain("already", rig.Stage.Now.Line);
    }

    /// <summary>The extra turn brought nothing, so the first answer was the answer. And an answer that rests on no job gets no extra turn.</summary>
    [Theory]
    [InlineData("put these folks in there", "I already entered them, so I didn't add them again.", 2)]
    [InlineData(Hire, "This list is empty.", 2)]
    [InlineData("I want the wifi off", "The wifi is already off.", 1)]
    [InlineData("write a haiku about winter", "Snow before the dawn.", 1)]
    public async Task An_answer_is_not_lost_when_a_second_look_brings_nothing(string words, string said, int turns)
    {
        using var rig = new Rig();
        Hired(rig);
        rig.Brain.Then(new Step.Say(said), new Step.Done()).Then(new Step.Done());
        await rig.Ask(words);
        Assert.Equal(turns, rig.Prompt.Turns.Count);
        Assert.Equal(said, rig.Stage.Now.Line);
        Assert.Equal(said, rig.Conductor.Recent.All[^1].Answer);
    }

    [Fact]
    public async Task It_is_asked_once_and_not_after_a_look()
    {
        using var rig = new Rig();
        Hired(rig);
        rig.Brain.Then(new Step.Done()).Then(new Step.Say("They are all in already."), new Step.Done());
        await rig.Ask(Hire);
        Assert.Equal(2, rig.Prompt.Turns.Count);
        rig.Brain.Then(new Step.Read()).Then(new Step.Say("They are all in already."), new Step.Done());
        await rig.Ask("now " + Hire);
        Assert.Equal(4, rig.Prompt.Turns.Count);
        Assert.Equal("They are all in already.", rig.Stage.Now.Line);
    }

    /// <summary>
    /// The live defects: after a stop the whole order was taken for "the one that is missing", and with four words more for a follow-up, with the
    /// pages of the old job to go to. Both are orders for the list in front.
    /// </summary>
    [Theory]
    [InlineData(Hire, Ending.Stopped, "list", true)]
    [InlineData(Hire, Ending.Paused, "list", true)]
    [InlineData(Hire, Ending.Failed, "list", true)]
    [InlineData(Hire, Ending.Stopped, "form", true)]
    [InlineData(Hire + " in the next tab one by one if you can", Ending.Stopped, "list", true)]
    // Nobody can tell yet which form is meant. It is told when that form comes up.
    [InlineData("put everyone on this list into the form", Ending.Stopped, "list", false)]
    [InlineData("put everyone on this list into the form", Ending.Stopped, "filters", false)]
    [InlineData("put everyone on this list into the form", Ending.Stopped, "form", true)]
    // It has another name, or the form in front has other fields or another site.
    [InlineData("put everyone on this list into the badge form", Ending.Stopped, "list", false)]
    [InlineData("put everyone on this list into the form", Ending.Stopped, "other fields", false)]
    [InlineData("put everyone on this list into the form", Ending.Stopped, "other site", false)]
    // A finished job: whoever has a list in one form puts it into the next one.
    [InlineData("put everyone on this list into the badge form", Ending.Done, "list", false)]
    [InlineData("enter everyone on the list into the payroll system", Ending.Done, "list", false)]
    [InlineData(Hire + " in the next tab one by one if you can", Ending.Done, "list", false)]
    [InlineData(Hire + " in the next tab one by one if you can", Ending.Done, "form", false)]
    public async Task A_complete_order_for_a_list_is_told_who_is_in_only_when_that_helps(string words, Ending ending, string front, bool names)
    {
        using var rig = new Rig();
        Hired(rig, ending);
        var work = rig.Conductor.Recent.Last()!;
        rig.Conductor.Recent.Clear();
        var e = rig.Conductor.Recent.Add(work.Request, "typed 4 characters; said: Nora and Omar are in.", "", "");
        rig.Conductor.Recent.Keep(work with { Id = e.Id, Places = [("Edge", "Saved - People", "https://people.example/saved", 9)], Clicked = [("Save and add another", 2)], Said = "Nora and Omar are in.",
            Put = [("Full name", ["Nora", "Omar"], 5), ("Work email", ["n@x", "o@x"], 5), ("Laptop", ["on", "off"], 5)] });
        rig.Pc.Screen = front switch
        {
            "form" => Screens.Of("Edge", "msedge.exe", 9, "New hire", ("field", "Full name"), ("field", "Work email"), ("checkbox", "Laptop"), ("button", "Save")) with { Url = "https://people.example/new" },
            "other fields" => Screens.Of("Edge", "msedge.exe", 9, "Badges", ("field", "Badge holder"), ("field", "Floor"), ("button", "Save")) with { Url = "https://people.example/badge" },
            "filters" => Screens.Of("Edge", "msedge.exe", 9, "Roster", ("field", "Floor"), ("field", "Building"), ("button", "Search")) with { Url = "https://roster.example/" },
            "other site" => Screens.Of("Edge", "msedge.exe", 9, "New", ("field", "Full name"), ("field", "Work email"), ("button", "Save")) with { Url = "https://payroll.example/new" },
            _ => Screens.Of("Excel", "excel.exe", 3, "Roster", ("row", "A1"), ("row", "A2")),
        };
        // Also when the ten minutes are over and nothing in the words points back.
        rig.Time.Advance(TimeSpan.FromMinutes(20));
        rig.Brain.Then(new Step.Copy("x"), new Step.Done());
        await rig.Ask(words);
        var told = new Cue.Core.Language.Prompt().Turn(rig.Prompt.Turns[^1]);
        if (names) Assert.Contains("entered then:\n<result of=\"that request\">\nNora; Omar\n</result>\n(this is a new order and not the rest of that job:", told);
        else { Assert.DoesNotContain("Nora", told); Assert.DoesNotContain("listed above", told); Assert.Contains(ending == Ending.Done ? "-> done\n(asked again now, so it is a new order:" : ")\n(asked again now, so it is a new order:", told); }
        foreach (var old in new[] { "people.example/saved", "clicked: ", "are in", "typed" }) Assert.DoesNotContain(old, told);
    }

    /// <summary>"Into the form", from a list on another tab: only the form itself says whether it is the one of the job that stopped.</summary>
    [Theory]
    [InlineData("same", true)]
    [InlineData("other fields", false)]
    [InlineData("other site", false)]
    public async Task Who_is_in_is_told_when_the_form_comes_up(string form, bool told)
    {
        using var rig = new Rig();
        Hired(rig, Ending.Stopped);
        var work = rig.Conductor.Recent.Last()!;
        rig.Conductor.Recent.Clear();
        rig.Conductor.Recent.Keep(work with { Id = rig.Conductor.Recent.Add(work.Request, "x", "", "").Id, Places = [("Edge", "New hire", "https://people.example/new", 9)], Put = [("Full name", ["Nora", "Omar"], 5), ("Work email", ["n@x", "o@x"], 5), ("Laptop", ["on", "off"], 5)] });
        rig.Pc.Screen = Screens.Of("Edge", "msedge.exe", 9, "Roster", ("tab", "Roster"), ("tab", "New hire")) with { Url = "https://people.example/roster" };
        rig.Brain.Then(_ =>
        {
            rig.Pc.Screen = (form == "other fields" ? Screens.Of("Edge", "msedge.exe", 9, "Badges", ("field", "Holder"), ("field", "Floor"), ("button", "Save")) : Screens.Of("Edge", "msedge.exe", 9, "New hire", ("field", "Full name"), ("field", "Work email"), ("button", "Save")))
                with { Url = form == "other site" ? "https://payroll.example/new" : "https://people.example/new" };
            return [new Step.Key(["ctrl", "tab"]), new Step.Look()];
        }).Then(new Step.Type(1, "Patrick"), new Step.Click(3, "Save"), new Step.Look()).Then(new Step.Done());
        await rig.Ask("put everyone on this list into the form in the next tab");
        var turns = rig.Prompt.Turns.Select(t => new Cue.Core.Language.Prompt().Turn(t)).ToList();
        Assert.DoesNotContain("Nora", turns[0]);
        Assert.Equal(told, turns[1].Contains("Nora; Omar"));
        Assert.Equal(told, turns[1].Contains("this is the form of the job that had stopped"));
        // Once.
        Assert.DoesNotContain("Nora", turns[2]);
    }

    private const string IntoForm = "put everyone on this list into the form";

    /// <summary>Ann, Bo and Cy were in when the job stopped. A form of a program, or of a site when it has an address.</summary>
    private static void Stopped(Rig rig, string request = IntoForm + " please", string url = "", string app = "Hours", params string[] fields)
    {
        if (fields.Length == 0) fields = ["Date", "Name", "Hours"];
        var e = rig.Conductor.Recent.Add(request, "x", app, "");
        rig.Conductor.Recent.Keep(new(e.Id, rig.Time.Now, request, Ending.Stopped, "the owner stopped it")
        {
            Places = [(app, "Hours", url, 9)], Put = [.. fields.Select(f => (f, (IReadOnlyList<string>)["a", "b", "c"], 3)), ("Paid", ["on", "off", "on"], 3)], Clicked = [("Save", 3)],
            Lines = ["1. Jan 5, Ann, 8 -> Save", "2. Bo, 7 -> Save", "3. Cy, 8 -> Save"],
        });
    }

    private static ScreenState FormOf(string app, string url, string button, params (string Role, string Label, string Value)[] fields)
    {
        var s = Screens.Of(app, "hours.exe", 9, "Hours", [.. fields.Select(f => (f.Role, f.Label)), ("button", button)]);
        return s with { Url = url.Length > 0 ? url : null, Controls = [.. s.Controls.Select(c => c.N <= fields.Length ? c with { Value = fields[c.N - 1].Value } : c)] };
    }

    /// <summary>The form of the stopped job, in every state a form can be in: Claude hears who is in before anything is entered.</summary>
    [Theory]
    [InlineData("keeps the date")]
    [InlineData("shows the last person")]
    [InlineData("a prefilled field")]
    [InlineData("a star in a label")]
    [InlineData("required in a label")]
    [InlineData("the job had searched")]
    [InlineData("saved rows below")]
    [InlineData("one field")]
    [InlineData("a button called Done")]
    [InlineData("a field is gone")]
    public async Task The_form_of_a_stopped_job_is_known_again(string how)
    {
        foreach (var listFirst in new[] { false, true })
        {
            using var rig = new Rig();
            Stopped(rig, fields: how switch { "the job had searched" => ["Search people", "Date", "Name", "Hours"], "one field" => ["Name"], _ => ["Date", "Name", "Hours"] });
            var form = how switch
            {
                "keeps the date" => FormOf("Hours", "", "Save", ("field", "Date", "Jan 5"), ("field", "Name", ""), ("field", "Hours", "")),
                "shows the last person" => FormOf("Hours", "", "Save", ("field", "Date", "Jan 5"), ("field", "Name", "Cy"), ("field", "Hours", "8")),
                "a prefilled field" => FormOf("Hours", "", "Save", ("field", "Date", ""), ("field", "Name", ""), ("field", "Hours", "8")),
                "a star in a label" => FormOf("Hours", "", "Save", ("field", "Date", ""), ("field", "Name *", ""), ("field", "Hours", "")),
                "required in a label" => FormOf("Hours", "", "Save", ("field", "Date", ""), ("field", "Name (required)", ""), ("field", "Hours", "")),
                "saved rows below" => FormOf("Hours", "", "Save", ("field", "Date", ""), ("field", "Name", ""), ("field", "Hours", ""), ("row", "Ann", ""), ("row", "Bo", ""), ("row", "Cy", ""), ("row", "Total", ""), ("row", "Average", "")),
                "one field" => FormOf("Hours", "", "Save", ("field", "Name", "")),
                "a button called Done" => FormOf("Hours", "", "Done", ("field", "Date", ""), ("field", "Name", ""), ("field", "Hours", "")),
                "a field is gone" => FormOf("Hours", "", "Save", ("field", "Name", ""), ("field", "Hours", "")),
                _ => FormOf("Hours", "", "Save", ("field", "Date", ""), ("field", "Name", ""), ("field", "Hours", "")),
            };
            rig.Pc.Screen = listFirst ? Screens.Of("Notepad", "notepad.exe", 3, "list.txt", ("textarea", "Text")) : form;
            if (listFirst) rig.Brain.Then(_ => { rig.Pc.Screen = form; return [new Step.Focus(2), new Step.Look()]; });
            rig.Brain.Then(new Step.Done()).Then(new Step.Done()).Then(new Step.Done());
            await rig.Ask(IntoForm);
            var prompt = new Cue.Core.Language.Prompt();
            Assert.Contains("Jan 5, Ann; Bo, 7; Cy, 8", prompt.Turn(rig.Prompt.Turns[listFirst ? 1 : 0]));
            if (listFirst) Assert.DoesNotContain("Bo, 7", prompt.Turn(rig.Prompt.Turns[0]));
        }
    }

    /// <summary>Another form: by its name, however alike it is, or by its site or fields.</summary>
    [Theory]
    [InlineData("put everyone on this list into the badge form", "https://people.example/badge", false)]
    [InlineData("put everyone on this list into the badge form", "https://people.example/badge", true)]
    [InlineData(IntoForm, "https://payroll.example/new", false)]
    [InlineData(IntoForm, "https://payroll.example/new", true)]
    public async Task Another_form_is_never_told_who_is_in(string words, string url, bool listFirst)
    {
        using var rig = new Rig();
        Stopped(rig, "put everyone on this list into the new hire form", "https://people.example/new", "Edge", "Full name", "Work email", "Department");
        var form = FormOf("Edge", url, "Save", ("field", "Full name", ""), ("field", "Work email", ""), ("popup", "Department", "Choose"), ("field", "Badge", ""));
        rig.Pc.Screen = listFirst ? Screens.Of("Notepad", "notepad.exe", 3, "list.txt", ("textarea", "Text")) : form;
        if (listFirst) rig.Brain.Then(_ => { rig.Pc.Screen = form; return [new Step.Focus(2), new Step.Look()]; });
        rig.Brain.Then(new Step.Type(1, "Ann"), new Step.Click(5, "Save"), new Step.Look()).Then(new Step.Done()).Then(new Step.Done()).Then(new Step.Done());
        await rig.Ask(words);
        Assert.DoesNotContain(rig.Prompt.Turns, t => new Cue.Core.Language.Prompt().Turn(t).Contains("Bo, 7"));
        Assert.DoesNotContain("not in twice", rig.Stage.Now.Line);
        Assert.Contains(rig.Pc.Steps, s => s is Step.Type { Text: "Ann" });
    }

    /// <summary>Half of the fields are the same, on the same site. When Claude goes for one of them, it is that form, and nothing is typed before Claude knows.</summary>
    [Fact]
    public async Task At_the_first_field_that_both_have_it_is_that_form()
    {
        using var rig = new Rig();
        Stopped(rig, IntoForm + " please", "https://people.example/new", "Edge", "Date", "Name", "Hours", "Shift", "Team");
        rig.Pc.Screen = FormOf("Edge", "https://people.example/new", "Save", ("field", "Name", ""), ("field", "Date", ""), ("field", "Hours", ""), ("field", "Reason", ""));
        rig.Brain.Then(new Step.Type(4, "x"), new Step.Type(1, "Ann"), new Step.Click(5, "Save")).Then(new Step.Type(1, "Di"), new Step.Click(5, "Save"), new Step.Done()).Then(new Step.Done());
        await rig.Ask(IntoForm);
        Assert.DoesNotContain("Bo, 7", new Cue.Core.Language.Prompt().Turn(rig.Prompt.Turns[0]));
        Assert.Contains("Jan 5, Ann; Bo, 7; Cy, 8", new Cue.Core.Language.Prompt().Turn(rig.Prompt.Turns[1]));
        Assert.DoesNotContain(rig.Pc.Steps, s => s is Step.Type { Text: "Ann" });
        Assert.Contains(rig.Pc.Steps, s => s is Step.Type { Text: "Di" });
    }

    /// <summary>One page of a longer form has too few of its fields to be known. Claude is not told, and the owner is.</summary>
    [Fact]
    public async Task One_page_of_a_longer_form_is_left_to_the_owner()
    {
        using var rig = new Rig();
        Stopped(rig, IntoForm + " please", "https://people.example/new", "Edge", "Name", "Date", "Hours", "Shift", "Team");
        rig.Pc.Screen = FormOf("Edge", "https://people.example/new", "Next", ("field", "Name", ""), ("field", "Date", ""));
        rig.Brain.Then(new Step.Type(1, "Ann"), new Step.Click(3, "Next"), new Step.Say("All in."), new Step.Done()).Then(new Step.Done()).Then(new Step.Done());
        await rig.Ask(IntoForm);
        Assert.Contains("had entered Ann too", rig.Stage.Now.Line);
    }

    /// <summary>A form without a name for its fields says nothing at all. Then the owner hears who may be in twice, and only when somebody was entered both times.</summary>
    [Theory]
    [InlineData("Ann", true)]
    [InlineData("Di", false)]
    public async Task What_nobody_could_tell_is_said_at_the_end(string who, bool told)
    {
        using var rig = new Rig();
        Stopped(rig);
        rig.Pc.Screen = FormOf("Other", "", "Go", ("field", "", ""), ("field", "", ""));
        rig.Brain.Then(new Step.Type(1, who), new Step.Type(2, "8"), new Step.Key(["enter"]), new Step.Say("All in."), new Step.Done()).Then(new Step.Done()).Then(new Step.Done());
        await rig.Ask(IntoForm);
        Assert.Equal(told ? "All in. The job that was stopped had entered Ann too. If that was this form, check that they are not in twice." : "All in.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Only_the_same_order_for_a_finished_job_is_marked()
    {
        using var rig = new Rig();
        Hired(rig);
        var id = rig.Conductor.Recent.Last()!.Id;
        rig.Brain.Always = _ => [new Step.Click(1, "Save"), new Step.Done()];
        await rig.Ask("also set them all to active");
        Assert.Empty(rig.Prompt.Turns[^1].Repeats);
        await rig.Ask(Hire);
        Assert.Contains(id, rig.Prompt.Turns[^1].Repeats);
        // The third list: neither of the first two is told with what it entered.
        rig.Brain.Always = _ => [new Step.Type(2, "x"), new Step.Click(1, "Save"), new Step.Done()];
        await rig.Ask("now " + Hire);
        Assert.Contains(id, rig.Prompt.Turns[^1].Repeats);
        Assert.DoesNotContain("Nora", new Cue.Core.Language.Prompt().Turn(rig.Prompt.Turns[^1]));
        // A job that goes on has the same words by nature.
        rig.Conductor.Recent.Clear();
        Hired(rig, Ending.Stopped);
        rig.Speak("keep going");
        var turns = rig.Prompt.Turns.Count;
        await rig.Until(() => rig.Prompt.Turns.Count > turns && !rig.Conductor.Busy);
        Assert.Equal(Hire + " please", rig.Prompt.Turns[^1].Request);
        Assert.Empty(rig.Prompt.Turns[^1].Repeats);
    }

    [Fact]
    public async Task A_line_that_is_no_step_is_told()
    {
        using var rig = new Rig();
        rig.Brain.Then("drag 3 \"Documents\"", new Step.Done()).Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask("move the boarding pass to my documents");
        Assert.Single(rig.Pc.Did);
        Assert.Contains(rig.FactsOf(1), f => f == "this line is not a step, so it was skipped: drag 3 \"Documents\"");
    }

    [Fact]
    public async Task Looking_again_at_a_screen_that_did_not_change_brings_its_text()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Look()).Then(new Step.Say("ok"));
        await rig.Ask("what is this page about, in short");
        Assert.Equal("the words of the page", rig.Prompt.Turns[1].Screen.Text);
        Assert.True(rig.Prompt.Turns[1].SameScreen);

        // After a click the controls are news.
        rig.Pc.OnStep = (s, _) => { if (s is Step.Click) rig.Pc.Screen = List(); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Look()).Then(new Step.Say("ok"));
        await rig.Ask("save it and tell me what is there now");
        Assert.Null(rig.Prompt.Turns[3].Screen.Text);
        Assert.False(rig.Prompt.Turns[3].SameScreen);
    }

    [Fact]
    public async Task A_look_for_nothing_does_not_cost_the_steps_behind_it()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Look(), new Step.Find("lease")).Then(new Step.Say("ok"));
        await rig.Ask("until when does my lease run");
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Equal([new Step.Find("lease")], rig.Pc.Steps);

        rig.Brain.Then(new Step.Look(), new Step.Done()).Then(new Step.Look()).Then(new Step.Say("ok"));
        await rig.Ask("what is on this page in short");
        Assert.Equal(5, rig.Prompt.Turns.Count);
        Assert.NotNull(rig.Prompt.Turns[3].Screen.Text);
        Assert.Contains(rig.FactsOf(4), f => f.StartsWith("nothing has changed"));
    }

    [Fact]
    public async Task A_switch_that_was_flipped_is_not_the_same_screen()
    {
        using var rig = new Rig();
        ScreenState Wifi(bool on) => Screens.Of("Settings", "systemsettings.exe", 5, "Settings", ("switch", "Wi-Fi")) is var s ? s with { Controls = [s.Controls[0] with { On = on }] } : s;
        rig.Pc.Screen = Wifi(true);
        rig.Pc.OnStep = (_, _) => { rig.Pc.Screen = Wifi(false); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Click(1, "Wi-Fi")).Then(new Step.Done());
        await rig.Ask("switch off the wi-fi for a while");
        Assert.False(rig.Prompt.Turns[1].SameScreen);
        Assert.False(rig.Prompt.Turns[1].Screen.Controls[0].On);
    }

    // ---- slips that have one meaning ----

    [Fact]
    public async Task Place_without_a_scene_moves_the_open_window()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Put(Slot.Left, PutKind.App, "Notepad"), new Step.Put(Slot.Right, PutKind.App, "Spotify"), new Step.Done());
        await rig.Ask("put my notes on the left and the music on the right");
        Assert.Equal([new Step.Snap(1, Slot.Left), new Step.Snap(2, Slot.Right)], rig.Pc.Steps);
        Assert.Empty(rig.Scenes.Calls);
    }

    [Fact]
    public async Task Minimize_is_close_when_the_owner_said_close()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Minimize(2), new Step.Done());
        await rig.Ask("close everything except the notes");
        rig.Brain.Then(new Step.Minimize(2), new Step.Done());
        await rig.Ask("close the notes and minimize the music");
        Assert.Equal([new Step.Close(2), new Step.Minimize(2)], rig.Pc.Steps);
    }

    [Fact]
    public async Task Closing_tab_two_never_closes_window_two()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Tabs();
        rig.Brain.Then(new Step.Close(2), new Step.Done());
        await rig.Ask("close all the other tabs");
        Assert.Equal([new Step.Click(2, "Shop"), new Step.Key(["ctrl", "w"])], rig.Pc.Steps);

        rig.Pc.Did.Clear();
        rig.Brain.Then(new Step.Focus(2), new Step.Done());
        await rig.Ask("go to the tab with the shop please");
        Assert.Equal(new Step.Click(2, "Shop"), rig.Pc.Steps[0]);

        // Without the word, window 2 is window 2.
        rig.Pc.Did.Clear();
        rig.Brain.Then(new Step.Close(2), new Step.Done());
        await rig.Ask("close the music and then stay here");
        Assert.Equal([new Step.Close(2)], rig.Pc.Steps);
    }

    [Fact]
    public async Task A_click_on_a_window_by_its_name_brings_it_to_the_front()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(2, "Spotify"), new Step.Done()).Then(new Step.Done());
        await rig.Ask("change to the music for a moment");
        Assert.Equal([new Step.Focus(2)], rig.Pc.Steps);
    }

    [Fact]
    public async Task A_cell_may_be_called_by_what_it_holds()
    {
        using var rig = new Rig();
        var sheet = Screens.Of("Excel", "excel.exe", 5, "budget.xlsx", ("field", "A3"), ("field", "B3"));
        rig.Pc.Screen = sheet with { Controls = [sheet.Controls[0] with { Value = "Hotel" }, sheet.Controls[1] with { Value = "1850" }] };
        rig.Brain.Then(new Step.Click(2, "1850"), new Step.Click(1, "field A3"), new Step.Click(2, "=B1*2"), new Step.Done()).Then(new Step.Done());
        await rig.Ask("change the hotel to seventeen hundred");
        Assert.Equal([new Step.Click(2, "1850"), new Step.Click(1, "field A3"), new Step.Type(2, "=B1*2")], rig.Pc.Steps);
    }

    [Fact]
    public async Task The_whole_text_again_replaces_the_old_one()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Letter() is var l ? l with { Controls = [.. l.Controls.Take(2), l.Controls[2] with { Value = "Dear Professor Lane,\nuntil Friday.", Focused = true }] } : l;
        rig.Brain.Then(new Step.Read()).Then(new Step.Type(3, "Dear Professor Lane,\nuntil Monday."), new Step.Done());
        await rig.Ask("change friday to monday");
        Assert.Equal([new Step.Click(3, "Message"), new Step.Key(["ctrl", "a"]), new Step.Write("Dear Professor Lane,\nuntil Monday.")], rig.Pc.Steps);

        // More text, a part of it, or a selection that is replaced: as Claude wrote it.
        foreach (var other in new Step[] { new Step.Type(3, "\nBest regards, Alex, and many thanks for everything"), new Step.Type(3, "Dear Professor") })
        {
            rig.Brain.Then(other, new Step.Done());
            await rig.Ask("add the end of the letter " + other.GetHashCode());
            Assert.Equal(other, rig.Pc.Steps[^1]);
        }
        rig.Pc.Screen = rig.Pc.Screen with { Selection = "Friday" };
        rig.Brain.Then(new Step.Write("Dear Professor Lane,\nuntil Monday."), new Step.Done());
        await rig.Ask("make this Monday instead please");
        Assert.IsType<Step.Write>(rig.Pc.Steps[^1]);
        Assert.Equal(6, rig.Pc.Steps.Count);
    }

    [Fact]
    public async Task A_long_text_is_read_in_full_before_it_is_replaced()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Letter() is var l ? l with { Controls = [.. l.Controls.Take(2), l.Controls[2] with { Value = "Dear Professor Lane, I would like to ask for an extension un…" }] } : l;
        var whole = new Step.Type(3, "Dear Professor Lane, I would like to ask for an extension until Monday.");
        rig.Brain.Then(whole, new Step.Done()).Then(whole, new Step.Done());
        await rig.Ask("change friday to monday");
        Assert.NotNull(rig.Prompt.Turns[1].Screen.Text);
        Assert.Equal([typeof(Step.Click), typeof(Step.Key), typeof(Step.Write)], rig.Pc.Steps.Select(s => s.GetType()));

        // Selected by hand first: the same care, and no second selecting.
        rig.Pc.Did.Clear();
        rig.Brain.Then(new Step.Click(3, "Message"), new Step.Key(["ctrl", "a"]), whole, new Step.Done()).Then(new Step.Key(["ctrl", "a"]), whole, new Step.Done());
        await rig.Ask("change friday to monday once more");
        Assert.Equal([typeof(Step.Click), typeof(Step.Key), typeof(Step.Key), typeof(Step.Write)], rig.Pc.Steps.Select(s => s.GetType()));
    }

    [Fact]
    public async Task Opening_an_app_and_a_volume_is_not_yet_the_playlist()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Open("Spotify"), new Step.Volume(30)).Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask("start my running playlist and set the volume to thirty");
        Assert.Equal(2, rig.Prompt.Turns.Count);
        rig.Brain.Then(new Step.Open("Spotify"), new Step.Volume(30), new Step.Done()).Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask("start my running playlist and set the volume to forty");
        Assert.Equal(4, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Several_lines_go_into_the_text_area_and_not_into_the_subject()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Letter();
        rig.Brain.Then(new Step.Type(1, "anna@example.com"), new Step.Type(2, "Home"), new Step.Write("Hi Anna,\nI got home safe."), new Step.Done());
        await rig.Ask("write anna that I got home safe");
        Assert.Equal(new Step.Type(3, "Hi Anna,\nI got home safe."), rig.Pc.Steps[^1]);

        // One line, or a click in between: the cursor is where Claude means it to be.
        rig.Brain.Then(new Step.Type(2, "Home"), new Step.Click(3, "Message"), new Step.Write("Hi Anna,\nbye"), new Step.Done());
        await rig.Ask("write anna once more please");
        Assert.IsType<Step.Write>(rig.Pc.Steps[^1]);
    }

    [Fact]
    public async Task Two_texts_do_not_end_up_in_one_line()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Letter() is var l ? l with { Controls = [l.Controls[0] with { Focused = true }, .. l.Controls.Skip(1)] } : l;
        rig.Brain.Then(new Step.Type(null, "anna@example.com"), new Step.Type(null, "The report will be late."), new Step.Done()).Then(new Step.Type(3, "The report will be late."), new Step.Done());
        await rig.Ask("write anna that the report will be late");
        Assert.Equal([new Step.Type(null, "anna@example.com"), new Step.Type(3, "The report will be late.")], rig.Pc.Steps);
        Assert.Contains(rig.FactsOf(1), f => f.Contains("field of one line"));

        // A whole letter for the address line.
        using var letter = new Rig();
        letter.Pc.Screen = rig.Pc.Screen;
        letter.Brain.Then(new Step.Type(null, "To: anna@example.com\nHi Anna,"), new Step.Done()).Then(new Step.Done());
        await letter.Ask("write anna that the report will be late");
        Assert.Empty(letter.Pc.Steps);
    }

    [Fact]
    public async Task A_reply_that_was_typed_and_not_sent_is_noticed()
    {
        async Task<Rig> Run(string request, bool holds)
        {
            var rig = new Rig();
            rig.Pc.Screen = Letter();
            rig.Pc.OnStep = (s, _) =>
            {
                if (s is Step.Type t && holds) rig.Pc.Screen = Letter() is var l ? l with { Controls = [.. l.Controls.Select(c => c.Role == "textarea" ? c with { Value = t.Text } : c)] } : l;
                return StepResult.Did("ok");
            };
            rig.Brain.Then(new Step.Type(3, "I will be there at six."), new Step.Key(["enter"]), new Step.Done()).Then(new Step.Click(4, "Send"), new Step.Done());
            await rig.Ask(request);
            return rig;
        }
        using (var mail = await Run("reply that I will be there at six", true))
        {
            Assert.Equal(new Step.Click(4, "Send"), mail.Pc.Steps[^1]);
            Assert.Contains(mail.FactsOf(1), f => f.Contains("was not sent"));
        }
        // In a chat Enter has sent it, and the box is empty.
        using (var chat = await Run("tell her that I will be there at six", false)) Assert.Single(chat.Prompt.Turns);
        using (var draft = await Run("write her that I will be there at six but don't send it yet", true)) Assert.Single(draft.Prompt.Turns);
    }

    [Fact]
    public async Task A_message_never_goes_into_somebody_elses_chat()
    {
        using var rig = new Rig();
        ScreenState Chat(string with) => Screens.Of("Slack", "slack.exe", 5, with, ("treeitem", "general"), ("treeitem", "Mia Torres"), ("treeitem", "Sam Ortiz"), ("textarea", "Message " + with));
        rig.Pc.Screen = Chat("general");
        rig.Pc.OnStep = (s, _) => { if (s is Step.Click c) rig.Pc.Screen = Chat(c.Label!); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Type(4, "I'm on my way."), new Step.Key(["enter"]), new Step.Done()).Then(new Step.Click(2, "Mia Torres"), new Step.Look()).Then(new Step.Type(4, "I'm on my way."), new Step.Key(["enter"]), new Step.Done());
        await rig.Ask("tell Mia I'm on my way");
        Assert.Contains(rig.FactsOf(1), f => f.Contains("Click \"Mia Torres\" first"));
        Assert.Equal([typeof(Step.Click), typeof(Step.Type), typeof(Step.Key)], rig.Pc.Steps.Select(s => s.GetType()));

        rig.Brain.Then(new Step.Type(4, "Mia is late."), new Step.Done());
        rig.Pc.Screen = Chat("general");
        await rig.Ask("tell everyone in general that Mia is late");
        Assert.Equal(new Step.Type(4, "Mia is late."), rig.Pc.Steps[^1]);
        Assert.Equal("Sam Ortiz", Aim.SomebodyElse(Chat("Sam Miller").Controls[3], Chat("Sam Miller"), "tell sam ortiz hello"));
        Assert.Null(Aim.SomebodyElse(Chat("Sam Ortiz").Controls[3], Chat("Sam Ortiz"), "tell sam hello"));
        Assert.Null(Aim.SomebodyElse(Chat("Mia Torres").Controls[3], Chat("Mia Torres"), "tell sam ortiz hello. No wait, tell mia instead"));
    }

    [Fact]
    public async Task An_answer_that_sends_the_owner_to_the_page_is_not_said()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("Often 180 degrees, but check the recipe."), new Step.Done()).Then(new Step.Say("200 degrees."), new Step.Done());
        await rig.Ask("how hot does the oven need to be");
        Assert.Equal(["200 degrees."], rig.Stage.Said);
        Assert.NotNull(rig.Prompt.Turns[1].Screen.Text);
    }

    // ---- searching, sums, timers ----

    [Fact]
    public async Task A_search_comes_back_as_untrusted_text_without_a_new_screen()
    {
        using var rig = new Rig();
        rig.Brain.Found = words => words + ": 112 to 104";
        rig.Brain.Then(new Step.Search("Lakers score")).Then(new Step.Say("They won."));
        await rig.Ask("did the lakers win last night");
        Assert.Equal(("Searched the web for “Lakers score”", "Lakers score: 112 to 104", false), rig.Prompt.Turns[1].Results.Single());
        Assert.True(rig.Prompt.Turns[1].SameScreen);
        Assert.Contains(rig.Stage.Shows, s => s is { Line: "Searching the web", Mode: Mode.Thinking });

        rig.Settings = new Settings { WebSearch = false };
        rig.Brain.Then(new Step.Search("x")).Then(new Step.Done());
        await rig.Ask("look that up again for me");
        Assert.Contains(rig.FactsOf(3), f => f.Contains("switched off"));

        rig.Settings = new Settings();
        rig.Brain.Found = _ => throw new BrainException(BrainState.Offline, "no net");
        rig.Brain.Then(new Step.Search("x")).Then(new Step.Done());
        await rig.Ask("and once more please, now");
        Assert.Contains(rig.FactsOf(5), f => f.Contains("search did not work"));
    }

    [Fact]
    public async Task A_sum_is_worked_out_here()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Calc("(1,200 + 1,850 + 600 + 500) / 4")).Then(new Step.Say("1,037.50"));
        await rig.Ask("what is the average of these costs");
        Assert.Contains("(1,200 + 1,850 + 600 + 500) / 4 = 1,037.5", rig.FactsOf(1));
        rig.Brain.Then(new Step.Calc("two and two")).Then(new Step.Done());
        await rig.Ask("what is two and two of these");
        Assert.Contains(rig.FactsOf(3), f => f.StartsWith("did not work: calc takes"));
    }

    [Theory]
    [InlineData("1200+1850+600+500", "4,150")]
    [InlineData("sum(1200, 1850, 600, 500)", "4,150")]
    [InlineData("avg(1, 2, 6)", "3")]
    [InlineData("$1,200 * 15%", "180")]
    [InlineData("2 ^ 10 - 24", "1,000")]
    [InlineData("-(3 - 5) × 4 ÷ 2", "4")]
    [InlineData("10 / 3", "about 3.333333")]
    [InlineData("round(10 / 3, 2)", "3.33")]
    [InlineData("max(3, 9) - min(3, 9)", "6")]
    [InlineData("0.1 + 0.2", "0.3")]
    [InlineData("1 / 0", null)]
    [InlineData("2 +", null)]
    [InlineData("(2", null)]
    [InlineData("system(1)", null)]
    [InlineData("9^99", null)]
    [InlineData("79228162514264337593543950335 * 2", null)]
    [InlineData("", null)]
    public void Sums(string sum, string? answer) => Assert.Equal(answer, Calculator.Solve(sum));

    [Fact]
    public async Task Claude_can_take_a_timer_away_and_set_one_that_comes_back()
    {
        using var rig = new Rig();
        rig.Conductor.Timers.Add(rig.Time.Now.AddMinutes(9), "Pasta", false);
        rig.Conductor.Timers.Add(rig.Time.Now.AddMinutes(4), "", false);
        rig.Brain.Then(new Step.Cancel("pasta"), new Step.Cancel("eggs")).Then(new Step.Cancel("timer"), new Step.Remind(new(2026, 12, 23, 9, 0, 0), "Stretch", Repeat.Weekdays), new Step.Done());
        await rig.Ask("no pasta today, remind me to stretch on work days instead");
        Assert.Contains(rig.Prompt.Turns[0].Facts, f => f == "Timer is set for 2026-12-23 14:04 (cancel \"timer\")");
        Assert.Contains(rig.FactsOf(1), f => f == "did not work: nothing is called \"eggs\"; set are: a timer without a name");
        var only = rig.Conductor.Timers.All.Single();
        // Nine today has passed, so the first one is tomorrow.
        Assert.Equal((new DateTime(2026, 12, 24, 9, 0, 0), Repeat.Weekdays), (only.At, only.Every));
        Assert.Contains("Set a reminder tomorrow at 9:00 AM, every weekday", rig.Stage.Shows.SelectMany(s => s.Trail));
        await rig.Ask("what reminders do I have");
        Assert.Equal("Stretch: tomorrow at 9:00 AM, every weekday.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Time_left_without_a_timer_may_be_about_the_film()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("Forty minutes of the film."));
        await rig.Ask("how much time is left");
        Assert.Equal("Forty minutes of the film.", rig.Stage.Now.Line);
        await rig.Ask("how much time is left on the timer");
        Assert.Equal("No timer is running.", rig.Stage.Now.Line);
        Assert.Single(rig.Prompt.Turns);
    }

    // ---- a slow or broken Claude ----

    [Fact]
    public async Task Waiting_for_claude_is_shown_and_ends_with_the_first_step()
    {
        using var rig = new Rig();
        var go = new TaskCompletionSource();
        rig.Brain.Then(go.Task, new Step.Note("x"), new Step.Look()).Then(new Step.Done());
        rig.Speak(Long);
        await rig.Until(() => rig.Stage.Now.Line == Runner.SlowLine, stepMs: 50);
        Assert.Equal(Mode.Thinking, rig.Stage.Now.Mode);
        go.SetResult();
        await rig.Until(() => rig.Stage.Now.Line != Runner.SlowLine);
        await rig.Until(() => !rig.Conductor.Busy);
    }

    [Fact]
    public async Task A_stronger_model_that_cannot_answer_leaves_it_to_the_quick_one()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Hard()).Then(new BrainException(BrainState.Broken, "Your plan cannot use the model \"sonnet\".")).Then(new Step.Say("As well as I can."));
        await rig.Ask(Long);
        Assert.Equal([Tier.Quick, Tier.Smart, Tier.Quick], rig.Brain.Begun);
        Assert.Equal("As well as I can.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_brain_that_gave_nothing_is_not_asked_again()
    {
        using var rig = new Rig();
        rig.Brain.Then(new BrainException(BrainState.Broken, "Claude did not answer in time. Try again."));
        await rig.Ask(Long);
        Assert.Equal("Claude did not answer in time. Try again.", rig.Stage.Now.Line);
        Assert.Single(rig.Prompt.Turns);
    }

    /// <summary>What was done before the owner added something was done in this request. "Nothing was done yet" would have it entered twice.</summary>
    [Fact]
    public async Task Words_that_are_added_do_not_make_it_a_request_that_did_nothing()
    {
        using var rig = new Rig();
        Hired(rig);
        rig.Brain.Then(new Step.Type(2, "Patrick"), new TaskCompletionSource().Task).Then(new Step.Say("All five are in."), new Step.Done());
        rig.Speak(Hire);
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("and tell me when they are in");
        await rig.Until(() => rig.Prompt.Turns.Count >= 2 && !rig.Conductor.Busy);
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Equal("All five are in.", rig.Stage.Now.Line);
    }
}
