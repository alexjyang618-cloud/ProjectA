using Cue.Core.Session;
using Xunit.Abstractions;

namespace Cue.Core.Tests.Session;

/// <summary>A request is begun in the pause that may be its end. Nobody may notice before the words are certain, and nobody at all when they were not the last ones.</summary>
public class HeadStartTests(ITestOutputHelper output)
{
    private static readonly Step Save = new Step.Click(1, "Save");
    private const string Words = "Save this file.";

    /// <summary>Everything that the owner could see, hear or feel.</summary>
    private static (int, int, int, int, int, int, int, int, bool) Noticed(Rig r) =>
        (r.Stage.Shows.Count, r.Stage.Toasts.Count, r.Stage.Said.Count, r.Stage.Questions.Count, r.Pc.Started.Count, r.Pc.Stays.Count, r.Pc.Moves.Count, r.Scenes.Calls.Count, r.Keys.Acting);

    private static void Tap(Rig rig) { rig.Keys.Down(); rig.Keys.Tap(); }

    /// <summary>The owner pauses after these words, and Claude has been asked.</summary>
    private static async Task Pause(Rig rig, string words = Words, bool tap = true, int turns = 1)
    {
        if (tap) Tap(rig); else rig.Keys.Down();
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle(words);
        await rig.Until(() => rig.Prompt.Turns.Count == turns, "the head start", stepMs: 1);
        await Rig.Calm();
    }

    private static async Task Ended(Rig rig, string request = Words) =>
        await rig.Until(() => !rig.Conductor.Busy && rig.Conductor.Recent.All.LastOrDefault()?.Request == request, "the request to end");

    // ---- these were the last words ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Claude_is_asked_in_the_pause_and_nothing_happens_before_the_end(bool tap)
    {
        using var rig = new Rig();
        rig.Settings = rig.Settings with { Speak = "always" };
        rig.Brain.Then(Save, new Step.Say("Saved."), new Step.Done());
        if (tap) Tap(rig); else rig.Keys.Down();
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle(Words);
        var before = Noticed(rig);
        await rig.Until(() => rig.Brain.Begun.Count == 1 && rig.Brain.Pictures.Count == 1, "Claude to be asked", 1);
        await Rig.Calm();
        rig.Time.Advance(TimeSpan.FromMilliseconds(600));
        await Rig.Calm();
        Assert.Equal(before, Noticed(rig));
        Assert.False(rig.Conductor.Busy);
        Assert.Empty(rig.Conductor.Recent.All);

        if (tap) rig.Ears.Finish(Words); else { rig.Ears.Words = Words; rig.Keys.Up(); }
        await Ended(rig);
        Assert.Equal([Save], rig.Pc.Steps);
        Assert.Equal(["Saved."], rig.Stage.Said);
        Assert.Single(rig.Prompt.Turns);
        Assert.Single(rig.Brain.Begun);
        Assert.Single(rig.Conductor.Recent.All);
        Assert.Equal(100, rig.Pc.Stays.First());
        Assert.False(rig.Keys.Acting);
    }

    /// <summary>Everything that is shown, said and done is the same with a head start as without one.</summary>
    [Fact]
    public async Task A_head_start_can_not_be_told_from_an_ordinary_request()
    {
        async Task<string> Play(bool on)
        {
            using var rig = new Rig();
            rig.Settings = rig.Settings with { HeadStart = on, Speak = "always" };
            rig.Brain.Then(new Step.Note("Saving"), Save, new Step.Look()).Then(new Step.Say("Saved."), new Step.Done());
            Tap(rig);
            await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
            rig.Ears.Settle(Words);
            if (on) await rig.Until(() => rig.Prompt.Turns.Count == 1, "the head start", 1); else { await Rig.Calm(); Assert.Empty(rig.Prompt.Turns); }
            var from = rig.Stage.Shows.Count;
            rig.Ears.Finish(Words);
            await Ended(rig);
            var turns = string.Join(" / ", rig.Prompt.Turns.Select(t => $"{t.Request} [{string.Join(", ", t.Done)}]"));
            var shows = string.Join(" > ", rig.Stage.Shows.Skip(from).Select(s => $"{s.Mode}:{s.Heard}:{s.Line}").Distinct());
            return $"{turns} | {shows} | {string.Join(", ", rig.Pc.Steps)} | {string.Join(", ", rig.Stage.Said)} | {string.Join(", ", rig.Pc.Stays)} | {rig.Conductor.Recent.All.Single().Outcome}";
        }
        Assert.Equal(await Play(false), await Play(true));
    }

    [Fact]
    public async Task The_next_request_after_an_adopted_one_is_an_ordinary_one()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Done()).Then(new Step.Click(3, "Cancel"), new Step.Done());
        await Pause(rig);
        rig.Ears.Finish(Words);
        await Ended(rig);
        await rig.Ask("close that box there");
        Assert.Equal([Save, new Step.Click(3, "Cancel")], rig.Pc.Steps);
        Assert.Equal(2, rig.Conductor.Recent.All.Count);
    }

    [Fact]
    public async Task The_key_that_is_down_again_keeps_the_first_step_waiting()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Done());
        rig.Ears.Slow = new();
        await Pause(rig, tap: false);
        rig.Keys.Up();
        rig.Keys.Down();
        rig.Ears.Slow.SetResult(Words);
        await rig.Until(() => rig.Conductor.Busy, "the request", 1);
        await Rig.Calm();
        Assert.Empty(rig.Pc.Started);
    }

    /// <summary>The words of a pause can be a plain command. It is done once, and only when they are certain.</summary>
    [Fact]
    public async Task A_plain_command_is_done_once_and_only_at_the_end()
    {
        using var rig = new Rig();
        Tap(rig);
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle("Volume 30.");
        var before = Noticed(rig);
        await Rig.Calm();
        rig.Time.Advance(TimeSpan.FromMilliseconds(600));
        await Rig.Calm();
        Assert.Equal(before, Noticed(rig));
        rig.Ears.Finish("Volume 30.");
        await Ended(rig, "Volume 30.");
        Assert.Equal([new Step.Volume(30)], rig.Pc.Steps);
        Assert.Empty(rig.Brain.Begun);
    }

    [Fact]
    public async Task A_name_that_was_misheard_is_asked_about_at_the_end_only()
    {
        using var rig = new Rig();
        Tap(rig);
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle("Open spotifly.");
        await Rig.Calm();
        rig.Time.Advance(TimeSpan.FromMilliseconds(600));
        await Rig.Calm();
        Assert.Empty(rig.Stage.Questions);
        Assert.Empty(rig.Prompt.Turns);
        rig.Ears.Finish("Open spotifly.");
        await rig.Until(() => rig.Stage.Questions.Count + rig.Pc.Steps.Count > 0, "the question");
    }

    /// <summary>"More" after "scroll down" goes on scrolling. A head start that was dropped must not come between them.</summary>
    [Fact]
    public async Task More_still_means_the_scrolling_before_a_dropped_head_start()
    {
        using var rig = new Rig();
        await rig.Ask("scroll down");
        rig.Brain.Then(Save, new Step.Done());
        await Pause(rig);
        rig.Keys.Esc();
        await rig.Ask("more");
        Assert.Equal(2, rig.Pc.Steps.Count(s => s is Step.Scroll));
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task Trouble_with_Claude_is_told_at_the_end_and_not_before()
    {
        using var rig = new Rig();
        rig.Brain.Then(new BrainException(BrainState.SignedOut, "Sign in to Claude first."));
        await Pause(rig);
        var before = Noticed(rig);
        rig.Time.Advance(TimeSpan.FromMilliseconds(600));
        await Rig.Calm();
        Assert.Equal(before, Noticed(rig));
        rig.Ears.Finish(Words);
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Error or Mode.Answer, Line.Length: > 0 } && !rig.Conductor.Busy, "the sentence");
        Assert.Contains("Sign in", rig.Stage.Now.Line);
    }

    // ---- they were not ----

    private static async Task Nothing(Rig rig)
    {
        await rig.Until(() => rig.Brain.Disposed == rig.Brain.Begun.Count, "the conversation to be given back", 1);
        await Rig.Calm();
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Stage.Said);
        Assert.Empty(rig.Stage.Questions);
        Assert.Empty(rig.Pc.Stays);
        Assert.Empty(rig.Conductor.Recent.All);
        Assert.False(rig.Conductor.Busy);
    }

    [Fact]
    public async Task Talking_on_drops_it_and_the_whole_sentence_is_asked()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Done()).Then(new Step.Click(3, "Cancel"), new Step.Done());
        await Pause(rig);
        rig.Ears.Hear("save this file and then");
        await Nothing(rig);
        const string all = "Save this file and then cancel.";
        rig.Ears.Finish(all);
        await Ended(rig, all);
        Assert.Equal([new Step.Click(3, "Cancel")], rig.Pc.Steps);
        Assert.Equal([Words, all], rig.Prompt.Turns.Select(t => t.Request));
        Assert.Single(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task At_most_two_are_begun_in_one_take()
    {
        using var rig = new Rig();
        rig.Brain.Always = _ => [Save, new Step.Done()];
        await Pause(rig);
        rig.Ears.Settle("Save this file and that one.");
        await rig.Until(() => rig.Prompt.Turns.Count == 2, "the second", 1);
        rig.Ears.Settle("Save this file and that one and all others.");
        await Rig.Calm();
        Assert.Equal(2, rig.Prompt.Turns.Count);
        rig.Ears.Finish("Save this file and that one and all others.");
        await Ended(rig, "Save this file and that one and all others.");
        Assert.Equal([Save], rig.Pc.Steps);
    }

    [Fact]
    public async Task The_stronger_model_is_thrown_away_once_at_most()
    {
        using var rig = new Rig();
        rig.Policy.First = _ => Tier.Smart;
        rig.Brain.Always = _ => [Save, new Step.Done()];
        await Pause(rig);
        rig.Ears.Settle("Save this file and that one.");
        await Rig.Calm();
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task The_deepest_thinking_is_not_asked_ahead()
    {
        using var rig = new Rig();
        rig.Policy.First = _ => Tier.Deep;
        rig.Brain.Then(Save, new Step.Done());
        Tap(rig);
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle(Words);
        await Rig.Calm();
        Assert.Empty(rig.Prompt.Turns);
        rig.Ears.Finish(Words);
        await Ended(rig);
        Assert.Equal([Save], rig.Pc.Steps);
    }

    [Theory]
    [InlineData("esc")]
    [InlineData("tap")]
    [InlineData("box")]
    [InlineData("mic")]
    public async Task Whatever_ends_the_take_drops_it(string how)
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Done());
        await Pause(rig);
        switch (how)
        {
            case "esc": rig.Keys.Esc(); break;
            case "tap": rig.Keys.Down(); rig.Keys.Tap(); break;
            case "box": rig.Keys.Box(); break;
            default: rig.Ears.Break("The microphone is gone."); break;
        }
        await Nothing(rig);
        rig.Ears.Finish(Words);
        await Nothing(rig);
    }

    [Fact]
    public async Task Closing_Cue_drops_it()
    {
        var rig = new Rig();
        rig.Brain.Then(Save, Task.Delay(Timeout.Infinite), new Step.Done());
        await Pause(rig);
        rig.Dispose();
        Assert.True(SpinWait.SpinUntil(() => rig.Brain.Disposed == 1, Speed.Enough));
        Assert.Empty(rig.Pc.Steps);
    }

    [Theory]
    [InlineData("Stop.")]
    [InlineData("Never mind.")]
    [InlineData("Thanks.")]
    [InlineData("Okay.")]
    [InlineData("Keep going.")]
    [InlineData("...")]
    [InlineData("")]
    public async Task Words_that_are_no_new_request_begin_nothing(string words)
    {
        using var rig = new Rig();
        Tap(rig);
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle(words);
        await Rig.Calm();
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Brain.Begun);
    }

    /// <summary>They steer what is read, answer what rings, or take back what was just set. No request ever comes of them, so Claude would be paid for nothing.</summary>
    [Theory]
    [InlineData("reading", "Skip.")]
    [InlineData("reading", "Go back.")]
    [InlineData("reading", "Faster.")]
    [InlineData("reading", "What was that?")]
    [InlineData("ringing", "Snooze.")]
    [InlineData("ringing", "Five more minutes.")]
    [InlineData("ringing", "Turn it off.")]
    [InlineData("timer", "Cancel that.")]
    [InlineData("timer", "Take that back.")]
    public async Task Words_for_what_is_read_what_rings_or_what_was_just_set_begin_nothing(string beside, string words)
    {
        const string text = "Alpha one is the first sentence here. Alpha two is the second sentence here.\nBeta one is the first sentence here. Beta two is the second sentence here.";
        using var rig = new Rig(r => { if (beside == "reading") r.Pc.Screen = Screens.Editor() with { Text = text, OwnText = text.Length }; });
        if (beside == "reading")
        {
            await rig.Ask("read this to me");
            await rig.Until(() => rig.Stage.Readings.Count == 1, "the voice");
            rig.Stage.Sound(true);
            rig.Stage.Readings.Last().Began(0);
            await rig.Conductor.SettledAsync();
        }
        else if (beside == "ringing")
        {
            rig.Conductor.Timers.Add(default, "Pasta", false, TimeSpan.FromMinutes(10), after: TimeSpan.FromMinutes(10));
            rig.Time.Advance(TimeSpan.FromMinutes(10.001));
            await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        }
        else await rig.Ask("set a timer for 10 minutes");
        var looks = rig.Pc.Looks;
        Tap(rig);
        await rig.Until(() => rig.Pc.Looks > looks, stepMs: 0);
        rig.Ears.Settle(words);
        await Rig.Calm();
        Assert.Empty(rig.Brain.Begun);
        rig.Ears.Finish(words);
        await rig.Until(() => !rig.Conductor.Listening && !rig.Conductor.Busy, "the end", 1);
        await Rig.Calm();
        Assert.Empty(rig.Brain.Begun);
        if (beside == "timer") Assert.Empty(rig.Conductor.Timers.All);
        if (beside == "ringing") Assert.Null(rig.Stage.Ring);
    }

    [Fact]
    public async Task The_name_of_a_routine_begins_nothing()
    {
        using var rig = new Rig();
        Assert.Null(rig.Conductor.Routines.Save("Focus time", ["volume 20", "mute"]));
        Tap(rig);
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle("Focus time.");
        await Rig.Calm();
        Assert.Empty(rig.Prompt.Turns);
        rig.Ears.Finish("Focus time.");
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.");
        Assert.Equal(2, rig.Pc.Steps.Count);
    }

    /// <summary>"Speak answers" was changed in the pause: the run was begun for the other choice.</summary>
    [Fact]
    public async Task Another_choice_of_the_voice_means_that_it_is_begun_anew()
    {
        using var rig = new Rig();
        rig.Settings = rig.Settings with { Speak = "never" };
        rig.Brain.Always = _ => [new Step.Say("Saved."), new Step.Done()];
        await Pause(rig);
        rig.Settings = rig.Settings with { Speak = "always" };
        rig.Ears.Finish(Words);
        await Ended(rig);
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Equal(["Saved."], rig.Stage.Said);
    }

    /// <summary>"This" is what lies under the pointer, and nothing else on the screen tells that it has moved.</summary>
    [Theory]
    [InlineData("What is this?", 2)]
    [InlineData("Write a letter to Sam.", 1)]
    public async Task A_pointer_that_moved_counts_only_when_it_was_meant(string words, int turns)
    {
        using var rig = new Rig();
        var screen = rig.Pc.Screen;
        rig.Pc.Screen = screen with { Pointer = new Pointed(20, 5, 1, "button", "Save") };
        rig.Brain.Always = _ => [new Step.Done()];
        await Pause(rig, words);
        rig.Pc.Screen = screen with { Pointer = new Pointed(20, 45, 3, "button", "Cancel") };
        var looks = rig.Pc.Looks;
        await rig.Until(() => rig.Pc.Looks > looks, "the next read of the screen", 20);
        await Rig.Calm();
        rig.Ears.Finish(words);
        await Ended(rig, words);
        Assert.Equal(turns, rig.Prompt.Turns.Count);
    }

    /// <summary>The words of the pause were a request, and what came in the end is none.</summary>
    [Theory]
    [InlineData("Stop.")]
    [InlineData("Yes.")]
    [InlineData("")]
    public async Task Other_words_at_the_end_drop_it(string words)
    {
        using var rig = new Rig();
        rig.Brain.Always = _ => [new Step.Done()];
        await Pause(rig);
        rig.Brain.Always = _ => [new Step.Done()];
        rig.Ears.Finish(words);
        await rig.Until(() => rig.Brain.Disposed == rig.Brain.Begun.Count && !rig.Conductor.Busy, "the end", 1);
        await Rig.Calm();
        Assert.Empty(rig.Pc.Steps);
        Assert.DoesNotContain(rig.Conductor.Recent.All, r => r.Request == Words);
    }

    [Fact]
    public async Task One_other_letter_at_the_end_is_another_request()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Done()).Then(new Step.Click(3, "Cancel"), new Step.Done());
        await Pause(rig);
        rig.Ears.Finish("Save this files.");
        await Ended(rig, "Save this files.");
        Assert.Equal([new Step.Click(3, "Cancel")], rig.Pc.Steps);
        Assert.Equal(2, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task A_screen_that_changed_means_that_it_is_asked_again()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new Step.Done()).Then(new Step.Click(2, "Other"), new Step.Done());
        await Pause(rig);
        rig.Pc.Screen = Screens.Of("Word", "winword.exe", 200, "Letter", ("button", "One"), ("button", "Other"));
        var looks = rig.Pc.Looks;
        await rig.Until(() => rig.Pc.Looks > looks, "the next read of the screen", 20);
        await Rig.Calm();
        rig.Ears.Finish(Words);
        await Ended(rig);
        Assert.Equal([new Step.Click(2, "Other")], rig.Pc.Steps);
        Assert.Equal(["Notepad", "Word"], rig.Prompt.Turns.Select(t => t.Screen.App));
        Assert.Single(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task The_screen_is_still_read_after_one_was_dropped()
    {
        using var rig = new Rig();
        rig.Brain.Always = _ => [new Step.Done()];
        await Pause(rig);
        rig.Ears.Hear("save this file and");
        await Nothing(rig);
        var looks = rig.Pc.Looks;
        await rig.Until(() => rig.Pc.Looks >= looks + 2, "two more reads", 20);
        rig.Pc.Screen = Screens.Of("Word", "winword.exe", 200, "Letter", ("button", "One"));
        looks = rig.Pc.Looks;
        await rig.Until(() => rig.Pc.Looks > looks, "the read of the new window", 20);
        await Rig.Calm();
        rig.Ears.Finish("Save this file and close it for me.");
        await rig.Until(() => rig.Prompt.Turns.Count >= 2, "the request");
        Assert.Equal("Word", rig.Prompt.Turns[1].Screen.App);
    }

    [Fact]
    public async Task One_that_got_old_is_dropped()
    {
        using var rig = new Rig();
        rig.Brain.Always = _ => [Save, new Step.Done()];
        await Pause(rig, tap: false);
        rig.Time.Advance(Conductor.AheadFor);
        await Nothing(rig);
        rig.Ears.Words = Words;
        rig.Keys.Up();
        await Ended(rig);
        Assert.Equal([Save], rig.Pc.Steps);
        Assert.Equal(2, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Nothing_is_begun_beside_a_request_or_an_open_question()
    {
        using var rig = new Rig();
        var wait = new TaskCompletionSource();
        rig.Brain.Then(wait.Task, Save, new Step.Done());
        rig.Speak("sort these files for me");
        await rig.Until(() => rig.Prompt.Turns.Count == 1, "the request");
        Tap(rig);
        rig.Ears.Settle(Words);
        await Rig.Calm();
        Assert.Single(rig.Prompt.Turns);
        rig.Keys.Esc();
        wait.SetResult();
        await rig.Until(() => !rig.Conductor.Busy, "the end");

        rig.Brain.Then(new Step.Ask("Which one?"), new Step.Done());
        rig.Speak("open that file of mine");
        await rig.Until(() => rig.Stage.Questions.Count == 1, "the question");
        var turns = rig.Prompt.Turns.Count;
        Tap(rig);
        rig.Ears.Settle(Words);
        await Rig.Calm();
        Assert.Equal(turns, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task A_dictation_begins_nothing()
    {
        using var rig = new Rig();
        rig.Keys.DownToDictate();
        rig.Ears.Settle(Words);
        await Rig.Calm();
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task Switched_off_nothing_is_begun()
    {
        using var rig = new Rig();
        rig.Settings = rig.Settings with { HeadStart = false };
        rig.Brain.Then(Save, new Step.Done());
        Tap(rig);
        await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
        rig.Ears.Settle(Words);
        await Rig.Calm();
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Brain.Begun);
        rig.Ears.Finish(Words);
        await Ended(rig);
        Assert.Equal([Save], rig.Pc.Steps);
    }

    // ---- what it is for ----

    /// <summary>
    /// Claude needs 600 ms for its first line. The words of the pause are known 250 ms after the last one. Tapped, the take ends after 900 ms of
    /// silence. Held, the key comes up 300 ms after the words were known.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_first_step_comes_sooner(bool tap)
    {
        async Task<double> From(bool on)
        {
            using var rig = new Rig();
            rig.Settings = rig.Settings with { HeadStart = on };
            rig.Brain.Then(_ => [Task.Delay(TimeSpan.FromMilliseconds(600), rig.Time), Save, new Step.Done()]);
            var first = DateTime.MinValue;
            rig.Pc.OnStep = (_, _) => { first = rig.Time.Now; return StepResult.Did("done"); };
            if (tap) Tap(rig); else rig.Keys.Down();
            await rig.Until(() => rig.Pc.Looks > 0, stepMs: 0);
            rig.Ears.Settle(Words);
            if (on) await rig.Until(() => rig.Brain.Pictures.Count == 1, "Claude to be asked", 0);
            await Rig.Calm();
            for (var ms = 0; ms < (tap ? 650 : 300); ms += 10) { rig.Time.Advance(TimeSpan.FromMilliseconds(10)); await Task.Yield(); }
            await Rig.Calm();
            var end = rig.Time.Now;
            if (tap) rig.Ears.Finish(Words); else { rig.Ears.Words = Words; rig.Keys.Up(); }
            // The clock stands still while the threads do their work, so only what Claude needs is counted.
            await rig.Until(() => rig.Brain.Pictures.Count == 1, "Claude to be asked", 0);
            await Rig.Calm();
            while (rig.Pc.Steps.Count == 0) { rig.Time.Advance(TimeSpan.FromMilliseconds(5)); await Task.Delay(5); Assert.True((rig.Time.Now - end).TotalSeconds < 10); }
            return (first - end).TotalMilliseconds;
        }
        var (without, with) = (await From(false), await From(true));
        output.WriteLine($"{(tap ? "tapped" : "held")}: from the end of the take to the first step {without:0} ms without a head start, {with:0} ms with it");
        Assert.InRange(without, 590, 700);
        Assert.InRange(with, 0, tap ? 30 : 400);
    }
}
