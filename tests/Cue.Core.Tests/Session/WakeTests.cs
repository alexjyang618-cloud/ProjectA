using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

internal sealed partial class FakeEars : IWakeEars
{
    /// <summary>Whether the phrase would be heard now, and how often that was switched on.</summary>
    public volatile bool Armed;
    public int Arms;
    public void Arm(bool on) { if (on) Interlocked.Increment(ref Arms); Armed = on; }
    public event Action? Woke;
    /// <summary>"Hey Cue." Real ears are not armed any more after it.</summary>
    public void HeyCue() { Armed = false; Woke?.Invoke(); }
}

/// <summary>"Hey Cue" instead of a key: when it counts, and what it begins.</summary>
public class WakeTests
{
    private static Rig New(string speak = "never", bool real = false) => new(r => { r.Settings = new Settings { WakeWord = true, Speak = speak }; if (real) r.Safety.Real = new(); });
    private static async Task Pass(Rig rig, double ms) { rig.Time.Advance(TimeSpan.FromMilliseconds(ms)); await rig.Conductor.SettledAsync(); await Rig.Calm(); }

    /// <summary>Settled and armed.</summary>
    private static async Task<Rig> Waiting(string speak = "never", bool real = false)
    {
        var rig = New(speak, real);
        rig.Conductor.WakeWordChanged();
        await rig.Until(() => rig.Ears.Armed, "the ears to be armed", 50);
        return rig;
    }

    private static async Task Never(Rig rig, double ms = 5000) { await Pass(rig, ms); Assert.False(rig.Ears.Armed); }

    [Fact]
    public async Task Off_means_off()
    {
        using var rig = new Rig();
        rig.Conductor.WakeWordChanged();
        await rig.Ask("open notes");
        await Pass(rig, 20_000);
        Assert.Equal((0, false), (rig.Ears.Arms, rig.Ears.Armed));
    }

    [Fact]
    public async Task Switched_on_and_off_while_Cue_runs()
    {
        using var rig = new Rig();
        rig.Settings = rig.Settings with { WakeWord = true };
        rig.Conductor.WakeWordChanged();
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
        rig.Settings = rig.Settings with { WakeWord = false };
        rig.Conductor.WakeWordChanged();
        await rig.Until(() => !rig.Ears.Armed, stepMs: 0);
    }

    [Fact]
    public async Task While_it_waits_the_stage_shows_nothing()
    {
        using var rig = await Waiting();
        await Pass(rig, 60_000);
        Assert.Empty(rig.Stage.Shows);
        Assert.True(rig.Ears.Armed);
        Assert.Equal(1, rig.Ears.Arms);
    }

    [Fact]
    public async Task The_phrase_begins_a_hands_free_take_that_runs_already()
    {
        using var rig = await Waiting("tapped");
        rig.Brain.Then(new Step.Say("It rains at four."));
        rig.Ears.HeyCue();
        await rig.Conductor.SettledAsync();
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        Assert.True(rig.Conductor.Listening);
        rig.Ears.Hear("do i need an umbrella");
        Assert.Equal("do i need an umbrella", rig.Stage.Now.Heard);
        rig.Ears.Finish("Do I need an umbrella today?");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line == "It rains at four.");
        Assert.Equal("Do I need an umbrella today?", rig.Prompt.Turns.Single().Request);
        // The ears had begun by themselves. Started again they would lose the words.
        Assert.DoesNotContain(rig.Ears.Calls, c => c.StartsWith("start") || c == "cancel");
        // As after a tap, the answer is spoken.
        await rig.Until(() => rig.Stage.Said.Contains("It rains at four."));
    }

    [Fact]
    public async Task The_phrase_alone_ends_without_a_word()
    {
        using var rig = await Waiting();
        rig.Ears.HeyCue();
        await rig.Conductor.SettledAsync();
        await Pass(rig, 6000);
        rig.Ears.Finish("");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 0);
        Assert.Empty(rig.Stage.Toasts); Assert.Empty(rig.Stage.Said); Assert.Empty(rig.Prompt.Turns);
        Assert.False(rig.Conductor.Busy);
        await rig.Until(() => rig.Ears.Armed, "the next one", 50);
    }

    [Fact]
    public async Task Not_while_a_key_is_held_and_a_moment_after()
    {
        using var rig = await Waiting();
        rig.Keys.Down();
        await rig.Until(() => !rig.Ears.Armed, stepMs: 0);
        await Never(rig);
        rig.Ears.Words = ""; rig.Keys.Up();
        await rig.Until(() => !rig.Conductor.Listening, stepMs: 0);
        await Never(rig, Conductor.ChimeIsOver.TotalMilliseconds - 100);
        await Pass(rig, 200);
        await rig.Until(() => rig.Ears.Armed, stepMs: 0);
    }

    [Fact]
    public async Task Not_while_the_owner_dictates()
    {
        using var rig = await Waiting();
        rig.Keys.DownToDictate();
        await rig.Until(() => !rig.Ears.Armed, stepMs: 0);
        await Never(rig);
    }

    [Fact]
    public async Task Not_while_the_typing_box_is_open()
    {
        using var rig = await Waiting();
        rig.Conductor.Typing(true);
        await rig.Until(() => !rig.Ears.Armed, stepMs: 0);
        await Never(rig, 60_000);
        rig.Conductor.Typing(false);
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
    }

    [Fact]
    public async Task Not_while_a_request_runs()
    {
        using var rig = await Waiting();
        rig.Pc.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Say("Sent."));
        rig.Speak("press the send button in this window");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        await Never(rig, 1500);
        rig.Pc.Hold.SetResult();
        rig.Pc.Hold = null;
        await rig.Until(() => !rig.Conductor.Busy);
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
    }

    [Fact]
    public async Task Cues_own_voice_never_wakes_it()
    {
        using var rig = await Waiting("always");
        rig.Brain.Then(new Step.Say("Say “Hey Cue” and then what you want."));
        await rig.Ask("how does the wake word work please");
        await rig.Until(() => rig.Stage.Said.Count == 1, stepMs: 0);
        // Also before the voice has begun, and for as long as it speaks.
        await Never(rig, 3000);
        rig.Stage.Sound(true);
        await Never(rig, 30_000);
        rig.Stage.Sound(false);
        await Never(rig, Conductor.RoomIsQuiet.TotalMilliseconds);
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
    }

    [Fact]
    public async Task A_voice_that_no_request_asked_for_counts_too()
    {
        using var rig = await Waiting();
        rig.Stage.Sound(true);          // a sample in the settings
        await rig.Until(() => !rig.Ears.Armed, stepMs: 0);
        await Never(rig);
        rig.Stage.Sound(false);
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
    }

    [Fact]
    public async Task A_line_that_is_never_heard_does_not_end_it_for_good()
    {
        using var rig = await Waiting("always");
        rig.Brain.Then(new Step.Say("It rains at four."));
        await rig.Ask("do i need an umbrella today");
        await Never(rig, 5000);
        await rig.Until(() => rig.Ears.Armed, "the ears, without a voice", 100);
    }

    [Fact]
    public async Task Not_while_something_rings()
    {
        using var rig = await Waiting();
        rig.Conductor.Timers.Add(default, "Pasta", false, null, after: TimeSpan.FromSeconds(10));
        rig.Time.Advance(TimeSpan.FromSeconds(11));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        await Never(rig, 3000);
        rig.Keys.Esc();
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
    }

    [Fact]
    public async Task A_phrase_that_comes_too_late_is_dropped()
    {
        using var rig = await Waiting();
        rig.Conductor.Typing(true);
        await rig.Until(() => !rig.Ears.Armed, stepMs: 0);
        rig.Ears.HeyCue();
        await rig.Until(() => rig.Ears.Calls.Contains("cancel"), stepMs: 0);
        Assert.False(rig.Conductor.Listening);
        Assert.Empty(rig.Stage.Shows);
    }

    [Fact]
    public async Task The_key_and_the_phrase_at_once_are_one_take_of_the_key()
    {
        using var rig = await Waiting();
        rig.Keys.Down();
        rig.Ears.HeyCue();
        await rig.Conductor.SettledAsync();
        await Rig.Calm();
        Assert.Equal(["start"], rig.Ears.Calls);
        Assert.True(rig.Conductor.Listening);
    }

    // ---- the wake word is no yes ----

    private static async Task<Rig> Asked()
    {
        var rig = await Waiting();
        rig.Safety.Rule = (s, _, _) => s is Step.Click { N: 5 } ? Verdict.Ask(Kinds.Send, "Send this message to Sam?", "See you at six") : Verdict.Allow;
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Say("Sent."));
        rig.Ears.HeyCue();
        rig.Ears.Finish("Send it to Sam already.");
        // It asks, although nobody touched a key, and only then the ears wait again.
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
        Assert.Equal((Mode.Asking, true), (rig.Stage.Now.Mode, rig.Stage.Now.YesNo));
        return rig;
    }

    [Fact]
    public async Task The_phrase_alone_is_no_yes_to_a_question()
    {
        using var rig = await Asked();
        rig.Ears.HeyCue();
        rig.Ears.Finish("");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking, stepMs: 0);
        await Pass(rig, 3000);
        Assert.Empty(rig.Pc.Did);
        Assert.Equal(Mode.Asking, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task A_yes_after_the_phrase_answers_the_question_that_was_there()
    {
        using var rig = await Asked();
        rig.Ears.HeyCue();
        rig.Ears.Finish("Yes.");
        await rig.Until(() => rig.Stage.Now.Line == "Sent.");
        Assert.Single(rig.Pc.Did);
    }

    [Fact]
    public async Task A_yes_that_began_before_the_question_is_none()
    {
        using var rig = await Waiting();
        rig.Safety.Rule = (s, _, _) => s is Step.Click { N: 5 } ? Verdict.Ask(Kinds.Send, "Send this message to Sam?", "See you at six") : Verdict.Allow;
        rig.Brain.Then(new Step.Click(5, "Send"), new Step.Say("Sent."));
        rig.Speak("send it to sam already");
        rig.Ears.HeyCue();              // the ears heard it before they were told to stop
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Ears.Finish("Yes.");
        await Pass(rig, 1000);
        Assert.Empty(rig.Pc.Did);
        Assert.Equal(Mode.Asking, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task The_microphone_may_stay_open_after_the_answer()
    {
        using var rig = await Waiting("tapped");
        rig.Settings = rig.Settings with { OpenMic = true };
        rig.Brain.Then(new Step.Say("It rains at four."));
        rig.Ears.HeyCue();
        rig.Ears.Finish("Do I need an umbrella today?");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Said.Count == 1);
        rig.Stage.Silent();
        await rig.Until(() => rig.Ears.Calls.Contains("open"), stepMs: 20);
        Assert.False(rig.Ears.Armed);
        rig.Ears.Finish("");
        await rig.Until(() => rig.Ears.Armed, stepMs: 50);
    }
}
