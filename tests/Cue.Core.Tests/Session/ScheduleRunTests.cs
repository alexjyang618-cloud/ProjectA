using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Setting what Cue does by itself, and what happens at that time. It is Wednesday, December 23, two in the afternoon.</summary>
public sealed class ScheduleRunTests
{
    private static Rig New(Action<Rig>? before = null, params string[] steps)
    {
        var rig = new Rig(r => { r.Settings = new Settings { Speak = "never" }; before?.Invoke(r); });
        Assert.Null(rig.Conductor.Routines.Save("Focus time", steps.Length > 0 ? steps : ["open my thesis scene", "volume 20"]));
        return rig;
    }

    /// <summary>Lets time pass in steps, so that what is posted meanwhile is done.</summary>
    private static async Task Pass(Rig rig, double seconds, double step = 1)
    {
        for (var s = 0.0; s < seconds; s += step)
        {
            rig.Time.Advance(TimeSpan.FromSeconds(Math.Min(step, seconds - s)));
            await rig.Conductor.SettledAsync();
            // Whether the screen is locked and a call runs is asked on another thread.
            await Task.Delay(2);
            await rig.Conductor.SettledAsync();
        }
    }

    private static void Daily(Rig rig, string what = "Focus time", bool routine = true, Repeat every = Repeat.Daily) =>
        Assert.NotNull(rig.Conductor.Schedules.Add(new(2026, 12, 23, 15, 0, 0), what, true, every: every, routine: routine));

    /// <summary>To the moment in which it is announced.</summary>
    private static async Task Due(Rig rig)
    {
        rig.Time.Advance(new DateTime(2026, 12, 23, 15, 0, 0) - rig.Time.Now + TimeSpan.FromMilliseconds(10));
        await rig.Until(() => rig.Stage.Now.Line.EndsWith(Conductor.CallOffLine, StringComparison.Ordinal), "the line before it", stepMs: 0);
    }

    private static DateTime Next(Rig rig) => rig.Conductor.Schedules.All.Single().At;
    private static string Missed(Rig rig) => rig.Conductor.Timers.Desk.Do(new(TimerOp.Missed, new("", "", true)))!;

    // ---- setting it ----

    [Fact]
    public async Task It_is_confirmed_once_with_the_steps_of_the_routine()
    {
        using var rig = New();
        rig.Stage.Yes.SetResult(true);
        await rig.Ask("Every weekday at nine, run focus time.");
        Assert.Equal(("Every weekday at 9:00 AM I will run focus time. Okay?", "1. open my thesis scene\n2. volume 20"), (rig.Stage.Questions.Single(), rig.Stage.Details.Single()));
        Assert.Equal("It is set, for the first time tomorrow at 9:00 AM. You hear a chime first, and “stop” calls it off.", rig.Stage.Now.Line);
        var item = rig.Conductor.Schedules.All.Single();
        Assert.Equal((new DateTime(2026, 12, 24, 9, 0, 0), "Focus time", Repeat.Weekdays, true, true), (item.At, item.Label, item.Every, item.Runs, item.Routine));
        // Neither a timer nor anything for Claude, and nothing has been done yet.
        Assert.Empty(rig.Conductor.Timers.All);
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Pc.Steps);
        await rig.Ask("run focus time every weekday at 9 AM");
        Assert.Equal("That is set already: every weekday at 9:00 AM I run focus time.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Without_a_yes_nothing_is_set()
    {
        using var rig = New();
        rig.Stage.Yes.SetResult(false);
        await rig.Ask("In twenty minutes, pause the music.");
        Assert.Equal("At 2:20 PM I will pause the music. Okay?", rig.Stage.Questions.Single());
        Assert.Equal("Okay, I did not set it.", rig.Stage.Now.Line);
        Assert.Empty(rig.Conductor.Schedules.All);
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task Seven_is_asked_about_first()
    {
        using var rig = New();
        rig.Stage.Answer.SetResult("in the evening");
        rig.Stage.Yes.SetResult(true);
        await rig.Ask("At seven, open Spotify.");
        Assert.Equal(["Is that 7:00 in the morning or in the evening?", "At 7:00 PM I will open Spotify. Okay?"], rig.Stage.Questions);
        Assert.Equal(new DateTime(2026, 12, 23, 19, 0, 0), Next(rig));
    }

    [Theory]
    [InlineData("shut down the PC tonight at eleven", true, "Shut down the PC")]
    [InlineData("tonight at eleven, lock the PC", false, "")]
    public async Task Power_is_refused_and_a_reminder_offered(string words, bool yes, string reminder)
    {
        // Whatever the owner allows without a question.
        using var rig = New(r => r.Settings = new Settings { Speak = "never", Asks = 0 });
        rig.Stage.Yes.SetResult(yes);
        await rig.Ask(words);
        Assert.Equal($"{Router.NoPower} Shall I remind you at 11:00 PM instead?", rig.Stage.Questions.Single());
        Assert.Empty(rig.Conductor.Schedules.All);
        Assert.Equal(reminder, rig.Conductor.Timers.All.SingleOrDefault()?.Label ?? "");
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task What_needs_Claude_is_refused_and_a_reminder_offered()
    {
        using var rig = New();
        rig.Stage.Yes.SetResult(true);
        await rig.Ask("At five, reply to Sam that I'm leaving.");
        Assert.Equal($"{Router.NoClaude} Shall I remind you at 5:00 PM instead?", rig.Stage.Questions.Single());
        Assert.Equal(("Reply to Sam that I'm leaving", new DateTime(2026, 12, 23, 17, 0, 0), true, false), rig.Conductor.Timers.All.Select(t => (t.Label, t.At, t.Reminder, t.Runs)).Single());
        Assert.Empty(rig.Prompt.Turns);
    }

    // ---- at its time ----

    [Fact]
    public async Task At_its_time_a_chime_a_line_and_then_the_steps()
    {
        using var rig = New();
        Daily(rig);
        await Due(rig);
        Assert.Equal(("3:00 PM, Focus time", 1), (rig.Stage.Now.Heard, rig.Stage.Chimes));
        await Pass(rig, 3);
        Assert.Empty(rig.Scenes.Calls);
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.", stepMs: 50);
        Assert.Equal(["open Thesis"], rig.Scenes.Calls);
        Assert.Equal([new Step.Volume(20)], rig.Pc.Steps);
        Assert.Contains(rig.Stage.Shows, s => s.Heard == "Focus time, 2 of 2: volume 20");
        Assert.Equal((1, new DateTime(2026, 12, 24, 15, 0, 0)), (rig.Stage.Chimes, Next(rig)));
        Assert.Empty(rig.Conductor.Timers.Rings.Lately);
        Assert.Null(rig.Stage.Ring);
    }

    [Fact]
    public async Task A_plain_command_runs_once_and_is_gone()
    {
        using var rig = New();
        Daily(rig, "volume 20", routine: false, every: Repeat.Once);
        await Due(rig);
        await rig.Until(() => rig.Pc.Steps.Any() && !rig.Conductor.Busy, stepMs: 50);
        Assert.Equal([new Step.Volume(20)], rig.Pc.Steps);
        Assert.Empty(rig.Conductor.Schedules.All);
        Assert.Empty(rig.Prompt.Turns);
    }

    [Theory]
    [InlineData("esc")]
    [InlineData("stop")]
    [InlineData("not now")]
    [InlineData("skip it")]
    [InlineData("no")]
    [InlineData("tray")]
    public async Task In_the_few_seconds_it_is_called_off_and_the_next_day_it_runs(string how)
    {
        using var rig = New();
        Daily(rig);
        await Due(rig);
        if (how == "esc") rig.Keys.Esc(); else if (how == "tray") rig.Conductor.Cancel(); else rig.Speak(how);
        await rig.Until(() => rig.Stage.Now.Line == "Okay, not this time.", stepMs: 0);
        await Pass(rig, 400, 5);
        Assert.Empty(rig.Scenes.Calls);
        Assert.Empty(rig.Conductor.Timers.Rings.Missed);
        Assert.Empty(rig.Prompt.Turns);
        rig.Time.Advance(new DateTime(2026, 12, 24, 15, 0, 0) - rig.Time.Now + TimeSpan.FromMilliseconds(10));
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.", stepMs: 50);
        Assert.Single(rig.Scenes.Calls);
    }

    [Theory]
    [InlineData("in twenty minutes", 20, "Okay, in 20 minutes.")]
    [InlineData("later", 10, "Okay, in 10 minutes.")]
    [InlineData("snooze", 10, "Okay, in 10 minutes.")]
    public async Task It_can_be_put_off(string words, int minutes, string line)
    {
        using var rig = New();
        Daily(rig);
        await Due(rig);
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now.Line == line, stepMs: 0);
        Assert.Equal(2, rig.Conductor.Schedules.All.Count);
        await Pass(rig, minutes * 60 - 20, 5);
        Assert.Empty(rig.Scenes.Calls);
        await Pass(rig, 40);
        await rig.Until(() => rig.Scenes.Calls.Count == 1 && !rig.Conductor.Busy, stepMs: 50);
        // The one of every day is still there.
        Assert.Equal(new DateTime(2026, 12, 24, 15, 0, 0), Next(rig));
    }

    [Fact]
    public async Task Okay_begins_it_at_once()
    {
        using var rig = New();
        Daily(rig);
        await Due(rig);
        rig.Speak("okay");
        await rig.Until(() => rig.Scenes.Calls.Count == 1, stepMs: 0);
    }

    [Fact]
    public async Task While_the_owner_talks_it_holds_still_and_their_request_comes_first()
    {
        using var rig = New();
        Daily(rig);
        await Due(rig);
        rig.Ears.Words = "brightness 40";
        rig.Keys.Down();
        await Pass(rig, 20);
        Assert.Empty(rig.Scenes.Calls);
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Contains(new Step.Brightness(40)), stepMs: 0);
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.", stepMs: 50);
        Assert.Equal(2, rig.Stage.Chimes);
        Assert.Equal([new Step.Brightness(40), new Step.Volume(20)], rig.Pc.Steps);
    }

    [Fact]
    public async Task It_waits_for_a_request_that_runs()
    {
        using var rig = New();
        Daily(rig);
        rig.Pc.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Time.Advance(TimeSpan.FromSeconds(3598));
        rig.Speak("volume 50");
        await rig.Until(() => !rig.Pc.Started.IsEmpty, stepMs: 0);
        await Pass(rig, 6);
        Assert.Equal(0, rig.Stage.Chimes);
        rig.Pc.Hold.SetResult();
        rig.Pc.Hold = null;
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.", stepMs: 50);
        Assert.Equal([new Step.Volume(50), new Step.Volume(20)], rig.Pc.Steps);
    }

    [Theory]
    [InlineData("typing", "you or I were busy", true)]
    [InlineData("call", "you were in a call", true)]
    [InlineData("locked", "the screen was locked", false)]
    [InlineData("paused", "Cue was paused", false)]
    public async Task What_is_in_its_way_for_five_minutes_makes_it_missed(string what, string because, bool told)
    {
        using var rig = New();
        var on = true;
        Daily(rig);
        if (what == "typing") rig.Conductor.Typing(true);
        if (what == "call") rig.Conductor.InCall = () => on;
        if (what == "locked") rig.Conductor.Locked = () => on;
        if (what == "paused") rig.Conductor.Paused = true;
        rig.Time.Advance(TimeSpan.FromMinutes(60.001));
        await Pass(rig, 290, 5);
        Assert.Empty(rig.Conductor.Timers.Rings.Missed);
        await Pass(rig, 20, 2);
        Assert.Equal(0, rig.Stage.Chimes);
        Assert.Equal(told ? [("Cue", $"Focus time did not run at 3:00 PM, because {because}.")] : [], rig.Stage.Toasts);
        on = false;
        rig.Conductor.Typing(false);
        rig.Conductor.Paused = false;
        await Pass(rig, 30, 5);
        Assert.Empty(rig.Scenes.Calls);
        await rig.Ask("what did I miss?");
        Assert.Equal($"Focus time did not run at 3:00 PM, because {because}.", rig.Stage.Now.Line);
        Assert.Empty(rig.Conductor.Timers.Rings.Missed);
    }

    [Fact]
    public async Task Unlocked_in_time_it_still_runs()
    {
        using var rig = New();
        var locked = true;
        rig.Conductor.Locked = () => locked;
        Daily(rig);
        rig.Time.Advance(TimeSpan.FromMinutes(60.001));
        await Pass(rig, 120, 5);
        Assert.Equal(0, rig.Stage.Chimes);
        locked = false;
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.", stepMs: 50);
    }

    [Fact]
    public async Task A_screen_that_is_locked_in_the_few_seconds_calls_nothing_off()
    {
        using var rig = New();
        var locked = false;
        rig.Conductor.Locked = () => locked;
        Daily(rig);
        await Due(rig);
        locked = true;
        rig.Conductor.Away();
        await Pass(rig, 60, 5);
        Assert.Empty(rig.Scenes.Calls);
        locked = false;
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.", stepMs: 50);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(20, false)]
    [InlineData(24 * 60 + 2, true)]
    [InlineData(3 * 24 * 60 + 60, false)]
    public async Task After_sleep_only_what_is_a_few_minutes_late_runs(int minutes, bool runs)
    {
        using var rig = New();
        Daily(rig);
        // The PC sleeps: the clock on the wall goes on, and nothing else does.
        rig.Time.Now = new DateTime(2026, 12, 23, 15, 0, 0).AddMinutes(minutes);
        rig.Conductor.Woke();
        await Pass(rig, 25);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 50);
        Assert.Equal(runs ? 1 : 0, rig.Scenes.Calls.Count);
        Assert.Equal(runs ? 0 : 1, rig.Conductor.Timers.Rings.Missed.Count);
        if (!runs) Assert.Contains("because the PC was asleep or Cue was closed.", Missed(rig));
        Assert.Equal(15, Next(rig).Hour);
        Assert.True(Next(rig) > rig.Time.Now);
    }

    [Fact]
    public async Task A_day_that_is_skipped_is_left_out_and_the_one_after_it_not()
    {
        using var rig = New();
        Daily(rig);
        await rig.Ask("skip focus time today");
        Assert.Equal("Okay, I leave Focus time out today. After that it goes on every day at 3:00 PM.", rig.Stage.Now.Line);
        rig.Time.Advance(TimeSpan.FromMinutes(70));
        await Pass(rig, 30, 5);
        Assert.Empty(rig.Scenes.Calls);
        Assert.Empty(rig.Conductor.Timers.Rings.Missed);
        rig.Time.Advance(new DateTime(2026, 12, 24, 15, 0, 1) - rig.Time.Now);
        await rig.Until(() => rig.Scenes.Calls.Count == 1, stepMs: 20);
    }

    // ---- safety ----

    [Fact]
    public async Task A_step_that_asks_is_asked_and_without_an_answer_it_ends()
    {
        using var rig = New(r => r.Safety.Rule = (s, _, _) => s is Step.Volume ? Verdict.Ask(Kinds.Delete, "Really?") : Verdict.Allow, "open my thesis scene", "volume 20", "mute the pc");
        Daily(rig);
        await Due(rig);
        await rig.Until(() => rig.Stage.Questions.Count == 1, stepMs: 50);
        Assert.True(rig.Stage.Now.Alone);
        await Pass(rig, 125, 5);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 0);
        Assert.Contains("Nobody answered", rig.Stage.Now.Line);
        Assert.Empty(rig.Pc.Steps);
        Assert.Equal("Focus time did not run at 3:00 PM, because nobody answered my question.", Missed(rig));
    }

    [Fact]
    public async Task A_yes_to_a_question_goes_on()
    {
        using var rig = New(r => r.Safety.Rule = (s, _, _) => s is Step.Volume ? Verdict.Ask(Kinds.Delete, "Really?") : Verdict.Allow);
        Daily(rig);
        await Due(rig);
        await rig.Until(() => rig.Stage.Questions.Count == 1, stepMs: 50);
        rig.Speak("yes");
        await rig.Until(() => rig.Stage.Now.Line == "Focus time is done.", stepMs: 50);
        Assert.Single(rig.Pc.Steps);
    }

    [Fact]
    public async Task Saved_words_are_no_yes_to_the_rules()
    {
        string seen = "";
        using var rig = New(r => r.Safety.Rule = (s, _, words) => { if (s is Step.Click) seen = words; return Verdict.Allow; }, "click yes in the window");
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        Daily(rig);
        await Due(rig);
        await rig.Until(() => seen.Length > 0, stepMs: 50);
        Assert.Equal("use yes in the window", seen);
    }

    [Theory]
    [InlineData("shutdown")]
    [InlineData("restart")]
    [InlineData("lock")]
    [InlineData("sleep")]
    public async Task Claude_cannot_end_the_session_in_a_scheduled_step(string word)
    {
        using var rig = New(r => r.Settings = new Settings { Speak = "never", Asks = 0 }, "finish my day");
        rig.Brain.Then(new Step.System(word)).Then(new Step.Say("I can't do that."));
        Daily(rig);
        await Due(rig);
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Mode is Mode.Answer or Mode.Error, stepMs: 50);
        Assert.Empty(rig.Pc.Steps);
        Assert.Contains(rig.Prompt.Turns.SelectMany(t => t.Done), f => f.StartsWith("not allowed: I never restart", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_routine_that_got_such_a_step_later_does_not_run()
    {
        using var rig = New();
        Daily(rig);
        Assert.Null(rig.Conductor.Routines.Save("Focus time", ["volume 20", "lock the pc"]));
        rig.Time.Advance(TimeSpan.FromMinutes(60.001));
        await Pass(rig, 10);
        Assert.Equal((0, "Focus time did not run at 3:00 PM, because I never do that to the PC at a set time."), (rig.Pc.Steps.Count(), Missed(rig)));
    }

    [Fact]
    public async Task A_plain_command_that_is_none_any_more_is_not_for_Claude()
    {
        using var rig = New();
        Daily(rig, "close Microsoft Teams", routine: false);
        await Due(rig);
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Mode is Mode.Answer or Mode.Error, stepMs: 50);
        Assert.Equal("There was nothing to do for “close Microsoft Teams”.", rig.Stage.Now.Line);
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task Not_now_stops_one_that_has_begun()
    {
        using var rig = New(null, "volume 20", "mute the pc");
        rig.Pc.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Daily(rig);
        await Due(rig);
        await rig.Until(() => !rig.Pc.Started.IsEmpty, stepMs: 50);
        rig.Speak("not now");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line == "Stopped.", stepMs: 0);
        Assert.Empty(rig.Prompt.Turns);
    }

    // ---- the list, and the routines ----

    [Fact]
    public async Task The_list_and_cancelling_by_voice()
    {
        using var rig = New();
        await rig.Ask("what is scheduled?");
        Assert.Equal("Nothing is scheduled. Say, for example: every weekday at nine, run focus time.", rig.Stage.Now.Line);
        Daily(rig);
        Daily(rig, "mute the PC", routine: false, every: Repeat.Once);
        await rig.Ask("what is scheduled");
        Assert.Equal("2 things are scheduled: Focus time, every day at 3:00 PM. Mute the PC, at 3:00 PM.", rig.Stage.Now.Line);
        await rig.Ask("stop running focus time every day");
        Assert.Equal("Okay, Focus time does not run every day at 3:00 PM any more.", rig.Stage.Now.Line);
        await rig.Ask("cancel the scheduled mute");
        Assert.Equal("Okay, I do not do that at 3:00 PM any more: mute the PC.", rig.Stage.Now.Line);
        Assert.Empty(rig.Conductor.Schedules.All);
    }

    [Fact]
    public async Task Deleting_a_routine_takes_its_times_along_and_renaming_keeps_them()
    {
        using var rig = New();
        rig.Stage.Yes.SetResult(true);
        Daily(rig);
        Daily(rig, "mute the PC", routine: false);
        await rig.Ask("rename focus time to deep focus");
        Assert.Contains(rig.Conductor.Schedules.All, t => t.Label == "deep focus" || t.Label == "Deep focus");
        await rig.Ask("delete the routine deep focus");
        Assert.Equal("Delete the routine Deep focus? It does not run every day at 3:00 PM any more then.", rig.Stage.Questions.Single());
        Assert.Equal("mute the PC", rig.Conductor.Schedules.All.Single().Label);
    }

    [Fact]
    public async Task What_was_missed_survives_a_restart()
    {
        using var rig = New();
        Daily(rig);
        rig.Conductor.Locked = () => true;
        rig.Time.Advance(TimeSpan.FromMinutes(60.001));
        await Pass(rig, 310, 5);
        Assert.Single(rig.Conductor.Timers.Rings.Missed);
        using var again = new Timers(rig.Folders, rig.Time, rig.Time);
        Assert.Equal("Focus time did not run at 3:00 PM, because the screen was locked.", again.Desk.Do(new(TimerOp.Missed, new("", "", true))));
    }

    [Fact]
    public async Task What_rang_and_what_did_not_run_are_told_apart()
    {
        using var rig = New();
        rig.Conductor.Timers.Rings.Add(new TimerItem(1, rig.Time.Now, "Pasta", false, null), false);
        rig.Conductor.Timers.Rings.Missing(new TimerItem(2, rig.Time.Now, "mute the PC", true, null) { Runs = true }, WhyNot.Call);
        Assert.Equal("One rang. Pasta, at 2:00 PM. “mute the PC” was not done at 2:00 PM, because you were in a call.", Missed(rig));
        await rig.Conductor.SettledAsync();
    }

    [Fact]
    public async Task Timers_and_schedules_do_not_get_in_each_others_way()
    {
        using var rig = New();
        Daily(rig);
        rig.Conductor.Timers.Add(default, "Pasta", false, TimeSpan.FromHours(3), after: TimeSpan.FromHours(3));
        await rig.Ask("cancel all timers");
        Assert.Empty(rig.Conductor.Timers.All);
        Assert.Single(rig.Conductor.Schedules.All);
        await rig.Ask("cancel all schedules");
        Assert.Empty(rig.Conductor.Schedules.All);
    }
}
