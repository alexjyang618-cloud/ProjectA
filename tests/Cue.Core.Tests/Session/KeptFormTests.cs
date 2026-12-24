using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>
/// Forms that are not simply empty after Save: some keep the date, many programs keep everything. An item without a line of its own is
/// entered twice after a hand-over, and a job whose items are not seen stops after forty turns.
/// </summary>
public class KeptFormTests
{
    private const string Ask = "enter everyone from the list into the form";
    private static readonly Step Look = new Step.Look();
    private static Step Type(int n, string text) => new Step.Type(n, text);

    /// <summary>A page of fields and buttons. What a button does is up to the test.</summary>
    private sealed class Page
    {
        private readonly Rig rig;
        public readonly Dictionary<int, string> Values = [];
        public (string Role, string Label)[] All;
        public string Url = "https://a.example/new";
        public Action<Page, string> On = (_, _) => { };
        public readonly List<string> Saved = [];

        public Page(Rig rig, params (string, string)[] all)
        {
            (this.rig, All) = (rig, all);
            rig.Pc.OnStep = Do;
            Draw();
        }

        public int N(string label) => Array.FindIndex(All, x => x.Label == label) + 1;
        public Step Click(string label) => new Step.Click(N(label), label);
        public void Clear() { Values.Clear(); Draw(); }
        public void Save() => Saved.Add(string.Join(",", Values.OrderBy(v => v.Key).Select(v => v.Value)));

        private void Draw() => rig.Pc.Screen = new ScreenState
        {
            App = "Google Chrome", Exe = "chrome.exe", Title = "Form", Url = Url, Handle = 2, Text = "x",
            Controls = [.. All.Select((x, i) => new Control(i + 1, x.Role, x.Label, new Box(10, 20 * i, 80, 18), null, x.Role is "field" or "popup" ? Values.GetValueOrDefault(i + 1, x.Role == "popup" ? "Choose" : "") : null))],
        };

        private StepResult Do(Step step, ScreenState on)
        {
            switch (step)
            {
                case Step.Type { N: { } n } t: Values[n] = t.Text; break;
                case Step.Pick p: Values[p.N] = p.Option; break;
                case Step.Click c: On(this, All[c.N - 1].Label); break;
                case Step.Go g: Url = g.Url; Values.Clear(); break;
            }
            Draw();
            return StepResult.Did("ok");
        }
    }

    private static IReadOnlyList<string> Lines(Rig rig) => rig.Conductor.Recent.Last()!.Lines;

    /// <param name="kind">Which form, and which of its fields are typed for the second and all later items.</param>
    [Theory]
    // The date stays in the form and is typed once, or every time.
    [InlineData("date stays", 6, "Done. 6 entered.")] [InlineData("date stays, typed", 6, "Done. 6 entered.")]
    [InlineData("same person, other day", 6, "Done. 6 entered.")]
    // The form keeps all of it.
    [InlineData("company stays", 6, "Done. I clicked “Save” 6 times, but I could not see that any of them was saved. Please check the list.")] [InlineData("company stays", 60, "Done. I clicked “Save” 60 times, but I could not see that any of them was saved. Please check the list.")]
    [InlineData("all typed", 60, "Done. I clicked “Save” 60 times, but I could not see that any of them was saved. Please check the list.")] [InlineData("name and team", 60, "Done. I clicked “Save” 60 times, but I could not see that any of them was saved. Please check the list.")]
    [InlineData("keeps, other day", 6, "Done. I clicked “Save” 6 times, but I could not see that any of them was saved. Please check the list.")]
    public async Task Every_item_has_a_line_whatever_the_form_keeps(string kind, int count, string end)
    {
        using var rig = new Rig();
        var stays = kind.StartsWith("date stays") || kind.StartsWith("same person");
        var page = kind switch
        {
            "date stays" or "date stays, typed" => new Page(rig, ("field", "Date"), ("field", "Name"), ("field", "Hours"), ("button", "Save")),
            "same person, other day" or "keeps, other day" => new Page(rig, ("field", "Name"), ("field", "Day"), ("field", "Shift"), ("button", "Save")),
            "name and team" => new Page(rig, ("field", "Name"), ("popup", "Team"), ("button", "Save")),
            _ => new Page(rig, ("field", "Name"), ("field", "Company"), ("button", "Save")),
        };
        page.On = (p, _) => { p.Save(); if (stays) { p.Values.Remove(2); p.Values.Remove(3); } };
        Step[] Fill(int i) => kind switch
        {
            "date stays" => [.. i == 0 ? [Type(1, "2026-12-24")] : Array.Empty<Step>(), Type(2, "P" + i), Type(3, "" + (i + 3))],
            "date stays, typed" => [Type(1, "2026-12-24"), Type(2, "P" + i), Type(3, "" + (i + 3))],
            "same person, other day" => [.. i == 0 ? [Type(1, "Ann")] : Array.Empty<Step>(), Type(2, "Day " + i), Type(3, "early")],
            "keeps, other day" => i == 0 ? [Type(1, "Ann"), Type(2, "Day 0"), Type(3, "early")] : [Type(2, "Day " + i)],
            "name and team" => [Type(1, "P" + i), new Step.Pick(2, i % 2 == 0 ? "Red" : "Blue")],
            "all typed" => [Type(1, "P" + i), Type(2, "Acme")],
            _ => i == 0 ? [Type(1, "P0"), Type(2, "Acme")] : [Type(1, "P" + i)],
        };
        var i = 0;
        var handed = false;
        rig.Brain.Always = _ =>
        {
            if (i < count) return [.. Fill(i++), page.Click("Save"), Look];
            if (!handed) { handed = true; return [new Step.Hard()]; }
            return [new Step.Done()];
        };
        var start = rig.Time.Now;
        await rig.Ask(Ask, realSeconds: 30);
        Assert.Equal((count, count), (page.Saved.Count, page.Saved.Distinct().Count()));
        Assert.Equal(count, Lines(rig).Count);
        // The model that takes over is told about every one of them.
        Assert.Equal(count, rig.Prompt.Turns.Last(t => t.First).Entered.Count);
        Assert.Equal(end, rig.Stage.Now.Line);
        // It is waited for once or twice, and not sixty times.
        Assert.InRange((rig.Time.Now - start).TotalSeconds, 0, 12);
    }

    /// <summary>The form was empty after the second try, so it had refused the first one.</summary>
    [Theory]
    [InlineData(1)] [InlineData(3)]
    public async Task A_field_that_is_corrected_until_the_form_takes_it_is_one_item(int refusals)
    {
        using var rig = new Rig();
        var page = new Page(rig, ("field", "Name"), ("field", "Phone"), ("button", "Save")) { On = (p, _) => { if (!p.Values[2].StartsWith("bad")) { p.Save(); p.Values.Clear(); } } };
        for (var i = 0; i < 4; i++)
        {
            rig.Brain.Then(Type(1, "P" + i), Type(2, i == 2 ? "bad" : "55" + i), page.Click("Save"), Look);
            if (i == 2) for (var k = 1; k <= refusals; k++) rig.Brain.Then(Type(2, k == refusals ? "552" : "bad" + k), page.Click("Save"), Look);
        }
        await rig.Ask(Ask, 50);
        Assert.Equal(["P0,550", "P1,551", "P2,552", "P3,553"], page.Saved);
        Assert.Equal(["1. P0, 550 -> Save", "2. P1, 551 -> Save", "3. P2, 552 -> Save", "4. P3, 553 -> Save"], Lines(rig));
        Assert.Equal("Done. 4 entered.", rig.Stage.Now.Line);
    }

    /// <summary>Refused and left out: the next person is somebody else, and the line of the first one stays and says so.</summary>
    [Fact]
    public async Task Somebody_the_form_refused_does_not_vanish_behind_the_next_one()
    {
        using var rig = new Rig();
        var page = new Page(rig, ("field", "Name"), ("field", "Company"), ("button", "Save")) { On = (p, _) => { if (p.Values[1] != "P1") { p.Save(); p.Values.Clear(); } } };
        rig.Brain.Then(Type(1, "P0"), Type(2, "Acme"), page.Click("Save"), Look).Then(Type(1, "P1"), Type(2, "Acme"), page.Click("Save"), Look)
            .Then(Type(1, "P2"), page.Click("Save"), Look).Then(new Step.Done());
        await rig.Ask(Ask, 50);
        Assert.Equal(["1. P0, Acme -> Save", "2. P1, Acme -> Save (not confirmed)", "3. P2, Acme -> Save"], Lines(rig));
        Assert.Equal("Done. 2 entered. Check “P1”: I could not see whether that one was saved.", rig.Stage.Now.Line);
    }

    /// <summary>Only the name is gone. Some forms do that after a save and some after a refusal, so nobody may say that it is in.</summary>
    [Fact]
    public async Task A_form_that_empties_only_its_first_field_proves_nothing()
    {
        using var rig = new Rig();
        var page = new Page(rig, ("field", "Name"), ("field", "Phone"), ("button", "Save")) { On = (p, _) => p.Values.Remove(1) };
        for (var i = 0; i < 4; i++) rig.Brain.Then(Type(1, "P" + i), Type(2, "bad" + i), page.Click("Save"), Look);
        await rig.Ask(Ask, 50);
        Assert.Equal("Done. I clicked “Save” 4 times, but I could not see that any of them was saved. Please check the list.", rig.Stage.Now.Line);
        Assert.Equal(4, Lines(rig).Count);
    }

    /// <summary>Two shifts of one person. The form was slow or stayed full once, and that shift is in all the same.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task Several_items_with_the_same_name_keep_their_lines(bool nameTyped)
    {
        using var rig = new Rig();
        var clicks = 0;
        var page = new Page(rig, ("field", "Name"), ("field", "Day"), ("field", "Shift"), ("button", "Save"))
        {
            On = (p, _) => { p.Save(); if (++clicks == 2) return; p.Values.Remove(2); p.Values.Remove(3); if (nameTyped) p.Values.Remove(1); },
        };
        for (var i = 0; i < 4; i++) rig.Brain.Then([.. nameTyped || i == 0 ? [Type(1, "Ann")] : Array.Empty<Step>(), Type(2, "Day " + i), Type(3, "early"), page.Click("Save"), Look]);
        await rig.Ask(Ask, 50);
        Assert.Equal(4, page.Saved.Count);
        Assert.Equal(4, Lines(rig).Count);
        Assert.Contains("Day 1", Lines(rig)[1]);
        Assert.EndsWith(" (not confirmed)", Lines(rig)[1]);
        Assert.Equal($"Done. 3 entered. Check “{(nameTyped ? "Ann" : "Day 1")}”: I could not see whether that one was saved.", rig.Stage.Now.Line);
    }

    /// <summary>Everything typed again each time, always with another number, and the form takes nothing.</summary>
    [Fact]
    public async Task The_same_person_with_ever_another_number_is_no_job()
    {
        using var rig = new Rig();
        var page = new Page(rig, ("field", "Name"), ("field", "Phone"), ("button", "Save"));
        var n = 0;
        rig.Brain.Always = _ => [Type(1, "Ann"), Type(2, "555-" + ++n), page.Click("Save"), Look];
        await rig.Ask(Ask, 50, 30);
        Assert.Equal(Mode.Error, rig.Stage.Now.Mode);
        Assert.InRange(rig.Prompt.Turns.Count, 5, Limits.Turns + 3);
    }

    /// <summary>One wrong number after the other for the same person is no job, however long it goes on.</summary>
    [Fact]
    public async Task Guessing_one_field_of_a_form_for_ever_ends()
    {
        using var rig = new Rig();
        var page = new Page(rig, ("field", "Name"), ("field", "Phone"), ("button", "Save"));
        var n = 0;
        rig.Brain.Always = _ => n++ == 0 ? [Type(1, "Ann"), Type(2, "0"), page.Click("Save"), Look] : [Type(2, "" + n), page.Click("Save"), Look];
        await rig.Ask(Ask, 50, 30);
        Assert.Equal(Mode.Error, rig.Stage.Now.Mode);
        Assert.InRange(rig.Prompt.Turns.Count, 5, Limits.Turns + 10);
    }

    // ---- when Claude says how many -------------------------------------------------------------------------------------

    /// <summary>One save left the form full, or the form empties only a part: then the count is likely and no fact, and Claude's words stand.</summary>
    [Theory]
    [InlineData("once full", "All 6 people are saved.", "All 6 people are saved.")]
    [InlineData("once full", "All 7 people are saved.", "All 7 people are saved.")]
    [InlineData("name only", "I entered 3 people.", "I entered 3 people.")]
    [InlineData("company stays", "All 7 people are saved.", "All 7 people are saved.")]
    // Every one is confirmed, but the date stayed in the form each time: likely, and no fact.
    [InlineData("date stays", "All 7 people are saved.", "All 7 people are saved.")]
    [InlineData("empties", "All 7 people are saved.", "Done. 6 entered.")]
    [InlineData("empties", "All 6 are saved. The 2 people from Berlin are saved with the wrong office.", "All 6 are saved. The 2 people from Berlin are saved with the wrong office.")]
    [InlineData("empties", "I entered 4 engineers. I entered 2 designers.", "I entered 4 engineers. I entered 2 designers.")]
    [InlineData("empties", "Everyone is saved. Dana was added to team 9.", "Everyone is saved. Dana was added to team 9.")]
    public async Task Only_a_certain_count_takes_the_place_of_what_claude_says(string form, string said, string heard)
    {
        using var rig = new Rig();
        var clicks = 0;
        var page = new Page(rig, ("field", "Name"), ("field", "Company"), ("button", "Save"), ("field", "Date"))
        {
            On = (p, _) => { clicks++; p.Save(); if (form == "date stays") { p.Values.Remove(1); p.Values.Remove(2); } else if (form == "name only" || form == "company stays") p.Values.Remove(1); else if (form != "once full" || clicks != 3) p.Values.Clear(); },
        };
        for (var i = 0; i < 6; i++) rig.Brain.Then([Type(1, "P" + i), .. form == "once full" && i == 3 || form == "company stays" && i > 0 ? Array.Empty<Step>() : [Type(2, "Acme")], .. form == "date stays" ? [Type(4, "2027-02-01")] : Array.Empty<Step>(), page.Click("Save"), Look]);
        rig.Brain.Then(new Step.Say(said), new Step.Done());
        await rig.Ask(Ask, 50);
        Assert.Equal(heard, rig.Stage.Now.Line);
        Assert.Equal(6, Lines(rig).Count);
    }

    /// <summary>The page had refused the fourth, the job stopped, and the owner loaded the page again. An empty form is no proof then.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task Somebody_who_was_refused_before_the_stop_is_not_taken_for_entered(bool again)
    {
        using var rig = new Rig();
        var refuse = true;
        var page = new Page(rig, ("field", "Name"), ("field", "Company"), ("button", "Save")) { On = (p, _) => { if (refuse && p.Values[1] == "P3") return; p.Save(); p.Values.Clear(); } };
        Step[] One(int i) => [Type(1, "P" + i), Type(2, "Acme"), page.Click("Save")];
        for (var i = 0; i < 3; i++) rig.Brain.Then([.. One(i), Look]);
        rig.Brain.Then([.. One(3), new BrainException(BrainState.LimitReached, "Limit.")]);
        await rig.Ask(Ask, 50);
        refuse = false;
        page.Clear();
        var n = rig.Prompt.Turns.Count;
        for (var i = again ? 3 : 4; i < 6; i++) rig.Brain.Then([.. One(i), Look]);
        rig.Brain.Then(new Step.Done());
        rig.Speak("keep going");
        await rig.Until(() => rig.Prompt.Turns.Count > n + 2 && !rig.Conductor.Busy);
        Assert.Equal("4. P3, Acme -> Save (not confirmed)", rig.Prompt.Turns[n].Entered[^1]);
        Assert.Equal(again ? "Done. 6 entered." : "Done. 5 entered. Check “P3”: I could not see whether that one was saved.", rig.Stage.Now.Line);
        Assert.Equal(6, Lines(rig).Count);
    }

    // ---- the last line -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_text_in_another_field_afterwards_is_no_item_that_was_begun()
    {
        using var rig = new Rig();
        var page = new Page(rig, ("field", "Name"), ("button", "Save"), ("field", "Status")) { On = (p, _) => { p.Save(); p.Values.Remove(1); } };
        for (var i = 0; i < 3; i++) rig.Brain.Then(Type(1, "P" + i), page.Click("Save"), Look);
        rig.Brain.Then(Type(3, "all in"), new Step.Done());
        await rig.Ask("enter everyone and write all in into the status field");
        Assert.Equal("Done. 3 entered.", rig.Stage.Now.Line);

        rig.Brain.Then(Type(1, "P7"), page.Click("Save"), Look).Then(Type(1, "P8"), page.Click("Save"), Look).Then(Type(1, "P9"), new Step.Done());
        await rig.Ask(Ask);
        Assert.Equal("Done. I entered 2. One more is begun and not saved.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Two_forms_on_one_page_are_counted_together_and_the_pages_of_one_form_are_not()
    {
        using var rig = new Rig();
        var page = new Page(rig, ("field", "Name"), ("button", "Add person"), ("field", "City"), ("button", "Add city")) { On = (p, l) => p.Values.Remove(l == "Add person" ? 1 : 3) };
        for (var i = 0; i < 4; i++) rig.Brain.Then(Type(1, "P" + i), page.Click("Add person"), Type(3, "C" + i), page.Click("Add city"), Look);
        await rig.Ask(Ask);
        Assert.Equal("Done. 8 entered.", rig.Stage.Now.Line);

        using var other = new Rig();
        (string, string)[][] steps = [[("field", "Name"), ("button", "Next")], [("field", "Street"), ("button", "Next")], [("field", "Phone"), ("button", "Finish")]];
        var at = 0;
        var wizard = new Page(other, steps[0]) { On = (p, _) => { p.All = steps[at = (at + 1) % 3]; p.Values.Clear(); } };
        for (var i = 0; i < 15; i++) other.Brain.Then(Type(1, "text " + i), new Step.Click(2, i % 3 == 2 ? "Finish" : "Next"), Look);
        await other.Ask(Ask);
        Assert.Equal("Done. 5 entered.", other.Stage.Now.Line);
    }
}
