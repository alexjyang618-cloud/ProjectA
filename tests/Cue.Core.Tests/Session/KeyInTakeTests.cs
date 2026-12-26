using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What the ears are told about the key while a take runs, and what the owner is told when the microphone fails.</summary>
public class KeyInTakeTests
{
    private static async Task Settle(Rig rig, Func<bool> done) => await rig.Until(done, stepMs: 0);

    [Fact]
    public async Task Holding_the_key_in_a_hands_free_take_keeps_silence_from_ending_it()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Tap();
        rig.Ears.Hear("Sam");
        rig.Keys.Down();
        await Settle(rig, () => rig.Ears.Key.SequenceEqual(["held"]));
        // The tap gave twenty seconds for a first word and a question of Cue's seven; with the key held they do not count.
        rig.Time.Advance(TimeSpan.FromSeconds(60));
        await Rig.Calm();
        Assert.DoesNotContain("stop", rig.Ears.Calls);
        rig.Ears.Words = "volume thirty";
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        Assert.Equal(["held"], rig.Ears.Key);
    }

    [Fact]
    public async Task An_answer_to_a_question_can_be_held_with_a_pause_in_it()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Ask("Sam Miller or Sam Ortiz?")).Then(new Step.Done());
        rig.Keys.Down(); rig.Keys.Tap();
        await Settle(rig, () => rig.Ears.Calls.Contains("start hands-free"));
        rig.Ears.Finish("write to Sam for me please");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Asking && rig.Stage.Said.Count == 1);
        rig.Stage.Silent();
        await Settle(rig, () => rig.Ears.Calls.Count(c => c == "start hands-free") == 2);
        rig.Keys.Down();
        await Settle(rig, () => rig.Ears.Key.Contains("held"));
        rig.Time.Advance(TimeSpan.FromSeconds(9));
        await Rig.Calm();
        Assert.DoesNotContain("stop", rig.Ears.Calls);
        rig.Ears.Words = "Sam Ortiz";
        rig.Keys.Up();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal("Sam Ortiz", rig.Prompt.Turns[1].Results.Single().Data);
    }

    [Fact]
    public async Task A_shortcut_with_the_talk_key_leaves_the_take_hands_free()
    {
        using var rig = new Rig();
        rig.Keys.Down(); rig.Keys.Tap();
        rig.Keys.Down(); rig.Keys.Abort();
        await Settle(rig, () => rig.Ears.Key.SequenceEqual(["held", "tapped"]));
        Assert.Equal(Mode.Listening, rig.Stage.Now.Mode);
        await rig.Until(() => rig.Ears.Calls.Contains("stop"), stepMs: 200);         // and the limits count again
    }

    [Fact]
    public async Task The_key_right_after_a_take_asks_for_its_words_at_once()
    {
        using var rig = new Rig();
        rig.Brain.Always = _ => [new Step.Done()];
        var words = rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        await Settle(rig, () => rig.Ears.Calls.Contains("stop"));
        Assert.Empty(rig.Ears.Key);
        rig.Keys.Down();
        await Settle(rig, () => rig.Ears.Key.SequenceEqual(["hurry"]));
        rig.Ears.Slow = null;
        words.SetResult("tell Mia I am on my way");
        await Settle(rig, () => rig.Ears.Calls.Count(c => c == "start") == 2);
        Assert.DoesNotContain("cancel", rig.Ears.Calls);
    }

    [Fact]
    public async Task Escape_while_the_last_words_come_in_drops_them()
    {
        using var rig = new Rig();
        var words = rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        await Settle(rig, () => rig.Ears.Calls.Contains("stop"));
        rig.Keys.Esc();
        await Settle(rig, () => rig.Ears.Calls.Contains("cancel"));
        words.SetResult("volume thirty");
        await Rig.Calm();
        Assert.Empty(rig.Pc.Steps);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task A_microphone_that_fails_while_the_key_is_held_is_told_at_once()
    {
        using var rig = new Rig();
        rig.Keys.Down();
        await Settle(rig, () => rig.Ears.Calls.Contains("start"));
        rig.Ears.Break("The microphone is gone.");
        await Settle(rig, () => rig.Stage.Now is { Mode: Mode.Error, Line: "The microphone is gone." });
        // The key comes up later: that is no request any more.
        rig.Keys.Up();
        await Rig.Calm();
        Assert.DoesNotContain("stop", rig.Ears.Calls);
        Assert.Equal(Mode.Error, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task And_a_request_that_runs_goes_on_with_a_small_message()
    {
        using var rig = new Rig();
        rig.Brain.Always = _ => [new TaskCompletionSource().Task];
        rig.Speak("write a long letter to Sam");
        await rig.Until(() => rig.Prompt.Turns.Count == 1);
        rig.Keys.Down();
        await Settle(rig, () => rig.Ears.Calls.Count(c => c == "start") == 2);
        rig.Ears.Break("The microphone is gone.");
        await Settle(rig, () => rig.Stage.Toasts.Any(t => t.Text.Contains("The microphone is gone.")));
        Assert.True(rig.Conductor.Busy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_words_because_of_the_microphone_is_said_and_not_swallowed(bool busy)
    {
        using var rig = new Rig();
        rig.Brain.Always = _ => [new TaskCompletionSource().Task];
        if (busy) { rig.Speak("write a long letter to Sam"); await rig.Until(() => rig.Prompt.Turns.Count == 1); }
        rig.Ears.Problem = "The headset was still waking up.";
        rig.Speak("");
        if (busy) await Settle(rig, () => rig.Stage.Toasts.Any(t => t.Text.Contains("waking up")));
        else await Settle(rig, () => rig.Stage.Now is { Mode: Mode.Error, Line: "The headset was still waking up." });
        Assert.Equal(busy, rig.Conductor.Busy);
    }

    [Fact]
    public async Task The_microphone_may_break_when_nobody_listens()
    {
        using var rig = new Rig();
        rig.Ears.Break("gone");
        await Rig.Calm();
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }
}
