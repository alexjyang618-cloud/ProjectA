using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Switches, battery and power from the words to what the owner reads.</summary>
public class SwitchFlowTests
{
    private static Rig With(StepResult result) { var rig = new Rig(); rig.Pc.OnStep = (_, _) => result; return rig; }

    [Fact]
    public async Task A_switch_needs_no_claude_and_says_how_it_ended()
    {
        using var rig = With(StepResult.Did("night light was on already"));
        await rig.Ask("turn on night light");
        Assert.Equal([new Step.System("nightlight on")], rig.Pc.Steps);
        Assert.Empty(rig.Brain.Begun);
        Assert.Equal("Night light was on already", rig.Stage.Now.Line);
    }

    [Theory]
    [InlineData("is bluetooth on?", "Bluetooth is off", null, "Bluetooth is off.")]
    [InlineData("how much battery is left", "The battery is at 64 percent and charging", null, "The battery is at 64 percent and charging.")]
    [InlineData("which outputs are there", "looked up the sound outputs", "The sound comes from Speakers", "The sound comes from Speakers.")]
    [InlineData("cancel the shutdown", "no shutdown is waiting", null, "No shutdown is waiting.")]
    public async Task A_question_gets_its_answer_said_without_claude(string words, string fact, string? data, string said)
    {
        using var rig = With(StepResult.Did(fact, data));
        await rig.Ask(words);
        Assert.Empty(rig.Brain.Begun);
        Assert.Equal(said, rig.Stage.Now.Line);
    }

    /// <summary>Without Wi-Fi there is no Claude to ask.</summary>
    [Fact]
    public async Task A_radio_that_refuses_ends_in_a_sentence()
    {
        using var rig = With(StepResult.Miss("Windows does not let Cue switch Wi-Fi"));
        await rig.Ask("turn on the wifi");
        Assert.Empty(rig.Brain.Begun);
        Assert.Equal(Mode.Error, rig.Stage.Now.Mode);
        Assert.Contains("Windows does not let Cue switch Wi-Fi", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_switch_that_was_not_found_in_settings_is_left_to_claude_who_sees_the_page()
    {
        using var rig = With(StepResult.Miss("I opened Settings, but could not see the switch for night light"));
        rig.Brain.Then(new Step.Say("I can't find it either."));
        await rig.Ask("turn on night light");
        Assert.Contains(rig.FactsOf(0), f => f.Contains("could not see the switch"));
        Assert.Equal("I can't find it either.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Claude_gets_the_state_in_its_next_turn()
    {
        using var rig = With(StepResult.Did("Bluetooth is off"));
        rig.Brain.Then(new Step.System("bluetooth"));
        rig.Brain.Then(new Step.Say("It is off."));
        await rig.Ask("tell me whether bluetooth might be the reason for this");
        Assert.Contains(rig.FactsOf(1), f => f.Contains("Bluetooth is off"));
    }

    [Theory]
    [InlineData("shut down", "yes", 1)]
    [InlineData("shut down", "no", 0)]
    [InlineData("shut down", "cancel", 0)]
    [InlineData("restart the computer", "yes", 1)]
    public async Task Power_waits_for_a_yes(string words, string answer, int steps)
    {
        using var rig = new Rig(real: true);
        rig.Pc.OnStep = (_, _) => StepResult.Did("the PC shuts down in 10 seconds. Say stop or press Esc to call it off");
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking);
        Assert.Contains("Everything open closes", rig.Stage.Now.Line);
        Assert.Empty(rig.Pc.Steps);
        rig.Speak(answer);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(steps, rig.Pc.Steps.Count);
        Assert.Empty(rig.Brain.Begun);
        if (steps == 1) Assert.Equal("The PC shuts down in 10 seconds. Say stop or press Esc to call it off.", rig.Stage.Now.Line);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("cancel")]
    [InlineData("never mind")]
    [InlineData("")]
    public async Task Stop_and_escape_call_a_shutdown_off(string words)
    {
        using var rig = new Rig();
        rig.Pc.Counting = true;
        if (words.Length > 0) rig.Speak(words); else rig.Keys.Esc();
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Answer, Line: "Called off." });
        Assert.False(rig.Pc.Counting);
        Assert.Empty(rig.Brain.Begun);
    }

    [Fact]
    public async Task Other_words_leave_the_countdown_alone()
    {
        using var rig = new Rig();
        rig.Pc.Counting = true;
        await rig.Ask("volume forty");
        Assert.True(rig.Pc.Counting);
    }
}
