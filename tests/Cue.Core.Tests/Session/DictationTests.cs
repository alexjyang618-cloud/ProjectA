using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>The dictation key, from the press to the words at the cursor.</summary>
public class DictationTests
{
    private static IReadOnlyList<string> Written(Rig rig) => [.. rig.Pc.Steps.OfType<Step.Write>().Select(w => w.Text)];
    private static IReadOnlyList<string> Copied(Rig rig) => [.. rig.Pc.Steps.OfType<Step.Copy>().Select(w => w.Text)];
    private static void Dictate(Rig rig, string words) { rig.Ears.Words = words; rig.Keys.DownToDictate(); rig.Keys.UpFromDictate(); }
    private static async Task Settle(Rig rig) { await rig.Conductor.SettledAsync(); await Rig.Calm(); await rig.Conductor.SettledAsync(); }

    [Fact]
    public async Task Held_words_are_written_at_the_cursor_and_nothing_else_happens()
    {
        using var rig = new Rig(r => r.Settings = new Settings { OpenMic = true });
        var began = 0;
        rig.Conductor.Began += _ => began++;
        rig.Keys.DownToDictate();
        Assert.Equal((Mode.Listening, Dictation.Hint), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        rig.Ears.Hear("what is the latest score of the game");
        Assert.Equal("what is the latest score of the game", rig.Stage.Now.Heard);
        rig.Ears.Words = "What is the latest score? New line. Tell me.";
        rig.Keys.UpFromDictate();
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Line: Dictation.Done }, stepMs: 0);
        var step = Assert.IsType<Step.Write>(rig.Pc.Steps.Single());
        Assert.Equal(("What is the latest score?\nTell me.", true), (step.Text, step.Dictated));
        Assert.Contains(rig.Stage.Shows, s => s.Mode == Mode.Thinking && s.Heard.StartsWith("What is the latest score?", StringComparison.Ordinal));
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, "the pill to go", 50);
        await Settle(rig);
        Assert.Equal(["start", "stop"], rig.Ears.Calls);                    // no open microphone
        Assert.Empty(rig.Prompt.Turns); Assert.Empty(rig.Brain.Warmed); Assert.Equal(0, rig.Brain.Searchers);
        Assert.Equal(0, rig.Pc.Looks + rig.Pc.Settles + rig.Pc.Pictures);
        Assert.Empty(rig.Policy.Started); Assert.Empty(rig.Stage.Said); Assert.Empty(rig.Conductor.Recent.All);
        Assert.Equal(0, began);
        Assert.False(rig.Keys.Acting);
        Assert.False(rig.Conductor.Busy);
    }

    [Fact]
    public async Task A_command_is_only_text()
    {
        using var rig = new Rig();
        Dictate(rig, "Volume 40.");
        await rig.Until(() => Written(rig).Count == 1, stepMs: 0);
        Dictate(rig, "Stop.");
        await rig.Until(() => Written(rig).Count == 2, stepMs: 0);
        Assert.Equal(["Volume 40.", "Stop."], Written(rig));
        Assert.Equal(2, rig.Pc.Steps.Count);
    }

    [Fact]
    public async Task A_tap_ends_with_silence()
    {
        using var rig = new Rig();
        rig.Keys.DownToDictate(); rig.Keys.TapToDictate();
        await rig.Until(() => rig.Ears.Calls.SequenceEqual(["start", "start hands-free"]), stepMs: 0);
        rig.Ears.Hear("hello");
        rig.Ears.Finish("Hello there.");
        await rig.Until(() => rig.Stage.Now.Line == Dictation.Done, stepMs: 0);
        Assert.Equal(["Hello there."], Written(rig));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_tap_the_next_press_ends_it_and_nothing_is_lost(bool tapped)
    {
        using var rig = new Rig();
        rig.Keys.DownToDictate(); rig.Keys.TapToDictate();
        rig.Ears.Hear("hello");
        rig.Ears.Words = "Hello there.";
        rig.Keys.DownToDictate();
        if (tapped) rig.Keys.TapToDictate(); else rig.Keys.UpFromDictate();
        await rig.Until(() => rig.Stage.Now.Line == Dictation.Done, stepMs: 0);
        await Settle(rig);
        Assert.Equal(["Hello there."], Written(rig));
        Assert.Equal(["start", "start hands-free", "stop"], rig.Ears.Calls);
    }

    [Fact]
    public async Task Silence_was_faster_than_the_key_so_a_hold_goes_on_and_a_tap_adds_nothing()
    {
        using var rig = new Rig();
        rig.Keys.DownToDictate(); rig.Keys.TapToDictate();
        rig.Ears.Hear("one");
        rig.Keys.DownToDictate();
        rig.Ears.Finish("One.");
        rig.Ears.Words = "Two.";
        rig.Keys.UpFromDictate();
        await rig.Until(() => Written(rig).Count == 2, stepMs: 0);
        Assert.Equal(["One.", "Two."], Written(rig));

        rig.Keys.DownToDictate(); rig.Keys.TapToDictate();
        rig.Ears.Hear("three");
        rig.Keys.DownToDictate();
        rig.Ears.Finish("Three.");
        rig.Keys.TapToDictate();
        await rig.Until(() => Written(rig).Count == 3 && rig.Stage.Now.Line == Dictation.Done, stepMs: 0);
        await Settle(rig);
        Assert.Equal("cancel", rig.Ears.Calls.Last());
        Assert.False(rig.Conductor.Listening);
    }

    [Fact]
    public async Task Words_that_are_on_their_way_are_waited_for_when_the_key_goes_down_again()
    {
        using var rig = new Rig();
        rig.Ears.Slow = new();
        rig.Keys.DownToDictate(); rig.Keys.UpFromDictate();
        await rig.Until(() => rig.Ears.Calls.Contains("stop"), stepMs: 0);
        rig.Keys.DownToDictate();
        await rig.Conductor.SettledAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(2));                          // far longer than a request would wait
        await Settle(rig);
        rig.Ears.Words = "Two.";
        rig.Ears.Slow.SetResult("One.");
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "start") == 2, stepMs: 0);
        rig.Ears.Slow = null;
        rig.Keys.UpFromDictate();
        await rig.Until(() => Written(rig).Count == 2, stepMs: 0);
        Assert.Equal(["One.", "Two."], Written(rig));
    }

    [Fact]
    public async Task Nothing_said_writes_nothing_and_says_nothing()
    {
        using var rig = new Rig();
        foreach (var words in new[] { "", "...", "  " })
        {
            Dictate(rig, words);
            await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 0);
        }
        await Settle(rig);
        Assert.Empty(rig.Pc.Steps); Assert.Empty(rig.Stage.Toasts);
        rig.Ears.Problem = "The microphone sends nothing.";
        Dictate(rig, "");
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Error, Line: "The microphone sends nothing." }, stepMs: 0);
    }

    [Fact]
    public async Task Without_ears_it_says_why()
    {
        using var rig = new Rig();
        rig.Ears.Ready = false;
        rig.Keys.DownToDictate();
        Assert.Equal((Mode.Error, Conductor.NoEars), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        rig.Keys.UpFromDictate();
        await Settle(rig);
        Assert.Empty(rig.Pc.Steps);
    }

    [Theory]
    [InlineData("there is no text cursor in Photos. Click into a text field first, or give its number", Dictation.NoCursor)]
    [InlineData("Photos did not take the text", Dictation.NotWritten)]
    public async Task Without_a_place_the_words_are_on_the_clipboard(string why, string line)
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (step, _) => step is Step.Write ? StepResult.Miss(why) : StepResult.Did("copied");
        Dictate(rig, "Hello there.");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Error, stepMs: 0);
        Assert.Equal(line, rig.Stage.Now.Line);
        Assert.Equal(["Hello there."], Copied(rig));
    }

    [Fact]
    public async Task What_the_hands_throw_loses_no_words_either()
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (step, _) => step is Step.Write ? throw new InvalidOperationException("broken") : StepResult.Did("copied");
        Dictate(rig, "Hello there.");
        await rig.Until(() => rig.Stage.Now.Line == Dictation.NotWritten, stepMs: 0);
        Assert.Equal(["Hello there."], Copied(rig));
    }

    [Fact]
    public async Task With_the_clipboard_taken_too_the_words_stay_on_the_stage()
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (_, _) => StepResult.Miss("another app is holding the clipboard");
        Dictate(rig, "Hello there.");
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Line: Dictation.Nowhere, Card: "Hello there." }, stepMs: 0);
    }

    /// <summary>What is dictated there may be the password itself.</summary>
    [Fact]
    public async Task Nothing_goes_into_a_password_field_nor_from_there_on_the_clipboard()
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (_, _) => StepResult.Miss("the cursor is in a password field. Only the owner types passwords");
        Dictate(rig, "Hunter two.");
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Error, Line: Dictation.Password }, stepMs: 0);
        Assert.Empty(Copied(rig));
    }

    [Fact]
    public async Task A_lone_line_break_is_written_but_never_copied()
    {
        using var rig = new Rig();
        Dictate(rig, "New line.");
        await rig.Until(() => rig.Stage.Now.Line == Dictation.Done, stepMs: 0);
        Assert.Equal(["\n"], Written(rig));
        rig.Pc.OnStep = (_, _) => StepResult.Miss("no");
        Dictate(rig, "New line.");
        await rig.Until(() => rig.Stage.Now.Line == Dictation.NoBreak, stepMs: 0);
        Assert.Empty(Copied(rig));
    }

    [Fact]
    public async Task Esc_stops_the_listening_and_the_writing()
    {
        using var rig = new Rig();
        rig.Keys.DownToDictate();
        rig.Ears.Hear("hello");
        rig.Keys.Esc();
        rig.Keys.UpFromDictate();
        await Settle(rig);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        Assert.Empty(rig.Pc.Started);

        rig.Pc.Hold = new();
        Dictate(rig, "A very long text.");
        await rig.Until(() => !rig.Pc.Started.IsEmpty, stepMs: 0);
        Assert.True(rig.Keys.Acting);                                       // so Esc is kept from the app
        Dictate(rig, "And one behind it.");
        await rig.Conductor.SettledAsync();
        rig.Keys.Esc();
        await rig.Until(() => rig.Pc.Stopped == 1 && !rig.Keys.Acting, stepMs: 0);
        await Settle(rig);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        Assert.Single(rig.Pc.Started);
        rig.Pc.Hold = null;
        Dictate(rig, "The next one works.");
        await rig.Until(() => Written(rig).Count == 1 && rig.Stage.Now.Line == Dictation.Done, stepMs: 0);
    }

    [Fact]
    public async Task Hands_that_hang_are_given_up_and_the_words_kept()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new(); rig.Pc.Deaf = true;
        Dictate(rig, "Hello there.");
        await rig.Until(() => !rig.Pc.Started.IsEmpty, stepMs: 0);
        await rig.Until(() => rig.Stage.Now.Line == Dictation.Nowhere, "both limits", 200);
        Assert.False(rig.Keys.Acting);
    }

    [Fact]
    public async Task A_shortcut_with_the_key_brings_the_answer_back()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("It rains at four."));
        await rig.Ask("do i need an umbrella today");
        await rig.Until(() => rig.Stage.Now.Line == "It rains at four.");
        rig.Keys.DownToDictate();
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        rig.Keys.AbortDictate();
        await Settle(rig);
        Assert.Equal("It rains at four.", rig.Stage.Now.Line);
        Assert.Empty(Written(rig));
    }

    [Fact]
    public async Task The_talk_key_ends_a_dictation_which_is_written_and_then_listens()
    {
        using var rig = new Rig();
        rig.Keys.DownToDictate(); rig.Keys.TapToDictate();
        rig.Ears.Hear("hello");
        rig.Ears.Slow = new();
        rig.Keys.Down();
        await rig.Until(() => rig.Ears.Calls.Contains("stop"), stepMs: 0);
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        rig.Ears.Slow.SetResult("Hello there.");
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "start") == 2, stepMs: 0);
        rig.Ears.Slow = null;
        rig.Ears.Words = "volume forty";
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 2);
        Assert.Equal(["Hello there."], Written(rig));
        Assert.Contains(new Step.Volume(40), rig.Pc.Steps);
    }

    [Fact]
    public async Task The_dictation_key_takes_the_place_of_a_request_that_is_being_spoken()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Tap();
        rig.Ears.Hear("open");
        Dictate(rig, "Hello there.");
        await rig.Until(() => rig.Stage.Now.Line == Dictation.Done, stepMs: 0);
        Assert.Equal(["Hello there."], Written(rig));
        Assert.Empty(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task A_request_whose_words_are_nearly_there_still_begins()
    {
        using var rig = new Rig();
        rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        await rig.Until(() => rig.Ears.Calls.Contains("stop"), stepMs: 0);
        rig.Keys.DownToDictate();
        await rig.Conductor.SettledAsync();
        rig.Ears.Slow.SetResult("volume forty");
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "start") == 2, stepMs: 0);
        rig.Ears.Slow = null;
        rig.Ears.Words = "Hello there.";
        rig.Keys.UpFromDictate();
        await rig.Until(() => rig.Pc.Steps.Count == 2);
        Assert.Contains(new Step.Volume(40), rig.Pc.Steps);
        Assert.Equal(["Hello there."], Written(rig));
    }

    [Fact]
    public async Task A_request_that_only_thinks_goes_on()
    {
        using var rig = new Rig();
        var thinking = new TaskCompletionSource();
        rig.Brain.Then(thinking.Task, new Step.Say("Four people."), new Step.Done());
        rig.Speak("who is in this meeting");
        await rig.Until(() => rig.Prompt.Turns.Count == 1);
        Dictate(rig, "Hello there.");
        await rig.Until(() => Written(rig).Count == 1, stepMs: 0);
        await Settle(rig);
        Assert.True(rig.Conductor.Busy);
        Assert.Equal(Mode.Thinking, rig.Stage.Now.Mode);
        thinking.SetResult();
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line == "Four people.");
        Assert.Equal("who is in this meeting", rig.Conductor.Recent.All.Single().Request);
    }

    [Fact]
    public async Task A_request_that_has_the_pc_stops_as_when_the_owner_types()
    {
        using var rig = new Rig();
        var more = new TaskCompletionSource();
        rig.Brain.Then(new Step.Click(1, "Save"), more.Task, new Step.Click(3, "Cancel"), new Step.Done());
        rig.Speak("save this and close it");
        await rig.Until(() => rig.Pc.Steps.Count == 1 && rig.Keys.Acting);
        Dictate(rig, "Hello there.");
        await rig.Until(() => rig.Stage.Now.Line == Dictation.DoneAndStopped);
        Assert.False(rig.Conductor.Busy);
        Assert.Equal([new Step.Click(1, "Save"), new Step.Write("Hello there.") { Dictated = true }], rig.Pc.Steps);
        Assert.False(rig.Keys.Acting);
    }

    [Fact]
    public async Task While_cue_asks_something_it_does_not_dictate()
    {
        using var rig = new Rig();
        rig.Safety.Rule = (step, _, _) => step is Step.Click ? new Verdict(Ruling.Ask, "Click Send?") : Verdict.Allow;
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("send it");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking);
        Dictate(rig, "Yes.");
        await Settle(rig);
        Assert.Equal(Mode.Asking, rig.Stage.Now.Mode);
        Assert.Equal(("Cue", Dictation.AnswerFirst), rig.Stage.Toasts.Single());
        Assert.Empty(rig.Pc.Steps);
        Assert.Single(rig.Ears.Calls, c => c == "start");
        rig.Stage.Yes.SetResult(true);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.IsType<Step.Click>(rig.Pc.Steps.Single());
    }

    [Fact]
    public async Task While_the_typing_box_is_open_it_does_not_dictate()
    {
        using var rig = new Rig();
        rig.Keys.Box();
        rig.Conductor.Typing(true);
        Dictate(rig, "Hello there.");
        await Settle(rig);
        Assert.Equal(("Cue", Dictation.BoxFirst), rig.Stage.Toasts.Single());
        Assert.Empty(rig.Pc.Steps); Assert.Empty(rig.Ears.Calls);
    }

    [Fact]
    public async Task Two_quick_dictations_are_written_one_after_the_other()
    {
        using var rig = new Rig();
        var hold = rig.Pc.Hold = new();
        Dictate(rig, "One.");
        await rig.Until(() => rig.Pc.Started.Count == 1, stepMs: 0);
        Dictate(rig, "Two.");
        await Settle(rig);
        Assert.Single(rig.Pc.Started);
        rig.Pc.Hold = null;
        hold.SetResult();
        await rig.Until(() => Written(rig).Count == 2 && rig.Stage.Now.Line == Dictation.Done, stepMs: 0);
        Assert.Equal(["One.", "Two."], Written(rig));
        Assert.False(rig.Keys.Acting);
    }

    [Fact]
    public async Task A_microphone_that_does_not_start_is_said()
    {
        using var rig = new Rig();
        rig.Ears.StartFails = new InvalidOperationException("no device");
        rig.Keys.DownToDictate();
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Error, stepMs: 0);
        rig.Keys.UpFromDictate();
        await Settle(rig);
        Assert.Empty(rig.Pc.Steps);
    }
}
