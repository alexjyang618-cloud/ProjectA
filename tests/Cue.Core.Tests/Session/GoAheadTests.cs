using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>"Everything else": whoever wants to be asked before anything is done is asked once for a request, and not at every click.</summary>
public class GoAheadTests
{
    private const string Request = "tidy up this page for me please", Question = "Go ahead with “tidy up this page for me please”? I ask once for this request.";
    private static readonly Step[] Job = [new Step.Click(1, "Save"), new Step.Type(2, "Lunch"), new Step.Open("Spotify"), new Step.Done()];

    private static Rig New(Kinds asks = Levels.All, string speak = "never") => new(r => r.Settings = new Settings { Asks = asks, Speak = speak });
    /// <summary>The answer to the question that is open, and a new one for the next.</summary>
    private static void Answer(Rig rig, bool yes)
    {
        var open = rig.Stage.Yes;
        rig.Stage.Yes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        open.SetResult(yes);
    }
    private static Task Asked(Rig rig, int times = 1) => rig.Until(() => rig.Stage.Questions.Count == times && rig.Stage.Now.Mode == Mode.Asking, $"question {times}");
    private static Task Over(Rig rig) => rig.Until(() => !rig.Conductor.Busy, "the request to end");

    [Fact]
    public async Task It_is_asked_once_before_the_first_step_and_then_the_request_runs_on()
    {
        using var rig = New();
        rig.Brain.Then(Job);
        rig.Speak(Request);
        await Asked(rig);
        // What was heard, and what comes first.
        Assert.Equal((Question, "It begins with: Clicking “Save”"), (rig.Stage.Questions.Single(), rig.Stage.Details.Single()));
        Assert.Empty(rig.Pc.Started);
        Answer(rig, true);
        await Over(rig);
        Assert.Equal(Job.SkipLast(1), rig.Pc.Steps);
        Assert.Single(rig.Stage.Questions);
        // The next request is another one.
        rig.Brain.Then(Job);
        rig.Speak("and now do the other page as well");
        await Asked(rig, 2);
        Answer(rig, false);
        await Over(rig);
    }

    [Fact]
    public async Task A_no_ends_the_request_and_nothing_was_done()
    {
        using var rig = New();
        rig.Brain.Then(Job);
        rig.Speak(Request);
        await Asked(rig);
        Answer(rig, false);
        await Over(rig);
        Assert.Equal((Mode.Answer, "Okay, I left it."), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        Assert.Empty(rig.Pc.Started);
        Assert.False(rig.Keys.Acting);
        Assert.Single(rig.Prompt.Turns);
        Assert.Contains("the owner said no", rig.Conductor.Recent.All.Single().Outcome);
        // Not the kind of end that "keep going" goes on from.
        Assert.Null(rig.Conductor.Recent.Unfinished());
    }

    [Theory]
    [InlineData("yes", 3)] [InlineData("go ahead", 3)] [InlineData("no", 0)] [InlineData("don't", 0)] [InlineData("stop", 0)]
    public async Task It_can_be_answered_by_voice(string words, int done)
    {
        using var rig = New(speak: "always");
        rig.Brain.Then(Job);
        rig.Speak(Request);
        await Asked(rig);
        // It is said aloud too, and the talk key answers it.
        Assert.Equal(Question, rig.Stage.Said.Last());
        rig.Speak(words);
        await Over(rig);
        Assert.Equal(done, rig.Pc.Steps.Count);
        Assert.Single(rig.Stage.Questions);
    }

    [Fact]
    public async Task Looking_reading_and_answering_need_no_question()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Read()).Then(new Step.Scroll(5), new Step.Look()).Then(new Step.Find("lease")).Then(new Step.Say("It is a page about boats."), new Step.Done());
        await rig.Ask(Request);
        Assert.Empty(rig.Stage.Questions);
        Assert.Equal("It is a page about boats.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Looking_first_does_not_use_the_question_up()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Read()).Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak(Request);
        await Asked(rig);
        Assert.Empty(rig.Pc.Started);
        Answer(rig, true);
        await Over(rig);
        Assert.Equal([new Step.Click(1, "Save")], rig.Pc.Steps);
    }

    /// <summary>The owner said the step itself: there is nothing in between that could have made something else of it.</summary>
    [Theory]
    [InlineData("volume 40")] [InlineData("open Spotify")] [InlineData("open my thesis scene")] [InlineData("set a timer for five minutes")]
    public async Task What_is_done_at_once_was_the_owners_own_word(string words)
    {
        using var rig = New();
        await rig.Ask(words);
        Assert.Empty(rig.Stage.Questions);
        Assert.Empty(rig.Prompt.Turns);
        Assert.True(rig.Pc.Steps.Count + rig.Scenes.Calls.Count + rig.Conductor.Timers.All.Count > 0);
    }

    [Fact]
    public async Task What_did_not_work_at_once_and_goes_to_Claude_is_asked_about()
    {
        using var rig = New();
        rig.Pc.OnStep = (s, _) => s is Step.Open { What: "Spotify" } ? StepResult.Miss("Spotify did not start") : StepResult.Did("clicked");
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("open Spotify");
        await Asked(rig);
        Assert.Equal("Go ahead with “open Spotify”? I ask once for this request.", rig.Stage.Questions.Single());
        Answer(rig, true);
        await Over(rig);
        Assert.Equal(new Step.Click(1, "Save"), rig.Pc.Steps[^1]);
    }

    // ---- beside the other kinds ----

    [Fact]
    public async Task What_is_risky_still_gets_its_own_question()
    {
        using var rig = New();
        rig.Safety.Rule = (s, _, _) => s is Step.Click { N: 3 } ? Verdict.Ask(Kinds.Send, "Send it?") : Verdict.Allow;
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Click(3, "Cancel"), new Step.Click(1, "Save"), new Step.Done());
        rig.Speak(Request);
        await Asked(rig);
        Answer(rig, true);
        await Asked(rig, 2);
        Assert.Equal("Send it?", rig.Stage.Questions.Last());
        Assert.Single(rig.Pc.Steps);
        Answer(rig, true);
        await Over(rig);
        Assert.Equal((3, 2), (rig.Pc.Steps.Count, rig.Stage.Questions.Count));
    }

    /// <summary>"Delete this draft": one step and one question, not two in a row.</summary>
    [Fact]
    public async Task A_risky_first_step_is_asked_about_once()
    {
        using var rig = New();
        rig.Safety.Rule = (s, _, _) => s is Step.Click { N: 3 } ? Verdict.Ask(Kinds.Delete, "Delete it?") : Verdict.Allow;
        rig.Brain.Then(new Step.Click(3, "Cancel"), new Step.Click(1, "Save"), new Step.Done());
        rig.Speak(Request);
        await Asked(rig);
        Answer(rig, true);
        await Over(rig);
        Assert.Equal(["Delete it?"], rig.Stage.Questions);
        Assert.Equal(2, rig.Pc.Steps.Count);
    }

    /// <summary>To let Claude read the clipboard is a yes to reading.</summary>
    [Fact]
    public async Task A_yes_to_a_look_is_no_yes_to_the_rest()
    {
        using var rig = New();
        rig.Safety.Rule = (s, _, _) => s is Step.Clipboard ? Verdict.Ask(Kinds.Secure, "Let Claude read it?") : Verdict.Allow;
        rig.Brain.Then(new Step.Clipboard()).Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak(Request);
        await Asked(rig);
        Answer(rig, true);
        await Asked(rig, 2);
        Assert.Equal(Question, rig.Stage.Questions.Last());
        Answer(rig, true);
        await Over(rig);
        Assert.Equal(new Step.Click(1, "Save"), rig.Pc.Steps[^1]);
    }

    /// <summary>With only this one on, a risky step is like any other: it needs the one question, and none of its own.</summary>
    [Fact]
    public async Task It_covers_the_kinds_that_are_off()
    {
        using var rig = new Rig(r => { r.Settings = new Settings { Asks = Kinds.Rest, Speak = "never" }; r.Safety.Real = new(); });
        rig.Pc.Screen = Screens.Of("Mail", "mail.exe", 100, "A draft", ("button", "Delete"), ("button", "Close draft"));
        rig.Brain.Then(new Step.Click(1, "Delete"), new Step.Done());
        rig.Speak(Request);
        await Asked(rig);
        Assert.Equal(Question, rig.Stage.Questions.Single());
        Answer(rig, true);
        await Over(rig);
        Assert.Single(rig.Pc.Steps);
        Assert.Single(rig.Stage.Questions);
    }

    [Theory]
    [InlineData(Kinds.None)] [InlineData(Kinds.Pay | Kinds.Send)] [InlineData(Levels.Careful)]
    public async Task Without_it_nobody_is_asked_about_a_click(Kinds asks)
    {
        using var rig = New(asks);
        rig.Brain.Then(Job);
        await rig.Ask(Request);
        Assert.Empty(rig.Stage.Questions);
        Assert.Equal(3, rig.Pc.Steps.Count);
    }

    /// <summary>The rules leave the question to the runner's settings where the runner has one of its own.</summary>
    [Theory]
    [InlineData(Kinds.Delete, 1)] [InlineData(Kinds.Pay, 0)] [InlineData(Kinds.None, 0)]
    public async Task A_scene_is_replaced_with_a_question_when_deleting_is_asked_about(Kinds asks, int questions)
    {
        using var rig = New(asks);
        rig.Scenes.Taken = "Thesis";
        rig.Stage.Yes.SetResult(true);
        await rig.Ask("save this as thesis");
        Assert.Equal(questions, rig.Stage.Questions.Count);
        Assert.Contains(rig.Scenes.Calls, c => c.StartsWith("save", StringComparison.OrdinalIgnoreCase));
    }

    // ---- a request that is longer than one run ----

    [Fact]
    public async Task Words_on_top_of_it_do_not_ask_again()
    {
        using var rig = New();
        var more = new TaskCompletionSource();
        rig.Brain.Then(new Step.Click(1, "Save"), more.Task, new Step.Done());
        rig.Brain.Then(new Step.Type(2, "Lunch"), new Step.Done());
        rig.Speak(Request);
        await Asked(rig);
        Answer(rig, true);
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        rig.Speak("and put lunch into the second field");
        await rig.Until(() => rig.Pc.Steps.Count == 2 && !rig.Conductor.Busy, "the added words to be done");
        Assert.Equal([new Step.Click(1, "Save"), new Step.Type(2, "Lunch")], rig.Pc.Steps);
        Assert.Single(rig.Stage.Questions);
    }

    [Fact]
    public async Task Keep_going_goes_on_with_the_yes_that_was_given()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Brain.Then(new Step.Type(2, "Lunch"), new Step.Done());
        rig.Speak(Request);
        await Asked(rig);
        Answer(rig, true);
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        rig.Keys.Esc();
        await Over(rig);
        rig.Speak("keep going");
        await rig.Until(() => rig.Pc.Steps.Count == 2 && !rig.Conductor.Busy);
        Assert.Single(rig.Stage.Questions);
    }

    [Fact]
    public async Task Keep_going_asks_when_nobody_had_answered()
    {
        using var rig = New();
        rig.Brain.Then(Job).Then(Job);
        rig.Speak(Request);
        await Asked(rig);
        await rig.Until(() => rig.Stage.Now.Line.StartsWith("Nobody answered", StringComparison.Ordinal), "the question to be given up", 2_000);
        Assert.Empty(rig.Pc.Started);
        rig.Speak("keep going");
        await Asked(rig, 2);
        Assert.Equal(Question, rig.Stage.Questions.Last());
        Answer(rig, true);
        await Over(rig);
        Assert.Equal(3, rig.Pc.Steps.Count);
    }

    /// <summary>"Go on with ...?" is the same question: a second one behind it would be about nothing new.</summary>
    [Fact]
    public async Task A_yes_to_going_on_with_an_older_job_is_enough()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak(Request);
        await Asked(rig);
        rig.Keys.Esc();
        await Over(rig);
        Assert.Empty(rig.Pc.Started);
        // Something else was worked on since, so an old job may be the last thing they want now.
        rig.Brain.Then(new Step.Say("Four."), new Step.Done());
        await rig.Ask("how many windows are there on this page");
        rig.Brain.Then(new Step.Type(2, "Lunch"), new Step.Done());
        rig.Stage.Yes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Speak("keep going");
        await Asked(rig, 2);
        Assert.StartsWith("Go on with “tidy up", rig.Stage.Questions.Last());
        Answer(rig, true);
        await Over(rig);
        Assert.Equal(new Step.Type(2, "Lunch"), rig.Pc.Steps[^1]);
        Assert.Equal(2, rig.Stage.Questions.Count);
    }

    // ---- routines, scenes, dictation, reminders ----

    [Fact]
    public async Task A_routine_is_asked_about_once_and_not_at_each_of_its_steps()
    {
        using var rig = New();
        Assert.Null(rig.Conductor.Routines.Save("Focus time", ["volume 20", "press the big button", "press the other button"]));
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Brain.Then(new Step.Click(3, "Cancel"), new Step.Done());
        rig.Speak("focus time");
        await Asked(rig);
        Assert.Equal(("Go ahead with the routine Focus time? I ask once for all of it.", "Now: press the big button\nIt begins with: Clicking “Save”"), (rig.Stage.Questions.Single(), rig.Stage.Details.Single()));
        Assert.Equal([new Step.Volume(20)], rig.Pc.Steps);
        Answer(rig, true);
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.");
        Assert.Equal(3, rig.Pc.Steps.Count);
        Assert.Single(rig.Stage.Questions);
        // The next time is another time.
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("focus time");
        await Asked(rig, 2);
        Answer(rig, false);
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Mode == Mode.Answer);
        Assert.Equal("Focus time stopped at step 2, “press the big button”: you said no.", rig.Stage.Now.Line);
    }

    /// <summary>A yes to one mail is no yes to the steps of the routine that follow.</summary>
    [Fact]
    public async Task A_risky_step_of_a_routine_does_not_answer_for_the_others()
    {
        using var rig = New();
        rig.Safety.Rule = (s, _, _) => s is Step.Click { N: 3 } ? Verdict.Ask(Kinds.Send, "Send it?") : Verdict.Allow;
        Assert.Null(rig.Conductor.Routines.Save("Focus time", ["send the first", "press the big button"]));
        rig.Brain.Then(new Step.Click(3, "Cancel"), new Step.Done());
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("focus time");
        await Asked(rig);
        Answer(rig, true);
        await Asked(rig, 2);
        Assert.Equal(["Send it?", "Go ahead with the routine Focus time? I ask once for all of it."], rig.Stage.Questions);
        Answer(rig, true);
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.");
    }

    [Fact]
    public async Task A_new_scene_is_asked_about_before_anything_opens()
    {
        using var rig = New();
        Step[] scene = [new Step.Stage("Trip"), new Step.Put(Slot.Left, PutKind.App, "Notion"), new Step.Put(Slot.Right, PutKind.App, "Word"), new Step.Curtain("Your trip is up."), new Step.Done()];
        rig.Brain.Then(scene);
        rig.Speak("set me up to plan the trip to lisbon");
        await Asked(rig);
        Assert.Equal("It begins with: Setting up “Trip”", rig.Stage.Details.Single());
        Assert.Empty(rig.Scenes.Calls);
        Answer(rig, true);
        await Over(rig);
        Assert.Single(rig.Stage.Questions);
        Assert.Equal("Your trip is up.", rig.Stage.Now.Line);
        // And with a no nothing is left half set up.
        rig.Brain.Then(scene);
        var before = rig.Scenes.Calls.Count;
        rig.Speak("set me up to plan the trip to porto");
        await Asked(rig, 2);
        Answer(rig, false);
        await Over(rig);
        Assert.Equal(before, rig.Scenes.Calls.Count);
    }

    [Fact]
    public async Task Dictated_words_are_the_owners_own_and_never_asked_about()
    {
        using var rig = New();
        rig.Ears.Words = "Hello there.";
        rig.Keys.DownToDictate();
        rig.Keys.UpFromDictate();
        await rig.Until(() => rig.Stage.Now.Line == Dictation.Done);
        Assert.Empty(rig.Stage.Questions);
        Assert.Equal([new Step.Write("Hello there.") { Dictated = true }], rig.Pc.Steps);
    }

    /// <summary>Set by Claude it is asked about; when it rings, nothing is done any more that needs a yes.</summary>
    [Fact]
    public async Task A_reminder_is_asked_about_when_it_is_set_and_not_when_it_rings()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Timer(TimeSpan.FromMinutes(1), "tea"), new Step.Done());
        rig.Speak("let me know when the tea has been in there long enough");
        await Asked(rig);
        Assert.Empty(rig.Conductor.Timers.All);
        Answer(rig, true);
        await rig.Until(() => rig.Conductor.Timers.All.Count == 1 && !rig.Conductor.Busy);
        await rig.Until(() => rig.Stage.Ring is not null, "the timer to ring", 500);
        Assert.Single(rig.Stage.Questions);
    }

    [Fact]
    public async Task Something_new_said_to_the_question_is_no_yes()
    {
        using var rig = New();
        rig.Brain.Then(Job).Then(new Step.Say("Four."));
        rig.Speak(Request);
        await Asked(rig);
        rig.Speak("how many windows are there on this page");
        await rig.Until(() => rig.Stage.Now.Line == "Four.");
        Assert.Empty(rig.Pc.Started);
        Assert.Single(rig.Stage.Questions);
    }
}
