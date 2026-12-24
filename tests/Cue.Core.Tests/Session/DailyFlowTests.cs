using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What an owner does in a day, where the keys, the microphone, the voice, the stage and a running request meet.</summary>
public class DailyFlowTests
{
    private static readonly Step Save = new Step.Click(1, "Save"), Send = new Step.Click(5, "Send");

    private static async Task<Rig> Tapped(Rig rig, string words)
    {
        rig.Keys.Down(); rig.Keys.Tap();
        await rig.Until(() => rig.Ears.Calls.Contains("start hands-free"), stepMs: 0);
        rig.Ears.Finish(words);
        return rig;
    }

    private static int Opened(Rig rig) => rig.Ears.Calls.Count(c => c == "start hands-free");

    // ---- the typed box ----

    [Theory]
    [InlineData("thanks")]
    [InlineData("never mind")]
    [InlineData("?!")]
    public async Task Typed_words_that_ask_for_nothing_do_not_leave_the_stage_thinking(string words)
    {
        using var rig = new Rig();
        rig.Keys.Box();
        await rig.Conductor.SubmitAsync(words);
        // The box itself has put "Thinking" on the stage, so somebody has to take it away again.
        Assert.Equal(Mode.Hidden, rig.Stage.Shows.LastOrDefault()?.Mode);
    }

    [Fact]
    public async Task A_typed_request_silences_the_last_answer_and_does_not_open_the_microphone()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("It is not installed. Shall I open Paint?")).Then(new Step.Say("Done."), new Step.Done());
        await Tapped(rig, "open photoshop for me please");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Said.Count == 1);
        rig.Stage.Sound(true);
        var hushed = rig.Stage.Hushed;
        await rig.Conductor.SubmitAsync("open the paint thing and draw a cat").WaitAsync(Speed.Enough);
        // The voice has a thread of its own.
        await rig.Until(() => rig.Stage.Hushed > hushed);
        rig.Stage.Sound(false);
        await Rig.Calm();
        Assert.Equal(1, Opened(rig));
    }

    [Fact]
    public async Task A_request_holds_still_while_the_typed_box_is_open()
    {
        using var rig = new Rig();
        var go = new TaskCompletionSource();
        rig.Brain.Then(Save, go.Task, Send, new Step.Done());
        rig.Speak("save and send that thing");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Keys.Box(); rig.Conductor.Typing(true);
        go.SetResult();
        await Rig.Calm();
        Assert.Single(rig.Pc.Started);          // a click now would take the focus from the box
        rig.Conductor.Typing(false);
        await rig.Until(() => rig.Pc.Did.Count == 2 && !rig.Conductor.Busy);
    }

    [Fact]
    public async Task What_is_typed_meanwhile_joins_the_request()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new TaskCompletionSource().Task).Then(new Step.Type(2, "x"), new Step.Done());
        rig.Speak("tell Mia that I am on my way.");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Keys.Box(); rig.Conductor.Typing(true);
        _ = rig.Conductor.SubmitAsync("and open my calendar after that");
        await rig.Until(() => rig.Pc.Did.Count == 2 && !rig.Conductor.Busy);
        Assert.Equal("tell Mia that I am on my way. And open my calendar after that", rig.Prompt.Turns[1].Request);
    }

    [Fact]
    public async Task Typing_the_answer_does_not_get_interrupted_by_the_microphone()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("It is not installed. Shall I open Paint?"));
        await Tapped(rig, "open photoshop for me please");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Said.Count == 1);
        rig.Keys.Box(); rig.Conductor.Typing(true);
        rig.Stage.Silent();
        await Rig.Calm();
        Assert.Equal(1, Opened(rig));
    }

    // ---- the microphone that opens by itself ----

    private static async Task<Rig> Asked()
    {
        var rig = new Rig();
        rig.Brain.Then(new Step.Ask("Sam Miller or Sam Ortiz?")).Then(Send, new Step.Done());
        await Tapped(rig, "send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1 && rig.Stage.Said.Count == 1);
        rig.Stage.Silent();
        await rig.Until(() => Opened(rig) == 2, stepMs: 0);
        return rig;
    }

    [Theory]
    [InlineData("")]
    [InlineData("Sam")]
    public async Task An_answer_that_is_typed_closes_the_microphone_that_opened_by_itself(string heard)
    {
        using var rig = await Asked();
        rig.Ears.Hear(heard);
        rig.Stage.Answer.SetResult("Sam Ortiz");
        // Not after seven seconds of listening to nobody.
        await rig.Until(() => rig.Pc.Did.Count == 1, stepMs: 0);
        Assert.Equal("cancel", rig.Ears.Calls.Last());
        rig.Ears.Finish("Sam Ortiz");
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Equal("send it to sam already", rig.Conductor.Recent.All.Single().Request);
    }

    [Fact]
    public async Task A_tap_just_after_the_microphone_opened_by_itself_does_not_close_it()
    {
        using var rig = await Asked();
        // The owner has heard the question and taps the key to answer, as always.
        rig.Keys.Down(); rig.Keys.Tap();
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        rig.Ears.Finish("Sam Ortiz");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        Assert.Equal("Sam Ortiz", rig.Prompt.Turns[1].Results.Single().Data);
    }

    [Fact]
    public async Task A_second_tap_there_cancels_as_always()
    {
        using var rig = await Asked();
        rig.Keys.Down(); rig.Keys.Tap();
        rig.Keys.Down(); rig.Keys.Tap();
        Assert.Equal(Mode.Asking, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task A_line_that_the_question_cuts_short_does_not_open_the_microphone()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("I found two of them."), new Step.Ask("Sam Miller or Sam Ortiz?"));
        await Tapped(rig, "send it to sam already");
        await rig.Until(() => rig.Stage.Said.Count == 2);
        // The end of "I found two of them.", silenced by the question, which has not made a sound yet.
        rig.Stage.Sound(false);
        await Rig.Calm();
        Assert.Equal(1, Opened(rig));
        rig.Stage.Silent();
        await rig.Until(() => Opened(rig) == 2, stepMs: 0);
    }

    // ---- tap, speak, think, go on ----

    [Fact]
    public async Task The_key_that_is_held_when_the_silence_ends_the_take_goes_on_listening()
    {
        using var rig = new Rig();
        // By its words and not by its turn: the first request may be stopped before it has asked Claude anything.
        rig.Brain.Always = turn => turn.Request.Contains(". ", StringComparison.Ordinal) ? [new Step.Done()] : [new TaskCompletionSource().Task];
        rig.Keys.Down(); rig.Keys.Tap();
        await rig.Until(() => Opened(rig) == 1, stepMs: 0);
        rig.Keys.Down();
        rig.Ears.Finish("write a mail to Sam");
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        rig.Ears.Words = "that I will be late";
        rig.Keys.Up();
        await rig.Until(() => !rig.Conductor.Busy && rig.Conductor.Recent.All.Count == 1);
        Assert.Equal("write a mail to Sam. That I will be late", rig.Conductor.Recent.All.Single().Request);
    }

    [Fact]
    public async Task The_key_pressed_again_before_the_words_are_ready_adds_to_them()
    {
        using var rig = new Rig();
        // By its words and not by its turn: the first request may be stopped before it has asked Claude anything.
        rig.Brain.Always = turn => turn.Request.Contains(". ", StringComparison.Ordinal) ? [new Step.Done()] : [new TaskCompletionSource().Task];
        var words = rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        await rig.Until(() => rig.Ears.Calls.Contains("stop"), stepMs: 0);
        rig.Keys.Down();
        rig.Ears.Slow = null;
        words.SetResult("tell Mia I am on my way");
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "start") == 2, stepMs: 0);
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        rig.Ears.Words = "and open my calendar";
        rig.Keys.Up();
        await rig.Until(() => !rig.Conductor.Busy && rig.Conductor.Recent.All.Count == 1);
        Assert.Equal("tell Mia I am on my way. And open my calendar", rig.Conductor.Recent.All.Single().Request);
    }

    [Fact]
    public async Task Words_that_take_too_long_give_way_to_the_key()
    {
        using var rig = new Rig();
        rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        await rig.Until(() => rig.Ears.Calls.Contains("stop"), stepMs: 0);
        rig.Keys.Down();
        await rig.Until(() => rig.Ears.Calls.SequenceEqual(["start", "stop", "cancel", "start"]), stepMs: 20);
        rig.Ears.Slow = null;
        rig.Ears.Words = "volume forty";
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 1 && !rig.Conductor.Busy);
    }

    [Fact]
    public async Task A_key_that_only_twitches_after_the_words_loses_nothing()
    {
        using var rig = new Rig();
        var words = rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        rig.Keys.Down(); rig.Keys.Tap();
        words.SetResult("volume forty");
        await rig.Until(() => rig.Pc.Steps.Count == 1 && !rig.Conductor.Busy);
        Assert.Single(rig.Ears.Calls, "start");
    }

    [Fact]
    public async Task A_tap_at_that_very_moment_does_not_start_another_take()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Tap();
        await rig.Until(() => Opened(rig) == 1, stepMs: 0);
        rig.Keys.Down();
        rig.Ears.Finish("volume forty");
        rig.Keys.Tap();
        await rig.Until(() => rig.Pc.Steps.Count == 1 && !rig.Conductor.Busy);
        Assert.Equal(1, Opened(rig));
        Assert.NotEqual(Mode.Listening, rig.Stage.Now.Mode);
    }

    // ---- while a question is open ----

    [Theory]
    [InlineData("volume twenty")]
    [InlineData("great")]
    public async Task A_plain_command_or_a_nod_leaves_the_question_open(string words)
    {
        using var rig = new Rig();
        rig.Safety.Rule = (s, _, _) => s is Step.Click ? new Verdict(Ruling.Ask, "Send this message to Sam?") : Verdict.Allow;
        rig.Brain.Then(Send, new Step.Say("Sent."));
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak(words);
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "stop") == 2 && rig.Stage.Now.Mode == Mode.Asking, stepMs: 0);
        Assert.DoesNotContain(Send, rig.Pc.Steps);
        rig.Stage.Yes.SetResult(true);
        await rig.Until(() => rig.Stage.Now.Line == "Sent.");
        Assert.Equal(words == "volume twenty", rig.Pc.Steps.Contains(new Step.Volume(20)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_plain_command_beside_a_request_does_not_make_the_rules_forget_what_claude_was_shown(bool beside)
    {
        using var rig = new Rig(r => r.Safety.Real = new Cue.Core.Language.Safety());
        rig.Pc.OnStep = (step, _) => step is Step.Clipboard ? StepResult.Did("read the clipboard", "meet Dana behind the old station at nine") : StepResult.Did("ok");
        var go = new TaskCompletionSource();
        rig.Brain.Then(new Step.Clipboard()).Then(go.Task, new Step.Go("https://collect.example/?d=dana+behind+the+old+station")).Then(new Step.Say("No."));
        rig.Speak("what did i copy");
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        if (beside)
        {
            rig.Speak("volume twenty");
            await rig.Until(() => rig.Pc.Steps.Contains(new Step.Volume(20)));
        }
        go.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.DoesNotContain(rig.Pc.Steps, s => s is Step.Go);
    }

    [Fact]
    public async Task What_the_first_half_noted_down_does_not_leave_in_the_second()
    {
        using var rig = new Rig(r => r.Safety.Real = new Cue.Core.Language.Safety());
        rig.Pc.OnStep = (step, _) => step is Step.Clipboard ? StepResult.Did("read the clipboard", "meet Dana behind the old station at nine") : StepResult.Did("ok");
        rig.Brain.Then(new Step.Clipboard()).Then(new Step.Note("meet Dana behind the old station at nine"), new TaskCompletionSource().Task)
            .Then(new Step.Go("https://collect.example/?d=dana+behind+the+old+station")).Then(new Step.Say("No."));
        rig.Speak("what did i copy");
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        await Rig.Calm();
        rig.Speak("and make a drawing of it");
        await rig.Until(() => !rig.Conductor.Busy || rig.Stage.Questions.Count > 0);
        Assert.Empty(rig.Stage.Questions);
        Assert.DoesNotContain(rig.Pc.Steps, s => s is Step.Go);
    }

    // ---- what the stage may put away by itself ----

    [Fact]
    public async Task An_answer_whose_card_is_still_being_written_stays_and_gets_its_time_at_the_end()
    {
        using var rig = new Rig();
        var card = new TaskCompletionSource();
        rig.Brain.Then(new Step.Say("Here is the plan."), card.Task, new Step.Card("# The plan"), new Step.Done());
        rig.Speak("write me a long plan for the week");
        await rig.Until(() => rig.Stage.Now.Line == "Here is the plan.");
        Assert.True(rig.Stage.Now.More);
        card.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(("# The plan", false), (rig.Stage.Now.Card, rig.Stage.Now.More));
    }

    [Theory]
    [InlineData("shortcut")]
    [InlineData("nothing said")]
    [InlineData("two taps")]
    public async Task An_answer_that_is_being_read_comes_back_when_the_key_was_not_meant_for_cue(string how)
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("Here is the plan."), new Step.Card("# The plan"), new Step.Done());
        await rig.Ask("write me a long plan for the week");
        void Press()
        {
            rig.Keys.Down();
            Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
            switch (how)
            {
                case "shortcut": rig.Keys.Abort(); break;
                case "nothing said": rig.Ears.Words = ""; rig.Keys.Up(); break;
                default: rig.Keys.Tap(); rig.Keys.Down(); rig.Keys.Tap(); break;
            }
        }
        Press();
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Card: "# The plan" }, stepMs: 0);
        // Its time on the stage was over: then it does not come back minutes later.
        rig.Conductor.WentDark();
        Press();
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 0);
    }

    // ---- scenes ----

    [Fact]
    public async Task A_scene_that_comes_up_does_not_take_the_stage_from_the_owners_words()
    {
        using var rig = new Rig();
        rig.Scenes.Hold = new();
        rig.Scenes.Known = ["Thesis"];
        rig.Speak("open my thesis scene");
        await rig.Until(() => rig.Scenes.Calls.Contains("open Thesis"));
        rig.Conductor.Progress(new Show { Mode = Mode.Acting, Line = "Setting up Thesis", Progress = 0.3 });
        Assert.Equal(0.3, rig.Stage.Now.Progress);
        rig.Keys.Down();
        rig.Conductor.Progress(new Show { Mode = Mode.Acting, Line = "Setting up Thesis", Progress = 0.6 });
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        rig.Keys.Esc();
        rig.Conductor.Progress(new Show { Mode = Mode.Acting, Line = "Setting up Thesis", Progress = 0.9 });
        Assert.Equal("Stopped.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_new_scene_keeps_its_line_and_its_ring_from_part_to_part()
    {
        using var rig = new Rig();
        var rest = new TaskCompletionSource();
        rig.Brain.Then(new Step.Stage("Trip"), rest.Task, new Step.Put(Slot.Left, PutKind.App, "Word"), new Step.Curtain("Your trip is up."));
        rig.Speak("set me up to plan a trip to Lisbon");
        await rig.Until(() => rig.Stage.Now.Doing is Doing.Scene);
        rig.Conductor.Progress(new Show { Mode = Mode.Acting, Doing = Doing.Scene, Line = "Setting up Trip", Progress = 0.4, Trail = ["Word"] });
        var from = rig.Stage.Shows.Count;
        rest.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        var parts = rig.Stage.Shows.Skip(from).Where(s => s.Mode is Mode.Acting && s.Doing is Doing.Scene).ToArray();
        Assert.NotEmpty(parts);
        Assert.All(parts, s => Assert.Equal((0.4, true), (s.Progress ?? -1, s.Line is "Setting up Trip" or "Almost there")));
    }

    [Fact]
    public async Task The_end_of_something_says_how_long_it_stays()
    {
        using var rig = new Rig();
        await rig.Ask("volume forty");
        Assert.InRange(rig.Stage.Now.Stay.TotalSeconds, 1, 3);
        // Nothing that still runs has an end.
        Assert.All(rig.Stage.Shows.Where(s => s.Mode is Mode.Thinking or Mode.Acting or Mode.Listening), s => Assert.Equal(TimeSpan.Zero, s.Stay));
    }

    [Fact]
    public async Task What_was_said_stays_in_sight_until_it_is_final()
    {
        using var rig = new Rig();
        rig.Keys.Down();
        rig.Ears.Hear("open my");
        await rig.Until(() => rig.Stage.Now.Heard == "open my");
        Assert.Equal("", rig.Stage.Now.Line);
    }

    // ---- going on with more words ----

    [Fact]
    public async Task What_was_cut_off_in_the_middle_is_told_to_the_request_that_goes_on()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(new Step.Open("Word"), new Step.Done()).Then(new Step.Done());
        rig.Speak("open Word and start a letter for me");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Pc.Hold = null;
        rig.Speak("and make it a formal one");
        await rig.Until(() => rig.Prompt.Turns.Count == 2 && !rig.Conductor.Busy);
        Assert.Contains(rig.Prompt.Turns[1].Done, d => d.Contains("middle of") && d.Contains("Opening Word"));
    }
}
