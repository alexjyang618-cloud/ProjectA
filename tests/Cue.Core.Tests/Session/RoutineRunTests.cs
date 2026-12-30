using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Making and running routines, with everything around the conductor pretended.</summary>
public class RoutineRunTests
{
    private static Rig New(params string[] steps) => Aloud("never", steps);
    private static Rig Aloud(string speak, params string[] steps)
    {
        var rig = new Rig(r => r.Settings = new Settings { Speak = speak });
        if (steps.Length > 0) Assert.Null(rig.Conductor.Routines.Save("Focus time", steps));
        return rig;
    }
    private static Task Over(Rig rig, double stepMs = 5) => rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Mode is Mode.Answer or Mode.Error, "the routine to end", stepMs);

    [Fact]
    public async Task Words_added_to_a_step_and_put_right_in_the_box_do_not_strand_the_rest()
    {
        using var rig = New("do the thing", "mute");
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task).Then(new Step.Click(5, "Send"), new TaskCompletionSource().Task).Then(new Step.Type(2, "x"), new Step.Done());
        rig.Speak("focus time");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("and open my colander after that");
        await rig.Until(() => rig.Pc.Did.Count == 2);
        rig.Keys.Box();
        rig.Conductor.Lines.Open();
        rig.Conductor.Typing(true);
        _ = rig.Conductor.SubmitAsync("and open my calendar after that");
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.");
        Assert.False(rig.Conductor.Busy);
        Assert.Equal(new Step.Volume(null, VolumeMove.Mute), rig.Pc.Steps[^1]);
    }

    [Fact]
    public async Task Its_name_does_every_step_in_order()
    {
        using var rig = New("open my thesis scene", "volume 20", "press the big button", "mute");
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("Focus time.");
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.");
        Assert.False(rig.Conductor.Busy);
        Assert.Equal(["open Thesis"], rig.Scenes.Calls);
        Assert.Equal([new Step.Volume(20), new Step.Click(1, "Save"), new Step.Volume(null, VolumeMove.Mute)], rig.Pc.Steps);
        Assert.Equal("press the big button", rig.Prompt.Turns.Single().Request);
        Assert.Contains(rig.Stage.Shows, s => s.Heard == "Focus time, 2 of 4: volume 20");
        Assert.Equal(["open my thesis scene", "volume 20", "press the big button", "mute"], rig.Conductor.Recent.All.Select(e => e.Request));
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, "the end to go away", 50);
    }

    [Fact]
    public async Task Whoever_types_it_waits_for_all_of_it()
    {
        using var rig = New("volume 20", "mute");
        var all = rig.Conductor.SubmitAsync("run focus time");
        await rig.Until(() => all.IsCompleted);
        Assert.Equal(2, rig.Pc.Steps.Count);
    }

    [Fact]
    public async Task A_step_that_fails_ends_it_and_is_named()
    {
        using var rig = New("volume 20", "do the thing", "mute");
        rig.Brain.Then(new BrainException(BrainState.Offline, "This PC is offline."));
        rig.Speak("focus time");
        await Over(rig);
        Assert.Equal((Mode.Error, "Focus time stopped at step 2, “do the thing”: This PC is offline."), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        await Rig.Calm();
        Assert.Single(rig.Pc.Steps);
    }

    [Theory]
    [InlineData("I can't find that on this screen.")]
    [InlineData("Photoshop is not installed.")]
    [InlineData("There are two. Which one do you mean?")]
    public async Task An_answer_that_it_was_not_possible_ends_it_too(string answer)
    {
        using var rig = New("do the thing", "mute");
        rig.Brain.Then(new Step.Say(answer));
        rig.Speak("focus time");
        await Over(rig);
        Assert.Equal($"Focus time stopped at step 1, “do the thing”: {answer}", rig.Stage.Now.Line);
        await Rig.Calm();
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task A_yes_counts_for_the_step_it_was_given_in()
    {
        using var rig = New("send the first", "send the second", "mute");
        rig.Safety.Rule = (step, _, _) => step is Step.Click ? Verdict.Ask(Kinds.Send, "Send it?") : Verdict.Allow;
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Done());
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("focus time");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        var first = rig.Stage.Yes;
        rig.Stage.Yes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        first.SetResult(true);
        await rig.Until(() => rig.Stage.Questions.Count == 2);
        Assert.Single(rig.Pc.Steps);
        rig.Stage.Yes.SetResult(false);
        await Over(rig);
        Assert.Equal("Focus time stopped at step 2, “send the second”: you said no.", rig.Stage.Now.Line);
        await Rig.Calm();
        Assert.Single(rig.Pc.Steps);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("stop focus time")]
    [InlineData("")]                 // Esc
    public async Task Stop_ends_the_whole_routine(string words)
    {
        using var rig = New("volume 20", "mute");
        rig.Pc.Hold = new();
        rig.Speak("focus time");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        if (words.Length == 0) rig.Keys.Esc(); else rig.Speak(words);
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line == "Stopped.");
        rig.Pc.Hold.TrySetResult();
        rig.Pc.Hold = null;
        await Rig.Calm();
        Assert.Single(rig.Pc.Started);
    }

    [Fact]
    public async Task The_owners_hands_end_it()
    {
        using var rig = New("do the thing", "mute");
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak("focus time");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Keys.Touch();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(Cue.Core.Session.Conductor.TookOverLine, rig.Stage.Now.Line);
        await Rig.Calm();
        Assert.Single(rig.Pc.Started);
    }

    [Fact]
    public async Task The_next_step_waits_until_an_answer_was_said()
    {
        using var rig = Aloud("always", "what is on my calendar", "mute");
        rig.Brain.Then(new Step.Say("Two meetings."));
        rig.Speak("focus time");
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Line: "Two meetings.", More: true } && rig.Conductor.Recent.All.Count == 1, stepMs: 1);
        Assert.True(rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Steps);
        rig.Stage.Silent();
        // The one answer is what is left on the stage.
        await rig.Until(() => !rig.Conductor.Busy && rig.Pc.Steps.Count == 1 && rig.Stage.Now is { Line: "Two meetings.", More: false });
    }

    [Fact]
    public async Task A_voice_that_never_ends_does_not_hold_it_up_forever()
    {
        using var rig = Aloud("always", "what is on my calendar", "mute");
        rig.Brain.Then(new Step.Say("Two meetings."));
        rig.Speak("focus time");
        await rig.Until(() => rig.Pc.Steps.Count == 1, "the next step", 50);
    }

    [Theory]
    [InlineData("stop", 0)]
    [InlineData("thanks", 1)]
    [InlineData("", 1)]
    public async Task Words_between_two_steps(string words, int more)
    {
        using var rig = Aloud("always", "what is on my calendar", "mute");
        rig.Brain.Then(new Step.Say("Two meetings."));
        rig.Speak("focus time");
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, More: true } && rig.Conductor.Recent.All.Count == 1, stepMs: 1);
        rig.Speak(words);
        await rig.Until(() => !rig.Conductor.Busy);
        await Rig.Calm();
        Assert.Equal(more, rig.Pc.Steps.Count);
    }

    [Fact]
    public async Task Something_new_between_two_steps_ends_it_and_the_owner_is_told()
    {
        using var rig = Aloud("always", "what is on my calendar", "mute");
        rig.Brain.Then(new Step.Say("Two meetings."));
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("focus time");
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, More: true } && rig.Conductor.Recent.All.Count == 1, stepMs: 1);
        rig.Speak("save my letter for me and close it");
        await rig.Until(() => !rig.Conductor.Busy && rig.Pc.Steps.Count == 1);
        Assert.Equal(new Step.Click(1, "Save"), rig.Pc.Steps[0]);
        Assert.Contains(rig.Stage.Toasts, t => t.Title == "Focus time");
    }

    [Fact]
    public async Task Several_answers_are_all_there_at_the_end()
    {
        using var rig = New("what is on my calendar", "volume 20", "how is the weather");
        rig.Brain.Then(new Step.Say("Two meetings."));
        rig.Brain.Then(new Step.Say("Rain."), new Step.Card("**Rain** until four."));
        rig.Speak("focus time");
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.");
        Assert.Contains("Two meetings.", rig.Stage.Now.Card);
        Assert.Contains("**Rain** until four.", rig.Stage.Now.Card);
        Assert.Contains("How is the weather", rig.Stage.Now.Card);
    }

    [Fact]
    public async Task What_is_added_to_a_step_goes_with_it_and_the_routine_goes_on()
    {
        using var rig = New("write to Mia", "mute");
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Brain.Then(new Step.Done());
        var all = rig.Conductor.SubmitAsync("focus time");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("and say that I am late");
        await rig.Until(() => all.IsCompleted);
        Assert.Contains("I am late", rig.Prompt.Turns[^1].Request);
        Assert.Equal(new Step.Volume(null, VolumeMove.Mute), rig.Pc.Steps[^1]);
    }

    [Fact]
    public async Task A_name_said_while_something_runs_neither_joins_nor_ends_it()
    {
        using var rig = New("volume 20");
        var go = new TaskCompletionSource();
        rig.Brain.Then(new Step.Click(1, "Save"), go.Task, new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("do the thing with my notes");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("focus time");
        await rig.Until(() => rig.Stage.Toasts.Count == 1);
        go.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(2, rig.Pc.Steps.Count);
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task A_name_said_in_place_of_what_runs_does()
    {
        using var rig = New("volume 20");
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak("do the thing with my notes");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("no, focus time");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line == "Focus time is done.");
        Assert.Equal(new Step.Volume(20), rig.Pc.Steps[^1]);
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task A_routine_never_starts_another_one()
    {
        using var rig = New("volume 20", "party", "mute");
        rig.Conductor.Routines.Save("Party", ["focus time"]);
        rig.Speak("focus time");
        await Over(rig);
        Assert.StartsWith("Focus time stopped at step 2", rig.Stage.Now.Line);
        await Rig.Calm();
        Assert.Single(rig.Pc.Steps);
    }

    // ---- making one ----

    [Fact]
    public async Task The_owner_sees_the_steps_and_says_yes()
    {
        using var rig = New();
        rig.Speak("When I say focus time, open my thesis scene, volume 20 and turn on do not disturb.");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.Equal("Focus time: 1. open my thesis scene. 2. volume 20. 3. turn on do not disturb. Save it?", rig.Stage.Questions.Single());
        Assert.Empty(rig.Conductor.Routines.All);
        rig.Speak("yes");
        await Over(rig);
        Assert.Equal("Saved. Say “focus time”, and I do these 3 things.", rig.Stage.Now.Line);
        Assert.Equal(3, Assert.Single(rig.Conductor.Routines.All).Steps.Count);
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Brain.Begun);
    }

    [Fact]
    public async Task A_no_saves_nothing()
    {
        using var rig = New();
        rig.Speak("When I say focus time, mute.");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Stage.Yes.SetResult(false);
        await Over(rig);
        Assert.Empty(rig.Conductor.Routines.All);
    }

    [Fact]
    public async Task A_long_one_is_a_list_to_look_at()
    {
        using var rig = New("mute");
        rig.Speak("When I say focus time, " + string.Join(", ", Enumerable.Range(1, 9).Select(i => $"open the big folder of chapter number {i}")));
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.Equal("Focus time has 9 steps. Save it in place of the old one?", rig.Stage.Questions.Single());
        Assert.Equal(9, rig.Stage.Details.Single().Split('\n').Length);
    }

    [Theory]
    [InlineData("when I say volume 20, mute")]
    [InlineData("when I say Spotify, mute")]
    [InlineData("when I say thesis, mute")]
    [InlineData("when I say party, type my password hunter2")]
    public async Task What_cannot_be_is_said_and_not_asked(string words)
    {
        using var rig = New();
        rig.Speak(words);
        await Over(rig);
        Assert.Empty(rig.Stage.Questions);
        Assert.Empty(rig.Conductor.Routines.All);
        Assert.NotEmpty(rig.Stage.Now.Line);
    }

    [Fact]
    public async Task What_was_left_out_is_asked()
    {
        using var rig = New();
        rig.Speak("make a routine");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak("focus time");
        await rig.Until(() => rig.Stage.Questions.Count == 2);
        Assert.Equal("What should Focus time do?", rig.Stage.Questions.Last());
        rig.Speak("open Spotify and mute");
        await rig.Until(() => rig.Stage.Questions.Count == 3);
        Assert.Equal("Focus time: 1. open Spotify. 2. mute. Save it?", rig.Stage.Questions.Last());
    }

    [Fact]
    public async Task Claude_splits_what_rules_cannot()
    {
        using var rig = New();
        rig.Brain.Aside = _ => "name: work\ndo: open Word\ndo: open Excel";
        rig.Speak("when I say work, open Word and Excel");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.Equal("Work: 1. open Word. 2. open Excel. Save it?", rig.Stage.Questions.Single());
        Assert.Contains("when I say work, open Word and Excel", rig.Brain.Asides.Single());
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task What_Claude_takes_for_another_request_is_one()
    {
        using var rig = New();
        rig.Brain.Aside = _ => "none";
        rig.Brain.Then(new Step.Say("Konnichiwa."));
        await rig.Ask("when I say hello in Japanese, is that right");
        Assert.Equal("Konnichiwa.", rig.Stage.Now.Line);
        Assert.Empty(rig.Stage.Questions);
    }

    /// <summary>The name alone would be refused, but this is no name.</summary>
    [Fact]
    public async Task A_question_about_a_word_is_not_refused_as_a_name()
    {
        using var rig = New();
        rig.Brain.Aside = _ => "none";
        rig.Brain.Then(new Step.Say("They wave."));
        await rig.Ask("when I say hello, will they wave");
        Assert.Equal("They wave.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task An_answer_of_Claude_that_makes_no_sense_is_said()
    {
        using var rig = New();
        rig.Brain.Aside = _ => "say \"Done.\"\ndone";
        rig.Speak("when I say work, open Word and Excel");
        await Over(rig);
        Assert.StartsWith("I could not tell the steps apart.", rig.Stage.Now.Line);
        Assert.Empty(rig.Conductor.Routines.All);
    }

    [Fact]
    public async Task About_them()
    {
        using var rig = New("volume 20", "mute");
        rig.Speak("what does focus time do");
        await Over(rig);
        Assert.Equal("Focus time: 1. volume 20. 2. mute.", rig.Stage.Now.Line);
        rig.Speak("which routines do I have");
        await rig.Until(() => rig.Stage.Now.Line == "You have one routine: Focus time.");
        rig.Speak("rename focus time to party");
        await rig.Until(() => rig.Stage.Now.Line == "It is called Party now.");
        rig.Speak("delete the routine party");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak("yes");
        await rig.Until(() => rig.Stage.Now.Line == "Party is deleted.");
        Assert.Empty(rig.Conductor.Routines.All);
        Assert.Empty(rig.Prompt.Turns);
    }
}
