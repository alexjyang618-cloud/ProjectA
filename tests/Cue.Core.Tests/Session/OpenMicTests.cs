using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Session;

/// <summary>The microphone that is open for some seconds after an answer.</summary>
public class OpenMicTests
{
    private static Rig New(string speak = "always") => new(r => r.Settings = new Settings { OpenMic = true, Speak = speak });
    private static int Opened(Rig rig) => rig.Ears.Calls.Count(c => c == "open");
    private static bool Shown(Rig rig) => rig.Stage.Now is { Mode: Mode.Answer, Open: true };
    private static async Task Pass(Rig rig, double ms) { rig.Time.Advance(TimeSpan.FromMilliseconds(ms)); await rig.Conductor.SettledAsync(); await Rig.Calm(); }

    /// <summary>A held request, answered aloud, up to the open microphone.</summary>
    private static async Task<Rig> Answered(string answer = "It rains at four.")
    {
        var rig = New();
        rig.Brain.Then(new Step.Say(answer));
        await rig.Ask("do i need an umbrella today");
        rig.Stage.Silent();
        await rig.Until(() => Shown(rig), "the open microphone", 20);
        return rig;
    }

    [Fact]
    public async Task It_opens_after_an_answer_once_the_voice_and_the_room_are_silent()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Say("It rains at four."));
        await rig.Ask("do i need an umbrella today");
        await Pass(rig, 1500);
        Assert.Equal(0, Opened(rig));                                    // the voice has not even begun
        rig.Stage.Sound(true);
        await Pass(rig, 500);
        rig.Stage.Sound(false);
        await Pass(rig, Conductor.RoomIsQuiet.TotalMilliseconds - 50);
        Assert.Equal(0, Opened(rig));
        await Pass(rig, 60);
        await rig.Until(() => Shown(rig), stepMs: 0);
        Assert.Equal("It rains at four.", rig.Stage.Now.Line);           // the answer stays in sight
        Assert.Equal(TimeSpan.FromMilliseconds(OpenMic.OpenMs), rig.Stage.Now.Stay);
        Assert.Equal(1, Opened(rig));
        Assert.DoesNotContain("start hands-free", rig.Ears.Calls);
    }

    [Fact]
    public async Task Off_means_off()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("It rains at four."));
        await rig.Ask("do i need an umbrella today");
        rig.Stage.Silent();
        await Pass(rig, 2000);
        Assert.Equal(0, Opened(rig));
    }

    [Fact]
    public async Task An_answer_that_is_not_spoken_opens_it_after_its_sound()
    {
        using var rig = New("never");
        rig.Brain.Then(new Step.Say("It rains at four."));
        rig.Speak("do i need an umbrella today");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Mode == Mode.Answer, stepMs: 0);
        await Pass(rig, Conductor.ChimeIsOver.TotalMilliseconds - 50);
        Assert.Equal(0, Opened(rig));
        await Pass(rig, 60);
        await rig.Until(() => Shown(rig), stepMs: 0);
    }

    [Fact]
    public async Task What_the_owner_says_is_the_next_request_and_opens_it_again()
    {
        using var rig = await Answered();
        var looks = rig.Pc.Looks;
        await Rig.Calm();
        Assert.Equal(looks, rig.Pc.Looks);                               // the screen is not read for a silence
        rig.Ears.Voice();
        await rig.Conductor.SettledAsync();
        Assert.Equal((Mode.Listening, true), (rig.Stage.Now.Mode, rig.Stage.Now.Open));
        rig.Ears.Hear("and tomorrow");
        Assert.Equal((Mode.Listening, "and tomorrow", true), (rig.Stage.Now.Mode, rig.Stage.Now.Heard, rig.Stage.Now.Open));
        rig.Brain.Then(new Step.Say("Tomorrow is dry."));
        rig.Ears.Finish("And tomorrow?");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line == "Tomorrow is dry.");
        Assert.Contains("It rains at four.", rig.Prompt.Turns[1].Recent.Single().Outcome);
        rig.Stage.Silent();
        await rig.Until(() => Opened(rig) == 2 && Shown(rig), "the next one", 20);
    }

    [Fact]
    public async Task A_window_in_silence_closes_without_a_word_and_is_the_last()
    {
        using var rig = await Answered();
        var (shows, said) = (rig.Stage.Shows.Count, rig.Stage.Said.Count);
        rig.Time.Advance(TimeSpan.FromSeconds(6));
        rig.Ears.Finish("");
        await rig.Conductor.SettledAsync();
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        Assert.Equal(shows + 1, rig.Stage.Shows.Count);
        rig.Stage.Silent();
        await Pass(rig, 20_000);
        Assert.Equal((1, said, 0), (Opened(rig), rig.Stage.Said.Count, rig.Stage.Toasts.Count));
    }

    [Fact]
    public async Task A_card_stays_after_the_window_for_the_time_it_has()
    {
        using var rig = New("never");
        rig.Brain.Then(new Step.Say("Three trains."), new Step.Card("| a | b |"));
        await rig.Ask("which trains go to lisbon", stepMs: 0);
        await rig.Until(() => Shown(rig), stepMs: 20);
        rig.Time.Advance(TimeSpan.FromSeconds(6));
        rig.Ears.Finish("");
        await rig.Conductor.SettledAsync();
        Assert.Equal((Mode.Answer, false, "| a | b |"), (rig.Stage.Now.Mode, rig.Stage.Now.Open, rig.Stage.Now.Card));
        Assert.InRange(rig.Stage.Now.Stay.TotalSeconds, 150, 176);
        await Pass(rig, 177_000);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Theory]
    [InlineData("Yeah.")] [InlineData("Okay.")] [InlineData("Thank you.")] [InlineData("Great, thanks.")] [InlineData("No.")] [InlineData("Mm.")] [InlineData(" ... ")]
    public async Task Words_that_ask_for_nothing_are_nothing(string words)
    {
        using var rig = await Answered();
        if (words == "Mm.") words = "";
        rig.Ears.Voice(); rig.Ears.Hear(words);
        rig.Ears.Finish(words);
        await Rig.Calm();
        Assert.False(rig.Conductor.Busy);
        Assert.Single(rig.Prompt.Turns);
        Assert.NotEqual(Mode.Listening, rig.Stage.Now.Mode);
        Assert.Empty(rig.Stage.Toasts);
    }

    [Fact]
    public async Task A_yes_counts_when_Cue_has_just_offered_something()
    {
        using var rig = await Answered("It is not installed. Shall I open Paint?");
        rig.Brain.Then(new Step.Open("Paint"), new Step.Done());
        rig.Ears.Voice();
        rig.Ears.Finish("Yes.");
        await rig.Until(() => rig.Pc.Steps.Count == 1);
    }

    [Fact]
    public async Task A_question_to_an_owner_who_tapped_keeps_its_own_rule()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Say("Shall I open Paint?"));
        rig.Keys.Down(); rig.Keys.Tap();
        rig.Ears.Finish("open photoshop for me please");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Said.Count == 1);
        rig.Stage.Silent();
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "start hands-free") == 2, stepMs: 0);
        await Pass(rig, 1000);
        Assert.Equal(0, Opened(rig));
    }

    [Fact]
    public async Task Not_after_a_typed_request_a_plain_command_a_no_a_failure_or_a_stop()
    {
        async Task Never(string what, Func<Rig, Task> act)
        {
            using var rig = New();
            await act(rig);
            await rig.Until(() => !rig.Conductor.Busy, what);
            rig.Stage.Silent();
            for (var i = 0; i < 4; i++) await Pass(rig, 500);
            Assert.True(Opened(rig) == 0, what);
        }
        await Never("typed", r => { r.Brain.Then(new Step.Say("Blue.")); return r.Conductor.SubmitAsync("what colour is the sky"); });
        await Never("plain", r => r.Ask("volume 30"));
        await Never("failed", r => { r.Brain.Then(new BrainException(BrainState.SignedOut, "Sign in first.")); return r.Ask("what colour is the sky"); });
        await Never("said no", async r =>
        {
            r.Safety.Rule = (s, _, _) => s is Step.Click ? Verdict.Ask(Kinds.Send, "Send it?") : Verdict.Allow;
            r.Brain.Then(new Step.Click(5, "Send"));
            r.Speak("send this to everyone now");
            await r.Until(() => r.Stage.Questions.Count == 1);
            r.Stage.Yes.TrySetResult(false);
        });
        foreach (var stop in new Action<Rig>[] { r => r.Keys.Esc(), r => { r.Keys.Acting = true; r.Keys.Touch(); }, r => r.Speak("wait") })
            await Never("stopped", async r =>
            {
                r.Pc.Hold = new();
                r.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
                r.Speak("save it under a new name");
                await r.Until(() => r.Pc.Started.Count == 1);
                stop(r);
            });
    }

    [Fact]
    public async Task Whoever_does_something_else_before_it_opens_is_left_alone()
    {
        foreach (var act in new Action<Rig>[] { r => r.Keys.Esc(), r => r.Conductor.Typing(true), r => r.Conductor.WentDark(), r => { r.Keys.Down(); r.Keys.Abort(); } })
        {
            using var rig = New();
            rig.Brain.Then(new Step.Say("It rains at four."));
            await rig.Ask("do i need an umbrella today");
            rig.Stage.Silent();
            act(rig);
            await Pass(rig, 1000);
            Assert.Equal(0, Opened(rig));
        }
    }

    [Fact]
    public async Task A_microphone_that_does_not_open_is_not_worth_a_message()
    {
        foreach (var fails in new[] { false, true })
        {
            using var rig = New();
            (rig.Ears.Opens, rig.Ears.StartFails) = (false, null);
            rig.Brain.Then(new Step.Say("It rains at four."));
            await rig.Ask("do i need an umbrella today");
            if (fails) rig.Ears.StartFails = new InvalidOperationException("no microphone");
            rig.Stage.Silent();
            await rig.Until(() => Opened(rig) == 1, stepMs: 20);
            await rig.Until(() => !rig.Conductor.Listening, stepMs: 0);
            Assert.DoesNotContain(rig.Stage.Shows, s => s.Open || s.Mode == Mode.Error);
            await rig.Until(() => rig.Stage.Now.Mode == Mode.Hidden, stepMs: 100);
        }
    }

    [Fact]
    public async Task A_microphone_that_sends_nothing_does_not_stay_open()
    {
        using var rig = await Answered();
        await Pass(rig, 9_100);
        Assert.Equal((Mode.Hidden, false), (rig.Stage.Now.Mode, rig.Conductor.Listening));
        Assert.Equal("cancel", rig.Ears.Calls.Last());
    }

    [Fact]
    public async Task A_tap_in_the_window_is_an_ordinary_take()
    {
        using var rig = await Answered();
        rig.Keys.Down();
        Assert.Equal((Mode.Listening, false), (rig.Stage.Now.Mode, rig.Stage.Now.Open));
        rig.Keys.Tap();
        await rig.Until(() => rig.Ears.Calls.Contains("start hands-free"), stepMs: 0);
        Assert.Equal(["open", "cancel", "start", "start hands-free"], rig.Ears.Calls.SkipWhile(c => c != "open"));
        rig.Brain.Then(new Step.Say("Tomorrow is dry."));
        rig.Ears.Finish("And tomorrow?");
        await rig.Until(() => rig.Prompt.Turns.Count == 2);
    }

    [Fact]
    public async Task A_shortcut_with_the_talk_key_brings_the_answer_back()
    {
        using var rig = await Answered();
        rig.Keys.Down(); rig.Keys.Abort();
        await rig.Conductor.SettledAsync();
        Assert.Equal((Mode.Answer, false, "It rains at four."), (rig.Stage.Now.Mode, rig.Stage.Now.Open, rig.Stage.Now.Line));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_while_the_owner_talks_already_loses_nothing(bool tap)
    {
        using var rig = await Answered();
        rig.Ears.Voice(); rig.Ears.Hear("and what about");
        rig.Ears.Words = "Okay.";                                        // with a key also a small word is meant for Cue
        rig.Keys.Down();
        if (tap) rig.Keys.Tap(); else rig.Keys.Up();
        await rig.Conductor.SettledAsync();
        Assert.DoesNotContain("cancel", rig.Ears.Calls.SkipWhile(c => c != "open"));
        rig.Brain.Then(new Step.Say("Tomorrow is dry."));
        if (tap)
        {
            Assert.True(rig.Conductor.Listening);
            rig.Ears.Finish("And what about tomorrow?");
            await rig.Until(() => rig.Prompt.Turns.Count == 2);
        }
        else await rig.Until(() => rig.Ears.Calls.Last() == "stop" && rig.Stage.Now.Mode == Mode.Hidden, stepMs: 0);
    }

    [Fact]
    public async Task Esc_closes_it_and_the_answer()
    {
        using var rig = await Answered();
        rig.Keys.Esc();
        await rig.Until(() => rig.Ears.Calls.Last() == "cancel", stepMs: 0);
        Assert.Equal((Mode.Hidden, false), (rig.Stage.Now.Mode, rig.Conductor.Listening));
    }

    [Fact]
    public async Task The_typing_box_and_a_timer_close_it()
    {
        using var typed = await Answered();
        typed.Keys.Box(); typed.Conductor.Typing(true);
        await typed.Until(() => typed.Ears.Calls.Last() == "cancel", stepMs: 0);

        using var rang = await Answered();
        rang.Conductor.Timers.Add(rang.Time.Now.AddSeconds(2), "Pasta", false, TimeSpan.FromSeconds(2));
        await rang.Until(() => rang.Stage.Said.Any(s => s.Contains("Pasta")), stepMs: 50);
        Assert.Contains("cancel", rang.Ears.Calls.SkipWhile(c => c != "open"));
        rang.Stage.Silent();
        await Pass(rang, 1000);
        Assert.Equal(1, Opened(rang));
    }
}
