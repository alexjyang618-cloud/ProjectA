using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>"Show me how": the ring, the owner's own click, and what ends a walk.</summary>
public class ShowTests
{
    private const string How = "show me how to export this as a pdf", Where = "where is the save button";

    private static ScreenState Bar(params string[] names) => Screens.Of("Writer", "writer.exe", 100, "chapter3", [.. names.Select(n => (n.StartsWith("Field ", StringComparison.Ordinal) ? "field" : "button", n))]);
    private static Step.Show Show(int n, string words) => new(n, words);

    /// <summary>The owner clicks the control that is shown.</summary>
    private static void Click(Rig rig) { var at = rig.Ring.Marks.Last().Place; rig.Keys.Owner(new(TouchKind.Click, at.MidX, at.MidY)); }
    private static void Aside(Rig rig) => rig.Keys.Owner(new(TouchKind.Click, 900, 700));
    private static Task Up(Rig rig, int marks) => rig.Until(() => rig.Ring.Marks.Count == marks && rig.Ring.Up && rig.Keys.GuidingNow, $"ring {marks}");

    [Fact]
    public async Task A_walk_goes_on_with_each_click_of_the_owner_and_says_when_it_is_over()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Bar("File", "Edit");
        rig.Brain.Then(Show(1, "Click File"), new Step.Look());
        rig.Brain.Then(Show(2, "Click Export"));
        rig.Brain.Then(new Step.Say("That was it."), new Step.Done());
        rig.Speak(How);
        await Up(rig, 1);
        Assert.Equal(("Click File", 1), (rig.Ring.Marks.Last().Caption, rig.Ring.Marks.Last().Control!.N));
        await rig.Until(() => rig.Stage.Now.Doing == Doing.Showing);
        Assert.Equal((Mode.Acting, "Your turn", true), (rig.Stage.Now.Mode, rig.Stage.Now.Line, rig.Stage.Now.Yours));
        Assert.False(rig.Keys.ActingNow);
        rig.Pc.Screen = Bar("New", "Export", "Print");
        Click(rig);
        Assert.False(rig.Ring.Up);                          // the ring is gone with the click, and covers nothing of what opens
        await Up(rig, 2);
        // While Claude thinks about the next one, the PC is still the owner's.
        Assert.All(rig.Stage.Shows.SkipWhile(s => s.Doing != Doing.Showing).TakeWhile(s => s.Line != "That was it."), s => Assert.True(s.Yours));
        Click(rig);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal((Mode.Answer, "That was it."), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Stage.Questions);
        Assert.Equal(3, rig.Prompt.Turns.Count);
        Assert.Contains(rig.FactsOf(1), f => f == "showed \"Click File\" and the owner did it");
        Assert.False(rig.Keys.GuidingNow || rig.Ring.Up);
    }

    [Fact]
    public async Task Where_is_it_ends_without_a_word_once_it_was_clicked()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Save is here"), new Step.Done());
        rig.Speak(Where);
        await Up(rig, 1);
        Click(rig);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        Assert.Single(rig.Prompt.Turns);
        Assert.DoesNotContain(rig.Stage.Shows, s => s.Mode is Mode.Answer or Mode.Error);
        Assert.Contains("the owner did it", rig.Conductor.Recent.All.Single().Outcome);
    }

    [Fact]
    public async Task The_first_click_is_not_taken_for_the_whole_way()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"), new Step.Done());
        rig.Brain.Then(new Step.Done());
        rig.Speak(How);
        await Up(rig, 1);
        Click(rig);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Contains(rig.FactsOf(1), f => f.StartsWith("the owner has done it: show what is next"));
        Assert.Equal(Runner.WasIt, rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Nobody_clicks_and_it_goes_quietly_after_a_minute()
    {
        using var rig = new Rig();
        rig.Settings = rig.Settings with { Speak = "always" };
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        await rig.Until(() => rig.Stage.Said.Contains("Click Save"));
        rig.Time.Advance(TimeSpan.FromSeconds(50));
        // Looking for it with the wheel is something.
        rig.Keys.Owner(new(TouchKind.Wheel));
        rig.Time.Advance(TimeSpan.FromSeconds(50));
        await Rig.Calm();
        Assert.True(rig.Ring.Up);
        rig.Time.Advance(TimeSpan.FromSeconds(11));
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 0);
        Assert.False(rig.Ring.Up || rig.Keys.GuidingNow);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        Assert.Equal(["Click Save"], rig.Stage.Said);
        Assert.Single(rig.Prompt.Turns);
        // It is no job that was stopped halfway, which would come along with everything that is asked next.
        Assert.Null(rig.Conductor.Recent.Unfinished());
    }

    [Fact]
    public async Task A_click_that_changes_nothing_costs_no_turn_and_the_ring_stays()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Brain.Then(new Step.Say("That was it."), new Step.Done());
        rig.Speak(How);
        await Up(rig, 1);
        var settles = rig.Pc.Settles;
        Aside(rig);
        await rig.Until(() => rig.Pc.Settles > settles);
        await rig.Until(() => true, stepMs: 0);
        Assert.True(rig.Ring.Up);
        Assert.Single(rig.Prompt.Turns);
        Assert.Single(rig.Ring.Marks);
        Click(rig);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal("That was it.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Another_way_is_seen_by_claude()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"), Show(2, "Then this"));
        rig.Brain.Then(Show(1, "Click Back"));
        rig.Speak(How);
        await Up(rig, 1);
        rig.Pc.Screen = Bar("Back", "Somewhere else");
        Aside(rig);
        await Up(rig, 2);
        Assert.Equal("Click Back", rig.Ring.Marks.Last().Caption);
        Assert.Contains(rig.FactsOf(1), f => f.Contains("the owner did something else"));
    }

    [Theory]
    [InlineData("esc")]
    [InlineData("stop")]
    [InlineData("wait")]
    [InlineData("volume")]
    [InlineData("new")]
    [InlineData("typed")]
    public async Task What_ends_it(string how)
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        rig.Brain.Then(new Step.Say("Hello."), new Step.Done());
        switch (how)
        {
            case "esc": rig.Keys.Esc(); break;
            case "volume": rig.Speak("open spotify"); break;
            case "new": rig.Speak("what does the mail from sam say"); break;
            case "typed": _ = rig.Conductor.SubmitAsync("what does the mail from sam say"); break;
            default: rig.Speak(how); break;
        }
        await rig.Until(() => !rig.Ring.Up && !rig.Keys.GuidingNow, "the ring to go");
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Single(rig.Ring.Marks);
        if (how is "esc" or "stop" or "wait") Assert.Equal("Stopped.", rig.Stage.Now.Line);
        // What is new stands by itself: the walk is over, and nobody goes on with both.
        if (how is "new" or "typed") Assert.Equal("what does the mail from sam say", rig.Prompt.Turns.Last().Request);
        Assert.Null(rig.Conductor.Recent.Unfinished());
    }

    [Fact]
    public async Task Done_said_aloud_is_as_good_as_a_click()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Brain.Then(new Step.Say("That was it."), new Step.Done());
        rig.Speak(How);
        await Up(rig, 1);
        rig.Speak("okay, what's next?");
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal("That was it.", rig.Stage.Now.Line);
        Assert.Equal(How, rig.Prompt.Turns.Last().Request);
    }

    [Fact]
    public async Task Words_about_the_ring_are_heard_together_with_the_request()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Brain.Then(Show(3, "Click Cancel"));
        rig.Speak(How);
        await Up(rig, 1);
        rig.Speak("I don't see it");
        await Up(rig, 2);
        Assert.Equal(How + ". I don't see it", rig.Prompt.Turns.Last().Request);
    }

    [Fact]
    public async Task While_the_owner_talks_the_minute_does_not_run_out()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        rig.Time.Advance(TimeSpan.FromSeconds(55));
        rig.Keys.Down();
        await rig.Conductor.SettledAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        await Rig.Calm();
        Assert.True(rig.Ring.Up);
    }

    // ---- a field ----

    [Fact]
    public async Task In_a_field_it_is_done_when_the_typing_stops()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Bar("Field Title", "Save");
        rig.Brain.Then(Show(1, "Type a title"), Show(2, "Click Save"));
        rig.Speak("teach me how to add an event");
        await Up(rig, 1);
        Click(rig);
        Assert.True(rig.Ring.Up);
        for (var i = 0; i < 5; i++) { rig.Time.Advance(TimeSpan.FromSeconds(1.5)); rig.Keys.Owner(new(TouchKind.Key)); }
        await Rig.Calm();
        Assert.Single(rig.Ring.Marks);
        rig.Time.Advance(Guide.Typed);
        await Up(rig, 2);
        Assert.Equal("Click Save", rig.Ring.Marks.Last().Caption);
        Assert.Single(rig.Prompt.Turns);                    // both were on the screen already
    }

    [Fact]
    public async Task A_double_click_is_one()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Double-click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        Click(rig);
        rig.Time.Advance(TimeSpan.FromMilliseconds(200));
        Click(rig);
        rig.Time.Advance(TimeSpan.FromMilliseconds(300));
        await Rig.Calm();
        Assert.Single(rig.Prompt.Turns);
        rig.Time.Advance(TimeSpan.FromMilliseconds(150));
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
    }

    // ---- out of sight ----

    [Fact]
    public async Task Out_of_sight_the_words_stand_under_the_orb_and_come_back()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        await rig.Until(() => rig.Stage.Now.Line == "Your turn");
        rig.Ring.See(false);
        await rig.Until(() => rig.Stage.Now.Line == "Click Save", stepMs: 0);
        rig.Ring.See(true);
        await rig.Until(() => rig.Stage.Now.Line == "Your turn", stepMs: 0);
        // It came back in time, so nobody looked.
        rig.Time.Advance(TimeSpan.FromSeconds(3));
        await Rig.Calm();
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task What_a_finger_did_is_seen_by_the_control_being_gone()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        rig.Pc.Screen = Bar("Something new");
        rig.Ring.See(false);
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
    }

    [Fact]
    public async Task A_control_that_is_only_covered_does_not_ask_claude_again_and_again()
    {
        using var rig = new Rig();
        rig.Ring.Seen = false;
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        for (var i = 0; i < 20; i++) { rig.Time.Advance(TimeSpan.FromSeconds(2)); await Task.Delay(2); }
        Assert.Single(rig.Prompt.Turns);
        Assert.True(rig.Ring.Up);
        Assert.Equal("Click Save", rig.Stage.Now.Line);
    }

    // ---- what Claude gets almost right ----

    [Fact]
    public async Task A_click_of_claudes_is_shown_and_not_done()
    {
        using var rig = new Rig();
        rig.Safety.Rule = (s, _, _) => s is Step.Show ? Verdict.Allow : new(Ruling.Ask, "Sure?");
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Type(2, "Sam"), new Step.Key(["ctrl", "s"]));
        rig.Speak("show me how to send this");
        await Up(rig, 1);
        Assert.Equal("Click Send", rig.Ring.Marks.Last().Caption);
        Click(rig);
        await Up(rig, 2);
        Assert.Equal(("Type Sam here", "Name"), (rig.Ring.Marks.Last().Caption, rig.Ring.Marks.Last().Control!.Label));
        Click(rig); rig.Keys.Owner(new(TouchKind.Key));
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        Assert.Contains(rig.FactsOf(1), f => f.Contains("the owner wants to do it themselves"));
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Stage.Questions);
    }

    [Fact]
    public async Task An_answer_in_words_that_names_the_button_becomes_a_ring()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Bar("Back", "Place order");
        rig.Brain.Then(new Step.Say("Press Place order to buy this."), new Step.Done());
        rig.Brain.Then(new Step.Say("That was it."), new Step.Done());
        rig.Speak("which button do I press to buy this");
        await Up(rig, 1);
        Assert.Equal(("Click Place order", "Place order"), (rig.Ring.Marks.Last().Caption, rig.Ring.Marks.Last().Control!.Label));
        Click(rig);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Steps);
        Assert.Single(rig.Ring.Marks);
    }

    [Fact]
    public async Task An_answer_in_words_to_another_kind_of_request_stays_words()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Bar("Back", "Place order");
        rig.Brain.Then(new Step.Say("Press Place order to buy this."), new Step.Done());
        rig.Speak("what does this page want from me");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Answer);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Empty(rig.Ring.Marks);
        Assert.Equal("Press Place order to buy this.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Do_it_for_me_does_it()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("no, you do it");
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.False(rig.Ring.Up);
    }

    [Fact]
    public async Task The_words_win_over_a_wrong_number()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Cancel to go back"));
        rig.Speak(How);
        await Up(rig, 1);
        Assert.Equal("Cancel", rig.Ring.Marks.Last().Control!.Label);
    }

    [Fact]
    public async Task The_last_line_in_a_ring_is_said()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "The PDF is saved. That was it."));
        await rig.Ask(How);
        Assert.Empty(rig.Ring.Marks);
        Assert.Equal("The PDF is saved. That was it.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_number_that_is_not_there_is_a_miss()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(40, "Click it"));
        rig.Brain.Then(new Step.Say("There is no such button."), new Step.Done());
        await rig.Ask(How);
        Assert.Empty(rig.Ring.Marks);
        Assert.Contains(rig.FactsOf(1), f => f.Contains("control 40 is not on the list"));
    }

    [Fact]
    public async Task Without_a_ring_it_is_said_instead()
    {
        using var rig = new Rig();
        rig.Conductor.Ring = null;
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Brain.Then(new Step.Say("At the top left."), new Step.Done());
        await rig.Ask(How);
        Assert.Contains(rig.FactsOf(1), f => f.Contains("say where it is instead"));
    }

    [Fact]
    public async Task A_place_in_the_picture_gets_a_ring_too()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.See());
        rig.Brain.Then(new Step.Show(null, "Click here", 320, 200));
        rig.Speak(How);
        await Up(rig, 1);
        var mark = rig.Ring.Marks.Last();
        Assert.Null(mark.Control);
        Assert.InRange(mark.Place.MidX, 955, 965);
        Assert.InRange(mark.Place.MidY, 595, 605);
    }

    /// <summary>Text that was recognised in a picture is a target with a place and nothing behind it: whatever the owner clicks beside it, Claude looks.</summary>
    [Fact]
    public async Task What_is_not_among_the_controls_any_more_is_looked_for_by_claude()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Speak(How);
        await Up(rig, 1);
        rig.Pc.Screen = rig.Pc.Screen with { Controls = [] };
        Aside(rig);
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        Assert.False(rig.Pc.Steps.Any());
    }

    [Fact]
    public async Task A_place_without_a_picture_brings_one()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Show(null, "Click here", 320, 200));
        await rig.Ask(How);
        Assert.Empty(rig.Ring.Marks);
        Assert.Equal(1, rig.Pc.Pictures);
    }

    // ---- the most of everything ----

    [Fact]
    public async Task A_walk_has_an_end_and_can_go_on_from_there()
    {
        using var rig = new Rig();
        var page = 0;
        rig.Brain.Always = _ => [Show(1, "Click on"), new Step.Look()];
        rig.Speak(How);
        for (var i = 1; i <= Limits.Shows; i++)
        {
            await Up(rig, i);
            rig.Pc.Screen = Bar("Page " + ++page);
            Click(rig);
        }
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(Limits.Shows, rig.Ring.Marks.Count);
        Assert.StartsWith("That is as far as I show the way", rig.Stage.Now.Line);
        Assert.NotNull(rig.Conductor.Recent.Unfinished());
    }

    [Fact]
    public async Task The_time_the_owner_takes_does_not_count_against_the_request()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"));
        rig.Brain.Then(new Step.Say("That was it."), new Step.Done());
        rig.Speak(How);
        await Up(rig, 1);
        for (var i = 0; i < 10; i++) { rig.Time.Advance(TimeSpan.FromSeconds(50)); rig.Keys.Owner(new(TouchKind.Wheel)); }
        await Rig.Calm();
        Assert.True(rig.Conductor.Busy && rig.Ring.Up);
        Click(rig);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal("That was it.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task What_claude_does_itself_is_its_own_again()
    {
        using var rig = new Rig();
        rig.Brain.Then(Show(1, "Click Save"), new Step.Open("Word"), new Step.Look());
        rig.Speak(How);
        await Up(rig, 1);
        Click(rig);
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        Assert.Contains(rig.Stage.Shows, s => s is { Line: "Opening Word", Yours: false });
        await rig.Until(() => !rig.Conductor.Busy);
    }
}
