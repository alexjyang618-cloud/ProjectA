using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>It rings until somebody hears it, and what nobody heard can be asked for.</summary>
public sealed class RingTests
{
    private static async Task<Rig> Ringing(string label = "Pasta", Action<Rig>? before = null)
    {
        var rig = new Rig(before);
        rig.Conductor.Timers.Add(default, label, false, TimeSpan.FromMinutes(10), after: TimeSpan.FromMinutes(10));
        rig.Time.Advance(TimeSpan.FromMinutes(10.001));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        return rig;
    }

    /// <summary>Lets time pass in steps, so that what is posted meanwhile is done.</summary>
    private static async Task Pass(Rig rig, double seconds)
    {
        for (var s = 0.0; s < seconds; s += 5) { rig.Time.Advance(TimeSpan.FromSeconds(Math.Min(5, seconds - s))); await rig.Conductor.SettledAsync(); }
    }

    [Fact]
    public async Task It_sounds_every_ten_seconds_then_every_minute_and_then_only_stands_there()
    {
        using var rig = await Ringing();
        rig.Stage.Silent();
        Assert.Equal((new RingCard("Timer", "Pasta"), 1), (rig.Stage.Ring, rig.Stage.Chimes));
        await Pass(rig, 55);
        Assert.Equal(6, rig.Stage.Chimes);
        await Pass(rig, 540);
        Assert.InRange(rig.Stage.Chimes, 14, 17);
        Assert.False(rig.Stage.Ring!.Quiet);
        await Pass(rig, 70);
        var all = rig.Stage.Chimes;
        Assert.Equal(new RingCard("Timer", "Pasta. It rang at 2:10 PM.", true), rig.Stage.Ring);
        await Pass(rig, 3600);
        Assert.Equal(all, rig.Stage.Chimes);
        Assert.NotNull(rig.Stage.Ring);
        // The voice has a thread of its own, and the clock of this test does not wait for it.
        await rig.Until(() => !rig.Stage.Said.IsEmpty, "the spoken line", stepMs: 0);
        Assert.Equal(["Timer: Pasta"], rig.Stage.Said);
        Assert.Single(rig.Stage.Toasts);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("okay")]
    [InlineData("thanks")]
    [InlineData("stop the timer")]
    [InlineData("turn off the alarm")]
    [InlineData("esc")]
    [InlineData("click")]
    public async Task It_ends_when_somebody_answers(string how)
    {
        using var rig = await Ringing();
        rig.Conductor.Timers.Add(default, "Eggs", false, TimeSpan.FromHours(1), after: TimeSpan.FromHours(1));
        if (how == "esc") rig.Keys.Esc(); else if (how == "click") rig.Conductor.AnswerRing(false); else rig.Speak(how);
        await rig.Until(() => rig.Stage.Ring is null, stepMs: 0);
        var chimes = rig.Stage.Chimes;
        await Pass(rig, 120);
        Assert.Equal(chimes, rig.Stage.Chimes);
        Assert.Empty(rig.Conductor.Timers.Rings.Missed);
        // The one that still runs is not what was meant, and Claude was not asked.
        Assert.Equal("Eggs", rig.Conductor.Timers.All.Single().Label);
        Assert.Empty(rig.Prompt.Turns);
        Assert.False(rig.Conductor.Busy);
    }

    [Theory]
    [InlineData("snooze", 5)]
    [InlineData("five more minutes", 5)]
    [InlineData("snooze for ten", 10)]
    [InlineData("click", 5)]
    public async Task Snooze_brings_it_back(string how, int minutes)
    {
        using var rig = await Ringing();
        if (how == "click") rig.Conductor.AnswerRing(true); else rig.Speak(how);
        await rig.Until(() => rig.Stage.Ring is null && rig.Conductor.Timers.All.Count == 1, stepMs: 0);
        var item = rig.Conductor.Timers.All.Single();
        Assert.Equal(("Pasta", TimeSpan.FromMinutes(10)), (item.Label, item.Length));
        Assert.Equal(minutes, rig.Conductor.Timers.LeftOf(item).TotalMinutes, 1);
        if (how != "click") Assert.Equal($"Okay, again in {minutes} minutes.", rig.Stage.Now.Line);
        rig.Time.Advance(TimeSpan.FromMinutes(minutes + 0.01));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task After_it_was_answered_five_more_minutes_still_means_it()
    {
        using var rig = await Ringing();
        rig.Speak("okay");
        await rig.Until(() => rig.Stage.Ring is null, stepMs: 0);
        await Pass(rig, 60);
        await rig.Ask("five more minutes");
        Assert.Equal("Okay, again in 5 minutes.", rig.Stage.Now.Line);
        Assert.Equal("Pasta", rig.Conductor.Timers.All.Single().Label);
        // Only once: now it is about the timer that runs.
        await rig.Ask("another five minutes");
        Assert.Matches("^The timer for Pasta has (10|9) minutes.* left now.$", rig.Stage.Now.Line);
        Assert.Single(rig.Conductor.Timers.All);
    }

    [Fact]
    public async Task A_locked_screen_and_sleep_are_no_answer()
    {
        using var rig = await Ringing();
        rig.Conductor.Cancel();
        await rig.Conductor.SettledAsync();
        Assert.NotNull(rig.Stage.Ring);
        Assert.True(rig.Conductor.Timers.Rings.Loud);
    }

    [Fact]
    public async Task It_does_not_sound_into_the_owners_words_or_a_call()
    {
        var call = false;
        using var rig = new Rig();
        rig.Conductor.InCall = () => Volatile.Read(ref call);
        rig.Conductor.Timers.Add(default, "Pasta", false, null, after: TimeSpan.FromSeconds(10));
        rig.Keys.Down();
        rig.Time.Advance(TimeSpan.FromSeconds(11));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        await Pass(rig, 20);
        Assert.Equal(0, rig.Stage.Chimes);
        Assert.Empty(rig.Stage.Said);
        rig.Ears.Words = ""; rig.Keys.Up();
        await rig.Until(() => !rig.Conductor.Listening, stepMs: 0);
        // It was put off by a few seconds only.
        await Pass(rig, 10);
        Assert.InRange(rig.Stage.Chimes, 1, 2);
        Volatile.Write(ref call, true);
        var before = rig.Stage.Chimes;
        await Pass(rig, 120);
        Assert.Equal(before, rig.Stage.Chimes);
        Volatile.Write(ref call, false);
        await Pass(rig, 65);
        Assert.True(rig.Stage.Chimes > before);
    }

    [Fact]
    public async Task An_okay_to_a_ringing_timer_is_no_yes_to_a_question()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Ask("Send it to Sam or to Mia?"), new Step.Done());
        rig.Conductor.Timers.Add(default, "Pasta", false, null, after: TimeSpan.FromMinutes(1));
        rig.Speak("write to them that I am late");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Time.Advance(TimeSpan.FromMinutes(1.1));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        rig.Speak("okay");
        await rig.Until(() => rig.Stage.Ring is null, stepMs: 0);
        Assert.True(rig.Conductor.Busy);
        Assert.Equal(Mode.Asking, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task Stop_ends_the_ringing_and_what_runs()
    {
        using var rig = new Rig();
        rig.Brain.Then(new TaskCompletionSource().Task, new Step.Done());
        rig.Conductor.Timers.Add(default, "Pasta", false, null, after: TimeSpan.FromSeconds(1));
        rig.Speak("find the tax file and tidy it up for me");
        await rig.Until(() => rig.Conductor.Busy, stepMs: 0);
        rig.Time.Advance(TimeSpan.FromSeconds(1.1));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        rig.Speak("okay");
        await rig.Until(() => rig.Stage.Ring is null, stepMs: 0);
        Assert.True(rig.Conductor.Busy);
        rig.Conductor.Timers.Add(default, "Eggs", false, null, after: TimeSpan.FromSeconds(1));
        rig.Time.Advance(TimeSpan.FromSeconds(1.1));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
        rig.Speak("stop");
        await rig.Until(() => rig.Stage.Ring is null && !rig.Conductor.Busy, stepMs: 0);
    }

    [Fact]
    public async Task Two_at_once_are_said_and_shown_together()
    {
        using var rig = new Rig();
        rig.Conductor.Timers.Add(default, "Pasta", false, null, after: TimeSpan.FromMinutes(1));
        rig.Conductor.Timers.Add(default, "", false, TimeSpan.FromMinutes(1), after: TimeSpan.FromMinutes(1));
        rig.Time.Advance(TimeSpan.FromMinutes(1.1));
        await rig.Until(() => rig.Stage.Said.Contains("Timer: Pasta. Your timer for 1 minute is done."), stepMs: 0);
        await rig.Until(() => rig.Stage.Ring is { Title: "Timers", Text: "Pasta, at 2:01 PM\n1 minute timer, at 2:01 PM" }, stepMs: 0);
        rig.Speak("stop the pasta timer");
        await rig.Until(() => rig.Stage.Ring is { Text: "Your timer for 1 minute is done." }, stepMs: 0);
        rig.Speak("stop");
        await rig.Until(() => rig.Stage.Ring is null, stepMs: 0);
    }

    [Fact]
    public async Task What_did_i_miss_names_what_nobody_answered_also_after_a_restart()
    {
        using var rig = await Ringing();
        await Pass(rig, 700);
        // Esc in some other app, long after the last sound: it goes, and it is still something the owner missed.
        rig.Keys.Esc();
        await rig.Until(() => rig.Stage.Ring is null, stepMs: 0);
        using (var again = new Timers(rig.Folders, rig.Time, rig.Time)) Assert.Equal("Pasta", again.Rings.Missed.Single().Item.Label);
        await rig.Ask("what did I miss?");
        Assert.Equal("One rang. Pasta, at 2:10 PM.", rig.Stage.Now.Line);
        Assert.Empty(rig.Prompt.Turns);
        await rig.Ask("did a timer go off?");
        Assert.Equal("Yes. Pasta, at 2:10 PM.", rig.Stage.Now.Line);
        await rig.Ask("did I miss any timers?");
        Assert.Equal("No, you did not miss a timer.", rig.Stage.Now.Line);
        // Told once, "what did I miss" is about something else again.
        rig.Brain.Then(new Step.Say("Two messages from Sam."));
        await rig.Ask("what did I miss?");
        Assert.Equal("Two messages from Sam.", rig.Stage.Now.Line);
        rig.Time.Advance(TimeSpan.FromHours(13));
        await rig.Ask("did a timer go off?");
        Assert.Equal("No, no timer rang.", rig.Stage.Now.Line);
        await rig.Ask("set a timer for ten minutes");
        await rig.Ask("did the timer go off?");
        Assert.StartsWith("Not yet. ", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_timer_that_is_over_can_be_started_again()
    {
        using var rig = await Ringing();
        rig.Speak("okay");
        await rig.Until(() => rig.Stage.Ring is null, stepMs: 0);
        await rig.Ask("restart the pasta timer");
        Assert.Equal("The timer for Pasta starts again, with 10 minutes.", rig.Stage.Now.Line);
        Assert.Equal(TimeSpan.FromMinutes(10), rig.Conductor.Timers.All.Single().Length);
    }

    [Fact]
    public async Task Cancel_that_right_after_setting_one()
    {
        using var rig = new Rig();
        await rig.Ask("set a timer for ten minutes");
        rig.Speak("cancel that");
        await rig.Until(() => rig.Conductor.Timers.All.Count == 0);
        await rig.Until(() => rig.Stage.Now.Line == "The timer is off.");
        Assert.Empty(rig.Prompt.Turns);
    }

    [Theory]
    [InlineData("Pasta", false, 10, "Timer, a little late: Pasta")]
    [InlineData("", false, 10, "Your timer for 10 minutes is done, a little late.")]
    [InlineData("", false, null, "Your timer is done, a little late.")]
    [InlineData("Alarm", true, null, "Your alarm is a little late. It is time.")]
    [InlineData("Call mom", true, null, "Reminder, a little late: Call mom")]
    public async Task Late_ones_are_said_in_whole_sentences(string label, bool reminder, int? minutes, string said)
    {
        using var rig = new Rig();
        rig.Conductor.Timers.Add(rig.Time.Now.AddMinutes(10), label, reminder, minutes is { } m ? TimeSpan.FromMinutes(m) : null);
        rig.Time.Now += TimeSpan.FromHours(1);
        rig.Time.Advance(TimeSpan.FromSeconds(20));
        await rig.Until(() => rig.Stage.Said.Contains(said), stepMs: 0);
        await rig.Until(() => rig.Stage.Ring?.Text.EndsWith("(This was due at 2:10 PM, while Cue was off or the PC slept.)", StringComparison.Ordinal) == true, stepMs: 0);
    }

    [Fact]
    public void Yesterdays_reminder_makes_room_for_todays()
    {
        var time = new VirtualTime();
        var folder = new DataFolders(Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N")), "");
        using var timers = new Timers(folder, time, time);
        timers.Rang += (t, late) => timers.Rings.Add(t, late);
        timers.Start(TimeSpan.Zero);
        timers.Add(time.Now.AddHours(1), "Stretch", true, null, Repeat.Daily);
        time.Advance(TimeSpan.FromHours(2));
        Assert.Single(timers.Rings.Up);
        time.Advance(TimeSpan.FromHours(24));
        Assert.Single(timers.Rings.Up);
        Assert.Equal("Stretch", timers.Rings.Missed.Single().Item.Label);
        Directory.Delete(folder.Roaming, true);
    }
}
