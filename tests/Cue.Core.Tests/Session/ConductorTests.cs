using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

public class ConductorTests
{
    private static readonly Step Save = new Step.Click(1, "Save");

    [Fact]
    public async Task Key_down_shows_the_overlay_at_once_and_starts_everything()
    {
        using var rig = new Rig();
        rig.Keys.Down();
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        await rig.Until(() => rig.Ears.Calls.Contains("start") && rig.Brain.Warmed.Contains(Tier.Quick) && rig.Pc.Looks > 0, stepMs: 0);
    }

    [Fact]
    public async Task Held_words_become_a_request_and_its_steps_run()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Say("Saved."), new Step.Done());
        rig.Keys.Down();
        rig.Ears.Hear("save this file");
        Assert.Equal("save this file", rig.Stage.Now.Heard);
        rig.Ears.Words = "save this file and tell me";
        rig.Keys.Up();
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Line: "Saved." } && !rig.Conductor.Busy);
        Assert.Equal([Save], rig.Pc.Steps);
        Assert.Equal("save this file and tell me", rig.Prompt.Turns.Single().Request);
        Assert.Contains("Saved.", rig.Stage.Said);
        Assert.False(rig.Keys.Acting);
        Assert.Contains("said: Saved.", rig.Conductor.Recent.All.Single().Outcome);
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, "the answer to go away", 50);
    }

    /// <summary>The overlay takes an answer away after a few seconds, and going dark stops the request. A long card needs longer than that.</summary>
    [Fact]
    public async Task An_answer_has_no_time_limit_while_its_card_is_being_written()
    {
        using var rig = new Rig();
        var writing = new TaskCompletionSource();
        rig.Brain.Then(new Step.Say("It moves heat."), writing.Task, new Step.Card("**How it works**"), new Step.Done());
        rig.Speak("explain how a heat pump works");
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Line: "It moves heat." });
        Assert.True(rig.Stage.Now.More);
        writing.SetResult();
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now is { Mode: Mode.Answer, Card.Length: > 0, More: false });
    }

    [Fact]
    public async Task A_tap_listens_until_silence()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Tap();
        await rig.Until(() => rig.Ears.Calls.SequenceEqual(["start", "start hands-free"]), stepMs: 0);
        rig.Ears.Hear("volume");
        rig.Ears.Finish("volume forty");
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        Assert.Equal(new Step.Volume(40), rig.Pc.Steps[0]);
    }

    [Fact]
    public async Task A_second_tap_cancels()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Tap();
        rig.Keys.Down(); rig.Keys.Tap();
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        await rig.Until(() => rig.Ears.Calls.LastOrDefault() == "cancel", stepMs: 0);
        rig.Ears.Finish("open spotify");
        await Rig.Calm();
        Assert.False(rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task Holding_the_key_while_hands_free_ends_when_it_is_let_go()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Tap();
        rig.Ears.Words = "volume thirty";
        rig.Keys.Down(); rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        Assert.Equal(new Step.Volume(30), rig.Pc.Steps[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("...")]
    public async Task Nothing_said_hides_quietly(string words)
    {
        using var rig = new Rig();
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 0);
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Stage.Said);
        Assert.Empty(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task Escape_while_listening_hides_and_drops_the_words()
    {
        using var rig = new Rig();
        rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        rig.Keys.Esc();
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        rig.Ears.Slow.SetResult("open spotify");
        await Rig.Calm();
        Assert.Empty(rig.Pc.Steps);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public void A_shortcut_with_the_talk_key_hides_quietly()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Abort();
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task Ears_that_are_not_ready_say_why()
    {
        using var rig = new Rig(r => { r.Ears.Ready = false; r.Ears.Problem = "The speech model is still downloading."; });
        rig.Keys.Down(); rig.Keys.Tap(); rig.Keys.Up();
        Assert.Equal((Mode.Error, "The speech model is still downloading."), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        await Rig.Calm();
        Assert.Empty(rig.Ears.Calls);
    }

    [Fact]
    public async Task Silence_from_a_muted_microphone_is_explained()
    {
        using var rig = new Rig(r => r.Ears.Problem = "The microphone may be muted.");
        rig.Speak("");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Error, stepMs: 0);
        Assert.Equal("The microphone may be muted.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_microphone_that_fails_to_start_says_so()
    {
        using var rig = new Rig(r => r.Ears.StartFails = new InvalidOperationException());
        rig.Keys.Down();
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Error, stepMs: 0);
        Assert.Contains("microphone", rig.Stage.Now.Line);
        rig.Keys.Up();
        await Rig.Calm();
        Assert.False(rig.Conductor.Busy);
    }

    [Fact]
    public async Task Recognition_that_hangs_falls_back_to_the_words_so_far()
    {
        using var rig = new Rig(r => r.Ears.Slow = new());
        rig.Keys.Down();
        rig.Ears.Hear("volume sixty");
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 1, stepMs: 100);
        Assert.Equal(new Step.Volume(60), rig.Pc.Steps[0]);
    }

    [Fact]
    public async Task A_key_that_never_comes_up_does_not_listen_forever()
    {
        using var rig = new Rig();
        rig.Keys.Down();
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 1000);
        Assert.Contains("stop", rig.Ears.Calls);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("Never mind.")]
    [InlineData("Cancel that, please.")]
    public async Task Stop_words_end_the_running_request(string words)
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(Save, new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("save and send it");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        Assert.True(rig.Keys.Acting);
        rig.Speak(words);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 0);
        Assert.Equal("Stopped.", rig.Stage.Now.Line);
        Assert.False(rig.Keys.Acting);
        // The step that is under way hears of it too, a moment later.
        await rig.Until(() => rig.Pc.Stopped == 1, "the click to be told", stepMs: 0);
        rig.Pc.Hold.TrySetResult();
        await Rig.Calm();
        Assert.Single(rig.Pc.Started);
        Assert.Empty(rig.Pc.Did);
        Assert.Contains("the owner stopped it", rig.Conductor.Recent.All.Single().Outcome);
    }

    [Theory]
    [InlineData("okay")]
    [InlineData("Thank you!")]
    [InlineData("okay, great")]
    public async Task A_nod_does_not_stop_the_running_request(string words)
    {
        using var rig = new Rig();
        var go = new TaskCompletionSource();
        rig.Brain.Then(new Step.Click(1, "Save"), go.Task, new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("please do the thing with the notes");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now.Mode != Mode.Listening && rig.Ears.Calls.Count(c => c == "stop") == 2);
        go.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(2, rig.Pc.Did.Count);
        Assert.Single(rig.Prompt.Turns);
    }

    [Theory]
    [InlineData("wait")]
    [InlineData("No, no, no!")]
    [InlineData("hold on")]
    public async Task Wait_and_no_stop_only_what_runs(string words)
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak("please do the thing with the notes");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak(words);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal("Stopped.", rig.Stage.Now.Line);
        Assert.Single(rig.Prompt.Turns);
        // With nothing to stop, Claude finds out what is meant.
        Assert.False(Cue.Core.Session.Router.IsStop(words));
    }

    [Fact]
    public async Task Okay_is_an_answer_after_a_question_and_nothing_otherwise()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("Photoshop is not installed. Shall I open Paint?"));
        await rig.Ask("open photoshop for me");
        rig.Speak("thanks");
        await rig.Until(() => rig.Prompt.Turns.Count == 2 || rig.Stage.Now.Mode == Mode.Hidden);
        Assert.Equal(2, rig.Prompt.Turns.Count);
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Brain.Then(new Step.Say("There."));
        await rig.Ask("open paint and maximize it");
        rig.Speak("okay");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 0);
        Assert.Equal(3, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Copy_that_after_an_answer_copies_the_answer()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("In short: trees."), new Step.Card("**Trees** cool cities."));
        await rig.Ask("what is my thesis about in short");
        rig.Ears.Words = "copy that"; rig.Keys.Down(); rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        Assert.Equal(new Step.Copy("**Trees** cool cities."), rig.Pc.Steps[0]);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        rig.Speak("copy that");
        await rig.Until(() => rig.Pc.Steps.Count == 2);
        Assert.Equal(new Step.Key(["ctrl", "c"]), rig.Pc.Steps[1]);
    }

    [Fact]
    public async Task Words_that_sound_like_a_search_load_the_searcher_once()
    {
        using var rig = new Rig();
        rig.Keys.Down();
        rig.Ears.Hear("how");
        await Rig.Calm();
        Assert.Equal(0, rig.Brain.Searchers);
        rig.Ears.Hear("how much is a kilo");
        rig.Ears.Hear("how much is a kilo of saffron");
        await rig.Until(() => rig.Brain.Searchers == 1, stepMs: 0);
        await Rig.Calm();
        Assert.Equal(1, rig.Brain.Searchers);
    }

    // ---- listening for a reply ----

    private static async Task<Rig> Tapped(params object[] answer)
    {
        var rig = new Rig();
        rig.Brain.Then(answer);
        rig.Keys.Down(); rig.Keys.Tap();
        await rig.Until(() => rig.Ears.Calls.Contains("start hands-free"), stepMs: 0);
        rig.Ears.Finish("open photoshop for me please");
        return rig;
    }

    [Fact]
    public async Task A_question_to_an_owner_who_tapped_opens_the_microphone_once_the_voice_is_silent()
    {
        using var rig = await Tapped(new Step.Say("It is not installed. Shall I open Paint?"));
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Said.Count == 1);
        Assert.Single(rig.Ears.Calls, "start hands-free");
        rig.Stage.Silent();
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "start hands-free") == 2, stepMs: 0);
        Assert.Equal((Mode.Listening, "It is not installed. Shall I open Paint?"), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        rig.Brain.Then(new Step.Open("Paint"), new Step.Done());
        rig.Ears.Finish("yes please");
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        Assert.Contains("Shall I open Paint?", rig.Prompt.Turns[1].Recent.Single().Outcome);
    }

    [Fact]
    public async Task Nobody_answers_and_the_words_come_back_for_a_moment()
    {
        using var rig = await Tapped(new Step.Say("Shall I open Paint?"));
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Said.Count == 1);
        rig.Stage.Silent();
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Listening, stepMs: 0);
        rig.Ears.Finish("");
        Assert.Equal((Mode.Answer, "Shall I open Paint?"), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 50);
        rig.Stage.Silent();
        await Rig.Calm();
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task An_open_question_in_the_middle_is_answered_the_same_way()
    {
        using var rig = await Tapped(new Step.Ask("Sam Miller or Sam Ortiz?"));
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking && rig.Stage.Said.Count == 1);
        rig.Stage.Silent();
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "start hands-free") == 2, stepMs: 0);
        rig.Ears.Finish("Sam Ortiz");
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal("Sam Ortiz", rig.Prompt.Turns[1].Results.Single().Data);
    }

    [Fact]
    public async Task The_microphone_stays_shut_before_a_risky_step_after_a_held_key_and_after_a_plain_answer()
    {
        using var risky = new Rig();
        risky.Safety.Rule = (s, _, _) => s is Step.Click ? Verdict.Ask(Kinds.Send, "Send it?") : Verdict.Allow;
        risky.Brain.Then(new Step.Click(5, "Send"));
        risky.Keys.Down(); risky.Keys.Tap();
        risky.Ears.Finish("send this to everyone now");
        await risky.Until(() => risky.Stage.Now.Mode == Mode.Asking && risky.Stage.Said.Count == 1);
        risky.Stage.Silent();
        await Rig.Calm();
        Assert.Equal(Mode.Asking, risky.Stage.Now.Mode);

        using var held = new Rig();
        held.Brain.Then(new Step.Say("Shall I open Paint?"));
        await held.Ask("open photoshop for me please");
        held.Stage.Silent();
        await Rig.Calm();
        Assert.DoesNotContain("start hands-free", held.Ears.Calls);

        using var plain = await Tapped(new Step.Say("It is open."));
        await plain.Until(() => !plain.Conductor.Busy && plain.Stage.Said.Count == 1);
        plain.Stage.Silent();
        await Rig.Calm();
        Assert.Single(plain.Ears.Calls, "start hands-free");
    }

    [Fact]
    public async Task A_correction_stops_the_request_and_is_read_together_with_it()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(new Step.Note("x"), Save, new Step.Done()).Then(new Step.Say("Hello."));
        rig.Speak("save it under a new name");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Pc.Hold = null;
        rig.Speak("actually write hello instead");
        await rig.Until(() => rig.Stage.Now.Line == "Hello.");
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Equal("save it under a new name. Actually write hello instead", rig.Prompt.Turns[1].Request);
        Assert.Empty(rig.Prompt.Turns[1].Recent);
        Assert.Single(rig.Pc.Started);
    }

    [Fact]
    public async Task A_plain_command_that_corrects_replaces_the_request_which_is_told_as_history()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task).Then(new Step.Done());
        rig.Speak("save it under a new name");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("no, open spotify");
        await rig.Until(() => rig.Pc.Steps.Contains(new Step.Open("Spotify")) && !rig.Conductor.Busy);
        Assert.Single(rig.Prompt.Turns);
        await rig.Ask("and what did you do before that");
        Assert.Equal("did click; the owner said something new, so it stopped there", rig.Prompt.Turns[1].Recent[0].Outcome);
    }

    [Fact]
    public async Task Something_more_is_done_together_with_what_is_unfinished()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task).Then(new Step.Type(2, "x"), new Step.Done());
        rig.Speak("tell Mia that I am on my way.");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("and open my calendar after that");
        await rig.Until(() => rig.Pc.Did.Count == 2 && !rig.Conductor.Busy);
        var second = rig.Prompt.Turns[1];
        Assert.Equal("tell Mia that I am on my way. And open my calendar after that", second.Request);
        // It knows what is done, and there is no half request in the history.
        Assert.Equal(["did click"], second.Done);
        Assert.Empty(second.Recent);
        Assert.Equal(second.Request, rig.Conductor.Recent.All.Single().Request);
        Assert.Equal(["Clicked “Save”", "Typed into “Name”"], rig.Stage.Shows.Last(s => s.Trail.Count > 0).Trail);
    }

    [Fact]
    public async Task What_only_waits_for_its_last_word_is_finished_and_not_done_twice()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(5, "Send")).Then(new TaskCompletionSource().Task).Then(new Step.Done());
        rig.Speak("tell Mia that I am on my way.");
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        rig.Speak("and open my calendar after that");
        await rig.Until(() => rig.Prompt.Turns.Count == 3 && !rig.Conductor.Busy);
        Assert.Equal("and open my calendar after that", rig.Prompt.Turns[2].Request);
        Assert.Equal("did click", rig.Prompt.Turns[2].Recent.Single().Outcome);
    }

    [Fact]
    public async Task A_person_was_only_picked_so_the_message_is_still_to_come()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Screens.Of("Slack", "slack.exe", 100, "general", ("treeitem", "Mia Torres"), ("textarea", "Message Mia Torres"));
        rig.Brain.Then(new Step.Click(1, "Mia Torres")).Then(new TaskCompletionSource().Task).Then(new Step.Type(2, "On my way."), new Step.Done());
        rig.Speak("tell Mia that I am on my way.");
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        rig.Speak("and open my calendar after that");
        await rig.Until(() => rig.Prompt.Turns.Count == 3 && !rig.Conductor.Busy);
        Assert.Equal("tell Mia that I am on my way. And open my calendar after that", rig.Prompt.Turns[2].Request);
    }

    [Fact]
    public async Task A_plain_command_meanwhile_does_not_disturb_the_request()
    {
        using var rig = new Rig();
        var go = new TaskCompletionSource();
        rig.Brain.Then(new Step.Click(1, "Save"), go.Task, new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("tell Mia that I am on my way.");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("volume twenty");
        await rig.Until(() => rig.Stage.Toasts.Count == 1);
        Assert.Equal(("Cue", "Volume 20%"), rig.Stage.Toasts.Single());
        rig.Speak("set a timer for ten minutes");
        await rig.Until(() => rig.Conductor.Timers.All.Count == 1);
        rig.Speak("what time is it");
        await rig.Until(() => rig.Stage.Said.Any(s => s.StartsWith("It is 2:")));
        Assert.True(rig.Conductor.Busy);
        go.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(3, rig.Pc.Did.Count);
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task Old_hands_that_do_not_let_go_hold_the_next_request_up_for_a_moment_only()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new(); rig.Pc.Deaf = true;
        rig.Brain.Then(Save);
        rig.Speak("save it somewhere nice");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Pc.Hold = null;
        rig.Speak("volume twenty");
        await rig.Until(() => rig.Pc.Steps.Contains(new Step.Volume(20)));
    }

    [Fact]
    public async Task The_owner_takes_over_while_cue_acts()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(Save, Save);
        rig.Speak("save it twice for me then");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Keys.Touch();
        Assert.Equal(Conductor.TookOverLine, rig.Stage.Now.Line);
        await rig.Until(() => !rig.Conductor.Busy);
        await Rig.Calm();
        Assert.Empty(rig.Pc.Did);
        Assert.Contains("took over", rig.Conductor.Recent.All.Single().Outcome);
    }

    [Fact]
    public async Task Going_on_with_work_while_an_app_opens_is_not_taking_over()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Speak("open spotify");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Keys.Touch();
        rig.Pc.Hold.SetResult();
        await rig.Until(() => rig.Stage.Now.Line == "Opened Spotify");
    }

    [Fact]
    public async Task Touching_the_mouse_does_not_stop_an_answer()
    {
        using var rig = new Rig();
        var wait = new TaskCompletionSource();
        rig.Brain.Then(new Step.Weather("Boston")).Then(wait.Task, new Step.Say("Rain."));
        rig.Speak("will it rain tomorrow in boston");
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
        rig.Keys.Touch();
        Assert.True(rig.Conductor.Busy);
        wait.SetResult();
        await rig.Until(() => rig.Stage.Now.Line == "Rain." && !rig.Conductor.Busy);
    }

    [Fact]
    public async Task Talking_holds_the_request_still_and_silence_lets_it_go_on()
    {
        using var rig = new Rig();
        var wait = new TaskCompletionSource();
        rig.Brain.Then(Save, wait.Task, new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("save and send that thing");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Keys.Down();
        wait.SetResult();
        await Rig.Calm();
        Assert.Single(rig.Pc.Started);
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        rig.Ears.Words = "";
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Did.Count == 2 && !rig.Conductor.Busy);
    }

    [Fact]
    public async Task A_shortcut_while_cue_acts_is_taking_over()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(Save);
        rig.Speak("save it under a better name");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        // The keys say both, in this order, when it was pressed in the window that Cue works in.
        rig.Keys.Down(); rig.Keys.Touch(); rig.Keys.Abort();
        Assert.Equal(Conductor.TookOverLine, rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_shortcut_in_another_window_stops_nothing()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(Save, new Step.Done());
        rig.Speak("save it under a better name");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Keys.Down(); rig.Keys.Abort();
        Assert.True(rig.Conductor.Busy);
        rig.Pc.Hold.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Single(rig.Pc.Did);
    }

    [Fact]
    public async Task An_answer_that_comes_while_the_owner_talks_is_shown_when_they_said_nothing()
    {
        using var rig = new Rig();
        var wait = new TaskCompletionSource();
        rig.Brain.Then(new Step.Say("Forty two."), wait.Task);
        rig.Speak("what is the meaning of it all");
        await rig.Until(() => rig.Stage.Now.Line == "Forty two.");
        rig.Keys.Down();
        wait.SetResult();
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 0);
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        rig.Ears.Words = "";
        rig.Keys.Up();
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Line: "Forty two." }, stepMs: 0);
    }

    // ---- questions ----

    private static Rig Asks()
    {
        var rig = new Rig();
        rig.Safety.Rule = (s, _, _) => s is Step.Click { N: 5 } ? Verdict.Ask(Kinds.Send, "Send this message to Sam?", "See you at six") : Verdict.Allow;
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Say("Sent."));
        return rig;
    }

    [Fact]
    public async Task A_risky_step_waits_for_yes_on_the_screen()
    {
        using var rig = Asks();
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.Equal((Mode.Asking, true, "Send this message to Sam?", "See you at six"), (rig.Stage.Now.Mode, rig.Stage.Now.YesNo, rig.Stage.Now.Line, rig.Stage.Now.Detail));
        rig.Keys.Touch();
        await Rig.Calm();
        Assert.Empty(rig.Pc.Started);
        Assert.False(rig.Keys.Acting);
        rig.Stage.Yes.SetResult(true);
        await rig.Until(() => rig.Stage.Now.Line == "Sent.");
        Assert.Single(rig.Pc.Did);
    }

    [Theory]
    [InlineData("yes", 1, "Sent.")]
    [InlineData("Yes, do it.", 1, "Sent.")]
    [InlineData("no", 0, "Okay, I left it.")]
    [InlineData("don't", 0, "Okay, I left it.")]
    [InlineData("stop", 0, "Okay, I left it.")]
    public async Task A_question_can_be_answered_by_voice(string words, int clicks, string line)
    {
        using var rig = Asks();
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak(words);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(line, rig.Stage.Now.Line);
        Assert.Equal(clicks, rig.Pc.Did.Count);
        await rig.Until(() => rig.Stage.Closed == 1, "the question on screen to close");
    }

    [Fact]
    public async Task Something_else_is_never_taken_for_a_yes()
    {
        using var rig = Asks();
        rig.Brain.Then(new Step.Say("Changed."));
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak("yes but write seven instead");
        await rig.Until(() => rig.Stage.Now.Line == "Changed.");
        Assert.Empty(rig.Pc.Did);
        Assert.Contains("Send this message", rig.Prompt.Turns[1].Recent.Single().Outcome);
    }

    [Fact]
    public async Task Saying_nothing_to_a_question_brings_it_back()
    {
        using var rig = Asks();
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Keys.Down();
        Assert.Equal((Mode.Listening, "Send this message to Sam?"), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        rig.Ears.Words = "";
        rig.Keys.Up();
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking, stepMs: 0);
        rig.Stage.Yes.SetResult(true);
        await rig.Until(() => rig.Stage.Now.Line == "Sent.");
    }

    [Fact]
    public async Task An_open_question_is_answered_in_words_and_the_answer_counts_as_the_owners()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Ask("Which Sam?")).Then(new Step.Click(5, "Send"));
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.False(rig.Stage.Now.YesNo);
        rig.Speak("Sam Miller");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        Assert.Equal(("Which Sam?", "Sam Miller", true), rig.Prompt.Turns[1].Results.Single());
        Assert.False(rig.Prompt.Turns[1].First);
    }

    [Fact]
    public async Task Escape_at_a_question_stops_everything()
    {
        using var rig = Asks();
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Keys.Esc();
        await rig.Until(() => rig.Stage.Closed == 1);
        Assert.Equal("Stopped.", rig.Stage.Now.Line);
        Assert.Empty(rig.Pc.Did);
    }

    [Fact]
    public async Task A_question_nobody_answers_is_a_no()
    {
        using var rig = Asks();
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 2000);
        Assert.Empty(rig.Pc.Did);
    }

    // ---- "keep going" ----

    private const string Vendors = "enter every vendor from my notes";

    /// <summary>A job that has saved once and is about to save again.</summary>
    private static async Task<Rig> Halfway()
    {
        var rig = new Rig();
        rig.Brain.Then(Save, new TaskCompletionSource().Task);
        rig.Speak(Vendors);
        await rig.Until(() => rig.Pc.Did.Count == 1);
        return rig;
    }

    private static async Task Goes(Rig rig, string words, string request, bool asks = false)
    {
        rig.Brain.Then(Save, new Step.Done());
        var (turns, did) = (rig.Prompt.Turns.Count, rig.Pc.Did.Count);
        rig.Speak(words);
        if (asks) { await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking); rig.Speak("yes"); }
        await rig.Until(() => rig.Prompt.Turns.Count > turns && rig.Pc.Did.Count > did && !rig.Conductor.Busy);
        Assert.Equal(request, rig.Prompt.Turns[turns].Request);
        Assert.Equal(request, rig.Conductor.Recent.All[^1].Request);
    }

    [Theory]
    [InlineData("escape", "the owner stopped it")]
    [InlineData("stop", "the owner stopped it")]
    [InlineData("wait", "the owner stopped it")]
    [InlineData("mouse", "the owner took over with mouse or keyboard, so it stopped there")]
    public async Task Keep_going_goes_on_with_a_job_the_owner_stopped(string how, string why)
    {
        using var rig = await Halfway();
        if (how == "escape") rig.Keys.Esc(); else if (how == "mouse") rig.Keys.Touch(); else rig.Speak(how);
        await rig.Until(() => !rig.Conductor.Busy);
        await Goes(rig, "keep going", Vendors);
        var turn = rig.Prompt.Turns[1];
        var work = Assert.Single(turn.Works);
        Assert.Equal((Vendors, Ending.Stopped, why, turn.Recent[^1].Id), (work.Request, work.Ending, work.Why, work.Id));
        Assert.Equal("did click", turn.Done[0]);
        Assert.StartsWith($"this job had stopped ({why}) and the owner says: keep going.", turn.Done[^1]);
        // The stage shows what is being done, and not two words.
        Assert.Equal((Vendors, Mode.Answer), (rig.Stage.Now.Heard, rig.Stage.Now.Mode));
        // Now it is finished, so the same words mean something else again.
        rig.Brain.Then(new Step.Click(3, "Cancel"), new Step.Done());
        await rig.Ask("keep going");
    }

    [Fact]
    public async Task Keep_going_goes_on_after_a_mistake_and_after_an_hour_of_work()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new BrainException(BrainState.SignedOut, "Sign in to Claude first."));
        await rig.Ask(Vendors);
        Assert.Equal((Mode.Error, Ending.Failed), (rig.Stage.Now.Mode, rig.Conductor.Recent.Unfinished()!.Ending));
        await Goes(rig, "please continue", Vendors);
        Assert.Null(rig.Conductor.Recent.Unfinished());
    }

    [Fact]
    public async Task Three_times_keep_going_is_one_request_with_everything_that_was_done()
    {
        using var rig = await Halfway();
        for (var i = 0; i < 3; i++)
        {
            rig.Keys.Esc();
            await rig.Until(() => !rig.Conductor.Busy);
            var did = rig.Pc.Did.Count;
            rig.Brain.Then(Save, new TaskCompletionSource().Task);
            rig.Speak("keep going");
            await rig.Until(() => rig.Pc.Did.Count == did + 1);
        }
        Assert.All(rig.Prompt.Turns, t => Assert.Equal(Vendors, t.Request));
        // What Cue said to Claude about the stops before is not told again.
        Assert.Equal(["did click", "did click", "did click"], rig.Prompt.Turns[^1].Done.SkipLast(1));
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(4, rig.Conductor.Recent.Last()!.Facts.Count);
    }

    [Fact]
    public async Task More_words_are_added_to_the_job()
    {
        using var rig = await Halfway();
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        await Goes(rig, "keep going but skip Texas", Vendors + ". Keep going but skip Texas");
    }

    [Fact]
    public async Task While_a_job_runs_keep_going_is_a_nod()
    {
        using var rig = await Halfway();
        rig.Speak("yes, keep going");
        await rig.Until(() => rig.Stage.Now.Mode is Mode.Acting or Mode.Thinking && rig.Stage.Now.Heard == Vendors);
        await Rig.Calm();
        Assert.True(rig.Conductor.Busy);
        Assert.Single(rig.Prompt.Turns);
        Assert.Empty(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task Keep_going_says_yes_to_nothing()
    {
        using var rig = Asks();
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak("keep going");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking && rig.Ears.Calls.Contains("stop"));
        await Rig.Calm();
        Assert.Empty(rig.Pc.Did);
        Assert.True(rig.Conductor.Busy);
    }

    [Fact]
    public async Task After_a_scroll_keep_going_scrolls()
    {
        using var rig = await Halfway();
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        await rig.Ask("scroll down");
        await rig.Ask("keep going");
        Assert.Equal(2, rig.Pc.Steps.Count(s => s is Step.Scroll));
        Assert.Single(rig.Prompt.Turns);
        // A minute later it is about the job again.
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        await Goes(rig, "keep going", Vendors);
    }

    /// <summary>"No, volume 30" took the job back. Nobody wants it again forty minutes later.</summary>
    [Theory]
    [InlineData("no, volume 30")]
    [InlineData("actually volume 30")]
    public async Task What_the_owner_took_back_does_not_go_on(string words)
    {
        using var rig = await Halfway();
        rig.Speak(words);
        await rig.Until(() => !rig.Conductor.Busy && rig.Conductor.Recent.All.Count == 2);
        rig.Time.Advance(TimeSpan.FromMinutes(40));
        Assert.Null(rig.Conductor.Recent.Unfinished());
        rig.Brain.Then(new Step.Done());
        await rig.Ask("continue");
        Assert.Equal("continue", rig.Prompt.Turns[^1].Request);
    }

    /// <summary>The owner stopped a clean-up, wrote an essay since, and says "finish it".</summary>
    [Theory]
    [InlineData("finish it", "yes")]
    [InlineData("continue", "go on")]
    [InlineData("go on", "no")]
    [InlineData("finish up", null)]
    public async Task An_older_job_goes_on_only_after_a_yes(string words, string? answer)
    {
        using var rig = await Halfway();
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Brain.Then(new Step.Type(2, "a"), new Step.Click(1, "Save"), new Step.Type(4, "b"), new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask("put the first half of my essay into the document");
        var turns = rig.Prompt.Turns.Count;
        rig.Brain.Then(Save, new Step.Done());
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Asking, YesNo: true });
        Assert.Equal($"Go on with “{Vendors}”?", rig.Stage.Now.Line);
        Assert.Equal(turns, rig.Prompt.Turns.Count);
        if (answer is not null) rig.Speak(answer);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: answer is null ? 2_000 : 5);
        if (answer is "yes" or "go on") Assert.Equal(Vendors, rig.Prompt.Turns[^1].Request); else Assert.Equal(turns, rig.Prompt.Turns.Count);
        // Without a yes it is still there, for when it is wanted.
        Assert.Equal(answer is not ("yes" or "go on"), rig.Conductor.Recent.Unfinished() is not null);
    }

    [Fact]
    public async Task A_button_of_that_name_is_meant_and_not_the_job()
    {
        using var rig = await Halfway();
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Pc.Screen = Screens.Of("Setup", "setup.exe", 8, "Setup", ("button", "Continue"), ("button", "Cancel"));
        rig.Brain.Then(new Step.Click(1, "Continue"), new Step.Done());
        await rig.Ask("continue");
        Assert.Equal(("continue", false), (rig.Prompt.Turns[^1].Request, rig.Prompt.Turns[^1].Done.Any(d => d.StartsWith("this job had stopped"))));
        // Claude still knows what stopped before.
        Assert.Equal(Vendors, Assert.Single(rig.Prompt.Turns[^1].Works).Request);
        rig.Pc.Screen = Screens.Editor();
        await Goes(rig, "keep going", Vendors, asks: true);
    }

    /// <summary>Claude is shown 4,000 characters, and the newest words are at the end.</summary>
    [Theory]
    [InlineData(3_990)]
    [InlineData(40)]
    public async Task New_words_are_never_cut_off(int length)
    {
        using var rig = new Rig();
        var old = new string('a', length);
        rig.Conductor.Recent.Keep(new(rig.Conductor.Recent.Add(old, "x", "", "").Id, rig.Time.Now, old, Ending.Stopped, "stopped"));
        rig.Brain.Then(Save, new Step.Done());
        rig.Speak("keep going but skip Texas");
        await rig.Until(() => rig.Pc.Did.Count == 1 && !rig.Conductor.Busy);
        Assert.EndsWith(". Keep going but skip Texas", new Cue.Core.Language.Prompt().Turn(rig.Prompt.Turns[0]));
    }

    [Fact]
    public async Task Go_on_can_be_an_answer_and_the_rest_can_be_of_a_newer_job()
    {
        using var rig = await Halfway();
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Brain.Then(new Step.Say("The first sheet is in. Shall I do the second?"), new Step.Done());
        await rig.Ask("put the first sheet into the table");
        rig.Brain.Then(new Step.Done());
        await rig.Ask("go on");
        Assert.Equal(("go on", "put the first sheet into the table"), (rig.Prompt.Turns[^1].Request, rig.Prompt.Turns[^1].Recent[^1].Request));
        var e = rig.Conductor.Recent.Add("enter the first five", "done", "", "");
        rig.Conductor.Recent.Keep(new(e.Id, rig.Time.Now, "enter the first five") { Put = [("Name", ["a"], 5)] });
        rig.Brain.Then(new Step.Done());
        await rig.Ask("now do the rest");
        Assert.Equal("enter the first five", rig.Prompt.Turns[^1].Works[^1].Request);
    }

    [Fact]
    public async Task A_question_nobody_answered_waits_for_keep_going()
    {
        using var rig = Asks();
        rig.Speak("send it to sam already");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 2000);
        // It is no mistake, and stays long enough for an owner who comes back.
        Assert.Equal((Mode.Answer, "Nobody answered, so I stopped there. Say “keep going” and I ask again."), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        Assert.Equal(TimeSpan.FromMinutes(3), rig.Stage.Now.Stay);
        Assert.StartsWith("paused: ", rig.Conductor.Recent.All[^1].Outcome);
        Assert.Equal(Ending.Paused, rig.Conductor.Recent.Unfinished()!.Ending);
        // Nothing was agreed to, so the question comes again.
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Say("Sent."));
        rig.Speak("keep going");
        await rig.Until(() => rig.Stage.Questions.Count == 2);
        rig.Stage.Yes.SetResult(true);
        await rig.Until(() => rig.Pc.Did.Count == 1);
    }

    [Fact]
    public async Task The_stronger_model_that_had_the_job_gets_it_back_if_the_policy_agrees()
    {
        using var rig = new Rig();
        void Left(Tier tier) { var e = rig.Conductor.Recent.Add(Vendors, "x", "", ""); rig.Conductor.Recent.Keep(new(e.Id, rig.Time.Now, Vendors, Ending.Stopped, "stopped") { Tier = tier }); }
        Left(Tier.Deep);
        await Goes(rig, "keep going", Vendors);
        Assert.Equal([Tier.Deep], rig.Brain.Begun);
        Left(Tier.Deep);
        rig.Policy.Top = Tier.Smart;
        await Goes(rig, "keep going", Vendors);
        Assert.Equal([Tier.Deep, Tier.Smart], rig.Brain.Begun);
        Left(Tier.Quick);
        rig.Policy.First = _ => Tier.Smart;
        await Goes(rig, "keep going", Vendors);
        Assert.Equal([Tier.Deep, Tier.Smart, Tier.Smart], rig.Brain.Begun);
    }

    /// <summary>What belongs to a long list starts with its model. An order that has nothing to do with it starts as if there had been none.</summary>
    [Theory]
    [InlineData("now do the rest", 5, "chat", Tier.Smart)]
    [InlineData("do the same with the second sheet", 5, "chat", Tier.Smart)]
    [InlineData("add one more: Zoe Park", 5, "chat", Tier.Smart)]
    [InlineData("add one more: Zoe Park", 1, "form", Tier.Quick)]
    [InlineData("enter every vendor from my notes please", 5, "chat", Tier.Smart)]
    [InlineData("add Eastgate, Utah", 5, "form", Tier.Smart)]
    [InlineData("add Eastgate, Utah", 5, "site", Tier.Smart)]
    [InlineData("add Eastgate, Utah", 5, "other site", Tier.Quick)]
    [InlineData("add Eastgate, Utah", 5, "chat", Tier.Quick)]
    [InlineData("tell Mia I'm on my way", 5, "chat", Tier.Quick)]
    [InlineData("write them a thank you mail", 5, "chat", Tier.Quick)]
    [InlineData("close both windows", 5, "other site", Tier.Quick)]
    [InlineData("play some more music", 5, "other site", Tier.Quick)]
    [InlineData("translate this page", 5, "site", Tier.Quick)]
    [InlineData("open the settings of this page", 5, "site", Tier.Quick)]
    [InlineData("change them all to active", 5, "chat", Tier.Quick)]
    [InlineData("change them all to active", 5, "form", Tier.Smart)]
    [InlineData("can you add Eastgate too", 5, "form", Tier.Smart)]
    [InlineData("could you also enter Dana Cole", 5, "site", Tier.Smart)]
    [InlineData("how many did you enter", 5, "form", Tier.Quick)]
    [InlineData("which one was the last", 5, "form", Tier.Quick)]
    public async Task What_belongs_to_a_long_list_starts_with_its_model(string words, int entered, string front, Tier starts)
    {
        using var rig = new Rig();
        rig.Pc.Screen = front switch
        {
            "form" => Screens.Of("Desk", "desk.exe", 5, "Vendors", ("field", "Name")), "chat" => Screens.Of("Slack", "slack.exe", 6, "Slack", ("textarea", "Message")),
            // A new window of the same site counts, and another site in the same window does not.
            "site" => Screens.Of("Google Chrome", "chrome.exe", 8, "New", ("field", "Name")) with { Url = "https://www.desk.example/new?id=9" }, _ => Screens.Of("Google Chrome", "chrome.exe", 7, "News", ("link", "News")) with { Url = "https://news.example/" },
        };
        var e = rig.Conductor.Recent.Add(Vendors, "x", "", "");
        rig.Conductor.Recent.Keep(new(e.Id, rig.Time.Now, Vendors) { Tier = Tier.Deep, Put = [("Name", ["a"], entered)], Places = [("Desk", "Vendors", "", 5), ("Google Chrome", "List", "https://desk.example/list", 7)] });
        await rig.Ask(words);
        Assert.Equal([starts], rig.Brain.Begun);
    }

    [Fact]
    public async Task An_order_after_a_long_list_starts_no_higher_than_the_list_or_the_policy()
    {
        async Task<Tier> Starts(Tier had, Tier top, bool question)
        {
            using var rig = new Rig();
            rig.Policy.Top = top;
            rig.Conductor.Recent.Keep(new(rig.Conductor.Recent.Add(Vendors, "x", "", "").Id, rig.Time.Now, Vendors) { Tier = had, Put = [("Name", ["a"], 12)] });
            // A question in between is a job too, and a small one.
            if (question) { rig.Brain.Then(new Step.Say("Twelve."), new Step.Done()); await rig.Ask("how many did you enter"); }
            await rig.Ask("add one more: Zoe Park");
            return rig.Brain.Begun.Last();
        }
        Assert.Equal(Tier.Smart, await Starts(Tier.Smart, Tier.Deep, true));
        Assert.Equal(Tier.Quick, await Starts(Tier.Quick, Tier.Deep, false));
        // Saver, or a limit that is nearly reached.
        Assert.Equal(Tier.Quick, await Starts(Tier.Smart, Tier.Quick, false));
    }

    [Theory]
    [InlineData(2_990, true)]
    [InlineData(3_010, false)]
    public async Task Something_more_is_added_to_a_long_dictated_job_too(int length, bool joined)
    {
        using var rig = new Rig();
        var words = string.Concat(Enumerable.Repeat("enter Acme from Texas ", 200))[..length].TrimEnd();
        rig.Brain.Then(Save, new TaskCompletionSource().Task).Then(new Step.Done());
        _ = rig.Conductor.SubmitAsync(words);
        await rig.Until(() => rig.Pc.Did.Count == 1);
        _ = rig.Conductor.SubmitAsync("also add Borealis from Ohio");
        await rig.Until(() => rig.Prompt.Turns.Count == 2 && !rig.Conductor.Busy);
        Assert.Equal(joined ? words + ". Also add Borealis from Ohio" : "also add Borealis from Ohio", rig.Prompt.Turns[1].Request);
    }

    // ---- typing, speaking, timers ----

    [Fact]
    public async Task Typed_words_run_too_and_the_task_ends_with_the_request()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Say("Saved."));
        var opened = 0;
        rig.Conductor.TypeBoxWanted += () => opened++;
        rig.Keys.Box();
        Assert.Equal(1, opened);
        await rig.Until(() => rig.Pc.Looks == 1 && rig.Brain.Warmed.Count == 1, stepMs: 0);
        var done = rig.Conductor.SubmitAsync("save this for me and tell me");
        await rig.Until(() => done.IsCompleted);
        Assert.Single(rig.Pc.Did);
        await rig.Conductor.SubmitAsync("   ").WaitAsync(Speed.Enough);
    }

    [Theory]
    [InlineData("always", false, true)]
    [InlineData("tapped", false, false)]
    [InlineData("tapped", true, true)]
    [InlineData("never", true, false)]
    public async Task Answers_are_spoken_as_the_owner_chose(string speak, bool tapped, bool spoken)
    {
        using var rig = new Rig(r => r.Settings = new Settings { Speak = speak });
        rig.Brain.Then(new Step.Say("Blue."));
        if (tapped) { rig.Keys.Down(); rig.Keys.Tap(); rig.Ears.Finish("what colour is the sky"); } else rig.Speak("what colour is the sky");
        await rig.Until(() => rig.Stage.Now.Line == "Blue." && !rig.Conductor.Busy);
        await Rig.Calm();
        Assert.Equal(spoken, rig.Stage.Said.Contains("Blue."));
    }

    [Fact]
    public async Task Pressing_the_key_silences_the_voice()
    {
        using var rig = new Rig();
        rig.Keys.Down();
        await rig.Until(() => rig.Stage.Hushed > 0, stepMs: 0);
    }

    [Fact]
    public async Task A_timer_rings_with_its_name()
    {
        using var rig = new Rig();
        await rig.Ask("set a pasta timer for eight minutes");
        Assert.Equal("Pasta", rig.Conductor.Timers.All.Single().Label);
        rig.Time.Advance(TimeSpan.FromMinutes(7.9));
        Assert.Empty(rig.Stage.Toasts);
        rig.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(("Timer", "Pasta"), rig.Stage.Toasts.Single());
        await rig.Until(() => rig.Stage.Said.Contains("Timer: Pasta"), stepMs: 0);
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task Levels_reach_the_stage_only_while_listening()
    {
        using var rig = new Rig();
        rig.Ears.Loud(0.5);
        Assert.Equal(0, rig.Stage.Level);
        rig.Keys.Down();
        rig.Ears.Loud(0.7);
        Assert.Equal(0.7, rig.Stage.Level);
        rig.Keys.Esc();
        await Rig.Calm();
    }

    [Fact]
    public async Task An_involved_request_warms_its_model_while_the_owner_talks()
    {
        using var rig = new Rig();
        rig.Policy.First = r => r.Contains("compare") ? Tier.Smart : Tier.Quick;
        rig.Keys.Down();
        rig.Ears.Hear("compare these two laptops for");
        await rig.Until(() => rig.Brain.Warmed.Contains(Tier.Smart), stepMs: 0);
    }

    /// <summary>The model was guessed from the fourth word on, and "delete this one" has three.</summary>
    [Theory]
    [InlineData("delete", Tier.Smart)]
    [InlineData("use opus", Tier.Deep)]
    public async Task A_short_request_warms_its_model_as_soon_as_its_words_say_so(string heard, Tier tier)
    {
        using var rig = new Rig();
        rig.Policy.First = r => Cue.Core.Claude.TierPolicy.Judge(r, ScreenState.None);
        rig.Keys.Down();
        rig.Ears.Hear(heard);
        await rig.Until(() => rig.Brain.Warmed.Contains(tier), stepMs: 0);
    }

    // ---- races ----

    /// <summary>
    /// Cancels at every point of a request, by every way there is. Whatever the moment: nothing acts afterwards, the keyboard
    /// is given back, and the overlay ends hidden.
    /// </summary>
    [Theory]
    [InlineData("esc")]
    [InlineData("stop")]
    [InlineData("touch")]
    [InlineData("new")]
    [InlineData("dispose")]
    public async Task Cancelled_at_any_point_nothing_happens_afterwards(string how)
    {
        for (var point = 0; point < 9; point++)
        {
            using var rig = new Rig();
            var gates = Enumerable.Range(0, 9).Select(_ => new TaskCompletionSource()).ToArray();
            var reached = 0;
            object Stop(int n) => gates[n].Task;
            rig.Pc.OnStep = (s, _) => { Interlocked.Increment(ref reached); return StepResult.Did("x", s is Step.Find ? "a file" : null); };
            rig.Brain
                .Then(Stop(0), Save, Stop(1), new Step.Type(2, "abc"), Stop(2), new Step.Find("tax"))
                .Then(Stop(3), new Step.Click(3, "Cancel"), Stop(4), new Step.Look())
                .Then(Stop(5), new Step.Hard())
                .Then(Stop(6), Save, Stop(7), new Step.Say("All done."), Stop(8), new Step.Done());
            for (var i = 0; i < point; i++) gates[i].SetResult();
            rig.Speak("do the whole long thing");
            var expected = point switch { 0 => 0, 1 => 1, 2 => 2, 3 => 3, 4 or 5 or 6 => 4, _ => 5 };
            await rig.Until(() => Volatile.Read(ref reached) == expected && rig.Prompt.Turns.Count == (point <= 2 ? 1 : point <= 4 ? 2 : point == 5 ? 3 : 4), $"point {point}");
            await Task.Delay(2);
            switch (how)
            {
                case "esc": rig.Keys.Esc(); break;
                case "stop": rig.Speak("stop"); break;
                case "touch": if (rig.Keys.Acting) rig.Keys.Touch(); else rig.Keys.Esc(); break;
                case "new": rig.Speak("no, volume ten"); break;
                case "dispose": rig.Conductor.Dispose(); break;
            }
            await rig.Until(() => !rig.Conductor.Busy, $"{how} at {point}");
            foreach (var g in gates) g.TrySetResult();
            await Task.Delay(10);
            Assert.False(rig.Keys.Acting);
            Assert.Equal(expected + (how == "new" ? 1 : 0), Volatile.Read(ref reached));
            if (how != "dispose") await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, $"the overlay to hide after {how} at {point}", 100);
            await rig.Until(() => rig.Brain.Disposed == rig.Brain.Begun.Count, "every conversation to be closed", 50);
        }
    }

    /// <summary>Random events in random order, from several threads. It must neither break nor get stuck.</summary>
    [Fact]
    public async Task Any_order_of_events_ends_in_peace()
    {
        var errors = new List<string>();
        for (var seed = 0; seed < 25; seed++)
        {
            var random = new Random(seed);
            using var rig = new Rig(r => r.Settings = new Settings { OpenMic = seed % 2 == 1 });
            rig.Brain.Always = _ => [new Step.Click(1, "Save"), new Step.Type(2, "x"), new Step.Say("Hm."), random.Next(3) switch { 0 => new Step.Look(), 1 => new Step.Ask("Which?"), _ => new Step.Done() }];
            rig.Safety.Rule = (s, _, _) => s is Step.Type && s.GetHashCode() % 3 == 0 ? Verdict.Ask(Levels.Careful, "Sure?") : Verdict.Allow;
            var tasks = Enumerable.Range(0, 3).Select(t => Task.Run(async () =>
            {
                var r = new Random(seed * 100 + t);
                for (var i = 0; i < 40; i++)
                {
                    switch (r.Next(18))
                    {
                        case 0 or 1 or 2: rig.Keys.Down(); break;
                        case 3 or 4: rig.Keys.Up(); break;
                        case 5: rig.Keys.Tap(); break;
                        case 6: rig.Keys.Abort(); break;
                        case 7: rig.Keys.Esc(); break;
                        case 8: rig.Keys.Touch(); break;
                        case 9: rig.Ears.Words = r.Next(3) switch { 0 => "stop", 1 => "do this long thing now", _ => "" }; break;
                        case 10: rig.Ears.Finish("yes"); break;
                        case 11: rig.Ears.Hear("some words here now"); break;
                        case 12: _ = rig.Conductor.SubmitAsync("type a poem about it"); break;
                        case 13: rig.Keys.Box(); rig.Conductor.Typing(true); break;
                        case 14: rig.Conductor.Typing(false); break;
                        case 15: rig.Stage.Silent(); break;
                        case 17: rig.Ears.Voice(); break;
                        case 16: rig.Stage.Answer.TrySetResult("Sam"); rig.Stage.Answer = new(TaskCreationOptions.RunContinuationsAsynchronously); break;
                    }
                    if (r.Next(3) == 0) await Task.Delay(1);
                    if (t == 0) rig.Time.Advance(TimeSpan.FromMilliseconds(20));
                }
            })).ToArray();
            await Task.WhenAll(tasks);
            rig.Keys.Esc();
            await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Mode == Mode.Hidden, $"peace after seed {seed}", 100);
            if (rig.Keys.Acting) errors.Add($"seed {seed}: still acting");
            var before = rig.Pc.Started.Count;
            await Task.Delay(5);
            if (rig.Pc.Started.Count != before) errors.Add($"seed {seed}: acted afterwards");
        }
        Assert.Empty(errors);
    }

    /// <summary>After "open Word" the window may take seconds to come up. Who begins to talk just then is not clicked over.</summary>
    [Fact]
    public async Task A_step_that_waits_for_its_window_holds_still_too_when_the_owner_begins_to_talk()
    {
        using var rig = new Rig();
        var talks = 0;
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Click(3, "Cancel"), new Step.Done());
        rig.Pc.OnRead = () =>
        {
            if (rig.Pc.Did.Count != 1 || Interlocked.Exchange(ref talks, 1) == 1) return;
            rig.Keys.Down();
            SpinWait.SpinUntil(() => rig.Stage.Now.Mode == Mode.Listening, 5000);
        };
        rig.Speak("save it and close this");
        await rig.Until(() => talks == 1 && rig.Stage.Now.Mode == Mode.Listening);
        await Rig.Calm();
        Assert.Single(rig.Pc.Did);
        // They said nothing after all, so it goes on.
        rig.Ears.Words = "";
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Did.Count == 2 && !rig.Conductor.Busy);
        Assert.Equal<Step>([new Step.Click(1, "Save"), new Step.Click(3, "Cancel")], rig.Pc.Steps);
    }
}
