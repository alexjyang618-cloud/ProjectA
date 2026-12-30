using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What is said about timers that are set already, or that rang: two lists for each kind of sentence, what must match and what must not.</summary>
public sealed class RouterTimersTests : IDisposable
{
    private readonly VirtualTime time = new();
    private readonly DataFolders folder = new(Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N")), "");
    private readonly RecentTalk recent;
    private readonly Timers timers;
    private readonly Router router;

    public RouterTimersTests()
    {
        recent = new RecentTalk(time);
        timers = new Timers(folder, time, time);
        router = new Router(() => ["Spotify", "Clock", "Word"], null, recent, time) { Timers = timers };
    }

    public void Dispose() { timers.Dispose(); try { Directory.Delete(folder.Roaming, true); } catch (IOException) { } }

    private void Set(double minutes, string label = "", bool said = true)
    {
        timers.Add(default, label, false, TimeSpan.FromMinutes(minutes), after: TimeSpan.FromMinutes(minutes));
        if (said) recent.Add("set a timer", "done", "", "");
    }

    /// <summary>What the words come to, in short: "Add timer pasta by 5m".</summary>
    private string? Read(string words)
    {
        if (router.Match(words, Screens.Editor()) is not { } i) return null;
        if (i.Act == InstantAct.None) return string.Join(", ", i.Steps);
        var pick = i.Ask?.Pick ?? i.Timers;
        static string T(TimeSpan t) => t.TotalMinutes == Math.Floor(t.TotalMinutes) ? $"{t.TotalMinutes}m" : $"{t.TotalSeconds}s";
        return string.Join(' ', new[]
        {
            i.Ask?.Op.ToString() ?? i.Act.ToString(), pick?.All == true ? "all" : "", pick?.Kind ?? "", pick is { Which: not TimerWhich.Any } ? pick.Which.ToString().ToLowerInvariant() : "", pick?.Label ?? "",
            pick?.Length is { } l ? "of " + T(l) : "", pick?.Left is { } r ? "with " + T(r) : "", i.Ask?.By is { } by ? "by " + T(by) : "", i.Ask?.Bare is { } n ? "bare " + n : "",
        }.Where(s => s.Length > 0));
    }

    [Theory]
    [InlineData("cancel the ten minute timer", "CancelTimers timer of 10m")]
    [InlineData("cancel the 10 minute timer", "CancelTimers timer of 10m")]
    [InlineData("Cancel the 10-minute timer.", "CancelTimers timer of 10m")]
    [InlineData("stop the timer for ten minutes", "CancelTimers timer of 10m")]
    [InlineData("delete the one hour timer", "CancelTimers timer of 60m")]
    [InlineData("cancel the 90 second timer", "CancelTimers timer of 90s")]
    [InlineData("cancel the kitchen timer", "CancelTimers timer kitchen")]
    [InlineData("cancel the first timer", "CancelTimers timer first")]
    [InlineData("cancel the second timer", "CancelTimers timer second")]
    [InlineData("cancel the last timer", "CancelTimers timer last")]
    [InlineData("cancel the other timer", "CancelTimers timer other")]
    [InlineData("cancel the shortest timer", "CancelTimers timer shortest")]
    [InlineData("cancel that timer", "CancelTimers timer that")]
    [InlineData("turn the pasta timer off", "CancelTimers timer pasta")]
    [InlineData("cancel the timer for the pasta", "CancelTimers timer pasta")]
    [InlineData("cancel the timer with five minutes left", "CancelTimers timer with 5m")]
    [InlineData("cancel the timer that has 2 minutes left on it", "CancelTimers timer with 2m")]
    [InlineData("cancel the reminder to call mom", "CancelTimers reminder call mom")]
    [InlineData("cancel all timers", "CancelTimers all timer")]
    [InlineData("cancel both timers", "CancelTimers all timer")]
    [InlineData("cancel all of my timers", "CancelTimers all timer")]
    [InlineData("get rid of the pasta timer", "CancelTimers timer pasta")]
    public void Cancelling(string words, string read) => Assert.Equal(read, Read(words));

    [Theory]
    [InlineData("stop the timer and the music")]
    [InlineData("stop the music and the timer")]
    [InlineData("cancel a timer")]
    [InlineData("cancel the seven am alarm")]
    [InlineData("cancel the timer app")]
    [InlineData("cancel the timer when the pasta is done")]
    [InlineData("cancel my appointment")]
    [InlineData("stop the last one")]
    [InlineData("delete the first one")]
    [InlineData("cancel the other one")]
    public void Not_cancelling(string words) => Assert.Null(Read(words));

    [Theory]
    [InlineData("pause the timer", "Pause timer")]
    [InlineData("pause the pasta timer", "Pause timer pasta")]
    [InlineData("pause all timers", "Pause all timer")]
    [InlineData("hold the timer", "Pause timer")]
    [InlineData("resume the timer", "Resume timer")]
    [InlineData("continue the pasta timer", "Resume timer pasta")]
    [InlineData("unpause my timer", "Resume timer")]
    [InlineData("restart the timer", "Restart timer")]
    [InlineData("restart the ten minute timer", "Restart timer of 10m")]
    [InlineData("reset the timer", "Restart timer")]
    [InlineData("start the timer again", "Restart timer")]
    [InlineData("start the pasta timer over", "Restart timer pasta")]
    [InlineData("same timer again", "Restart timer")]
    [InlineData("add five minutes to the timer", "Add timer by 5m")]
    [InlineData("add two minutes to the pasta timer", "Add timer pasta by 2m")]
    [InlineData("add 2 more minutes to the pasta timer", "Add timer pasta by 2m")]
    [InlineData("add another minute to the timer", "Add timer by 1m")]
    [InlineData("add an extra minute to the timer", "Add timer by 1m")]
    [InlineData("put five more minutes on the timer", "Add timer by 5m")]
    [InlineData("add five to the pasta timer", "Add timer pasta by 5m")]
    [InlineData("give the timer five more minutes", "Add timer by 5m")]
    [InlineData("extend the timer by ten minutes", "Add timer by 10m")]
    [InlineData("make the timer five minutes longer", "Add timer by 5m")]
    [InlineData("make the timer five minutes shorter", "Add timer by -5m")]
    [InlineData("make the pasta timer 2 minutes longer", "Add timer pasta by 2m")]
    [InlineData("take two minutes off the timer", "Add timer by -2m")]
    [InlineData("shorten the pasta timer by 30 seconds", "Add timer pasta by -30s")]
    [InlineData("change the timer to 15 minutes", "Set timer by 15m")]
    [InlineData("change the timer to fifteen", "Set timer bare 15")]
    [InlineData("reset the timer to ten minutes", "Set timer by 10m")]
    [InlineData("reset the timer to ten", "Set timer bare 10")]
    [InlineData("reset the pasta timer to 8 minutes", "Set timer pasta by 8m")]
    [InlineData("change the ten minute timer to fifteen minutes", "Set timer of 10m by 15m")]
    [InlineData("how long is left on the pasta timer", "TimersLeft timer pasta")]
    [InlineData("how much time is left on the ten minute timer", "TimersLeft timer of 10m")]
    [InlineData("how much time does the pasta timer have left", "TimersLeft timer pasta")]
    [InlineData("when does the pasta timer go off", "TimersLeft timer pasta")]
    [InlineData("when will my timer ring", "TimersLeft timer")]
    [InlineData("did a timer go off?", "Rang timer")]
    [InlineData("did my alarm go off", "Rang alarm")]
    [InlineData("did the pasta timer ring yet", "Rang timer pasta")]
    [InlineData("has the timer gone off", "Rang timer")]
    [InlineData("is the timer done yet", "Rang timer")]
    [InlineData("did I miss a timer", "Rang all timer")]
    [InlineData("what timers did I miss", "Rang all timer")]
    [InlineData("any missed timers", "Rang all timer")]
    [InlineData("snooze", "Snooze")]
    [InlineData("snooze for ten", "Snooze by 10m")]
    [InlineData("snooze the alarm for ten minutes", "Snooze alarm by 10m")]
    public void Named_ones_need_no_timer_to_be_known(string words, string read) => Assert.Equal(read, Read(words));

    [Theory]
    [InlineData("add five minutes", "Add timer by 5m")]
    [InlineData("add 5 more minutes", "Add timer by 5m")]
    [InlineData("five more minutes", "Add timer by 5m")]
    [InlineData("give me five more minutes", "Add timer by 5m")]
    [InlineData("another ten minutes please", "Add timer by 10m")]
    [InlineData("one more minute", "Add timer by 1m")]
    [InlineData("another minute", "Add timer by 1m")]
    [InlineData("a couple more minutes", "Add timer by 2m")]
    [InlineData("ten more", "Add timer by 10m")]
    [InlineData("add five", "Add timer by 5m")]
    [InlineData("add two minutes to the pasta", "Add timer pasta by 2m")]
    [InlineData("add two minutes to it", "Add timer that by 2m")]
    [InlineData("make it fifteen", "Set timer that bare 15")]
    [InlineData("make it five minutes longer", "Add timer that by 5m")]
    [InlineData("make the timer 15 minutes", "Set timer by 15m")]
    [InlineData("make the pasta timer 15 minutes", "Set timer pasta by 15m")]
    [InlineData("actually make it fifteen", "Set timer that bare 15")]
    [InlineData("no, make it 15 minutes", "Set timer that by 15m")]
    [InlineData("make that twenty minutes instead", "Set timer that by 20m")]
    [InlineData("fifteen minutes instead", "Set timer that by 15m")]
    [InlineData("I meant fifteen minutes", "Set timer that by 15m")]
    [InlineData("cancel that one", "CancelTimers that")]
    [InlineData("cancel the last one", "CancelTimers last")]
    [InlineData("set the timer to fifteen minutes", "Set timer by 15m")]
    public void Right_after_one_was_set(string words, string read)
    {
        // Without a timer the same words are about something else, or set a new one.
        Assert.NotEqual(read, Read(words));
        Set(10, "Pasta");
        time.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(read, Read(words));
    }

    [Theory]
    [InlineData("make it a quarter past")]
    [InlineData("make it bigger")]
    [InlineData("make it more formal")]
    [InlineData("add milk to the list")]
    [InlineData("add a row")]
    [InlineData("add five rows")]
    [InlineData("add 5 to the total")]
    [InlineData("add two more slides")]
    [InlineData("tell me more")]
    [InlineData("one more time")]
    [InlineData("another one")]
    [InlineData("add five minutes and tell Sam")]
    [InlineData("give it a title")]
    [InlineData("pause the recording")]
    [InlineData("reset the form")]
    [InlineData("resume the download")]
    [InlineData("take the first five minutes off the video")]
    [InlineData("did Sam go off")]
    [InlineData("is the download done")]
    [InlineData("when does the shop close")]
    [InlineData("how long is the film")]
    [InlineData("what did I miss")]
    [InlineData("what is that")]
    [InlineData("did I miss anything")]
    [InlineData("did I miss any calls")]
    [InlineData("what did I miss in the meeting")]
    [InlineData("what did I miss on Slack")]
    public void Not_about_the_timer_that_was_just_set(string words)
    {
        Set(10, "Pasta");
        Assert.Null(Read(words));
    }

    /// <summary>"Restart the computer" is a plain command of its own, and never the timer's "restart".</summary>
    [Fact]
    public void Restart_the_computer_is_about_the_computer()
    {
        Set(10, "Pasta");
        Assert.StartsWith("System", Read("restart the computer"));
    }

    [Fact]
    public void After_something_else_make_it_fifteen_is_not_the_timer()
    {
        Set(10);
        Assert.NotNull(Read("make it fifteen"));
        time.Advance(TimeSpan.FromSeconds(5));
        recent.Add("volume 30", "done", "", "");
        Assert.Null(Read("make it fifteen"));
        Assert.Null(Read("ten more"));
        Assert.Null(Read("cancel the last one"));
        // Whole lengths of time are still about the only timer there is.
        Assert.Equal("Add timer by 5m", Read("add five minutes"));
        Set(20);
        time.Advance(TimeSpan.FromMinutes(3));
        Assert.Null(Read("make it fifteen"));
    }

    [Fact]
    public void A_reminder_is_not_made_fifteen_minutes()
    {
        timers.Add(time.Now.AddHours(2), "Call mom", true);
        Assert.Null(Read("make it fifteen"));
        Assert.Null(Read("add five minutes"));
        Assert.Equal("Add reminder by 5m", Read("add five minutes to the reminder"));
    }

    [Fact]
    public void Cancel_right_after_setting_takes_the_timer_back()
    {
        Assert.Null(router.UndoTimer("cancel that"));
        Set(10);
        foreach (var words in new[] { "cancel", "Cancel that.", "cancel it please", "undo that" }) Assert.Equal("cancel that timer", router.UndoTimer(words));
        foreach (var words in new[] { "stop", "never mind", "okay", "cancel my flight" }) Assert.Null(router.UndoTimer(words));
        recent.Add("volume 30", "done", "", "");
        Assert.Null(router.UndoTimer("cancel that"));
    }

    [Theory]
    [InlineData("the pasta one", "Cancel timer pasta")]
    [InlineData("pasta", "Cancel timer pasta")]
    [InlineData("The pasta timer.", "Cancel timer pasta")]
    [InlineData("the first one", "Cancel timer first")]
    [InlineData("the ten minute one", "Cancel timer of 10m")]
    [InlineData("ten minutes", "Cancel timer of 10m")]
    [InlineData("both", "Cancel all timer")]
    [InlineData("the one with four minutes left", "Cancel timer with 4m")]
    [InlineData("what is the weather", null)]
    [InlineData("open word", "Open { NeedsTurn = False, What = Word }")]
    [InlineData("the eggs", null)]
    public void Which_one_can_be_answered(string words, string? read)
    {
        Set(10, "Pasta", said: false); Set(4, said: false);
        if (read?.StartsWith("Cancel", StringComparison.Ordinal) == true) Assert.Null(Read(words));
        Assert.Contains("There are 2", timers.Desk.Cancel(new("timer", "", false)));
        recent.Add("cancel the timer", "done", "", "");
        Assert.Equal(read, Read(words));
        time.Advance(TimeSpan.FromMinutes(1.1));
        if (words == "pasta") Assert.Null(Read(words));
    }

    [Theory]
    [InlineData("stop", "Stop")]
    [InlineData("okay", "Stop")]
    [InlineData("Okay, thanks.", "Stop")]
    [InlineData("thank you", "Stop")]
    [InlineData("got it", "Stop")]
    [InlineData("I'm up", "Stop")]
    [InlineData("turn it off", "Stop")]
    [InlineData("dismiss", "Stop")]
    [InlineData("stop the timer", "Stop timer")]
    [InlineData("turn off the alarm", "Stop alarm")]
    [InlineData("stop the pasta timer", "Stop timer pasta")]
    [InlineData("snooze", "Snooze")]
    [InlineData("snooze it", "Snooze")]
    [InlineData("snooze for ten", "Snooze by 10m")]
    [InlineData("snooze for ten minutes", "Snooze by 10m")]
    [InlineData("snooze half an hour", "Snooze by 30m")]
    [InlineData("snooze the alarm", "Snooze alarm")]
    [InlineData("five more minutes", "Snooze by 5m")]
    [InlineData("give me five more minutes", "Snooze by 5m")]
    [InlineData("just five more", "Snooze by 5m")]
    [InlineData("add two minutes", "Snooze by 2m")]
    [InlineData("another minute", "Snooze by 1m")]
    [InlineData("remind me again in ten minutes", "Snooze by 10m")]
    [InlineData("again in five", "Snooze by 5m")]
    [InlineData("later", "Snooze")]
    [InlineData("what time is it", null)]
    [InlineData("volume 30", null)]
    [InlineData("set a timer for ten minutes", null)]
    [InlineData("remind me in ten minutes to call Sam", null)]
    [InlineData("five minutes", null)]
    [InlineData("no", null)]
    [InlineData("yes", null)]
    [InlineData("turn it down", null)]
    [InlineData("stop the music", null)]
    [InlineData("snooze this conversation", null)]
    [InlineData("tell me more", null)]
    [InlineData("okay open word", null)]
    public void What_is_said_to_one_that_rings(string words, string? read)
    {
        static string T(TimeSpan t) => $"{t.TotalMinutes}m";
        Assert.Equal(read, TimerWords.ToRing(words) is { } r ? $"{r.Say}{(r.Pick is { } p ? $" {p.Kind}{(p.Label.Length > 0 ? " " + p.Label : "")}" : "")}{(r.By is { } by ? " by " + T(by) : "")}" : null);
    }

    [Fact]
    public void In_twenty_minutes_is_a_length_and_at_five_a_time()
    {
        Step.Remind Of(string words) => (Step.Remind)router.Match(words, null)!.Steps.Single();
        Assert.Equal(TimeSpan.FromMinutes(20), Of("remind me in twenty minutes to check the oven").In);
        Assert.Equal(TimeSpan.FromMinutes(20), Of("remind me to check the oven in twenty minutes").In);
        Assert.Equal(TimeSpan.FromMinutes(30), Of("wake me up in half an hour").In);
        Assert.Null(Of("remind me at five pm to call mom").In);
    }

    // ---- finding them ----

    [Fact]
    public void A_timer_is_found_by_name_length_what_is_left_and_order()
    {
        Set(10); time.Advance(TimeSpan.FromMinutes(1));
        Set(8, "Pasta"); time.Advance(TimeSpan.FromMinutes(1));
        Set(3, "Pasta sauce"); time.Advance(TimeSpan.FromSeconds(10));
        string Of(TimerPick p) => string.Join(",", timers.Desk.Find(p with { Kind = "timer" }).Select(t => t.Label.Length > 0 ? t.Label : "-"));
        TimerPick P(string label = "", double? length = null, double? left = null, TimerWhich which = TimerWhich.Any) => new("timer", label, false, length is { } l ? TimeSpan.FromMinutes(l) : null, left is { } r ? TimeSpan.FromMinutes(r) : null, which);
        Assert.Equal("Pasta", Of(P("pasta")));
        Assert.Equal("Pasta sauce", Of(P("sauce")));
        Assert.Equal("-", Of(P(length: 10)));
        Assert.Equal("Pasta", Of(P(length: 7)));        // seven left, and none of seven
        Assert.Equal("-", Of(P(left: 8)));
        Assert.Equal("Pasta sauce", Of(P(left: 3)));
        Assert.Equal("", Of(P(length: 30)));
        Assert.Equal("-", Of(P(which: TimerWhich.First)));
        Assert.Equal("Pasta", Of(P(which: TimerWhich.Second)));
        Assert.Equal("Pasta sauce", Of(P(which: TimerWhich.Last)));
        Assert.Equal("Pasta sauce", Of(P(which: TimerWhich.That)));
        Assert.Equal("Pasta sauce", Of(P(which: TimerWhich.Next)));
        Assert.Equal("-", Of(P(which: TimerWhich.Longest)));
        Assert.Equal(3, timers.Desk.Find(P(which: TimerWhich.Other)).Count);
        timers.Cancel(timers.All.Single(t => t.Label == "Pasta").Id);
        Assert.Equal("-", Of(P(which: TimerWhich.Other)));
        timers.Cancel(timers.All.Single(t => t.Label.Length == 0).Id);
        Assert.Equal("Pasta sauce", Of(P(which: TimerWhich.Other)));
        Assert.Equal("", Of(P(which: TimerWhich.Second)));
    }

    [Fact]
    public void Two_timers_without_a_name_have_names_for_claude()
    {
        Set(10);
        Assert.Equal("Timer is set for 2026-12-23 14:10 (cancel \"timer\")", Assert.Single(timers.Desk.Known()));
        Set(20);
        Assert.Equal(["Timer is set for 2026-12-23 14:10 (cancel \"10 minute timer\")", "Timer is set for 2026-12-23 14:20 (cancel \"20 minute timer\")"], timers.Desk.Known());
        var miss = timers.Desk.CancelFor("timer");
        Assert.Equal((false, "more than one is called \"timer\"; set are: \"10 minute timer\"; \"20 minute timer\""), (miss.Ok, miss.Fact));
        Assert.Equal("turned off the 20 minute timer", timers.Desk.CancelFor("20 minute timer").Fact);
        time.Advance(TimeSpan.FromMinutes(1));
        Set(10);
        Assert.Contains("(cancel \"timer at 14:11\")", timers.Desk.Known()[1]);
        Assert.True(timers.Desk.CancelFor("timer at 14:11").Ok);
        Assert.Equal(new DateTime(2026, 12, 23, 14, 10, 0), timers.All.Single().At);
        Assert.False(timers.Desk.CancelFor("eggs").Ok);
        Assert.True(timers.Desk.CancelFor("the timer").Ok);
    }

    [Fact]
    public void Changing_a_timer_says_what_came_of_it()
    {
        string? Say(string words) { var ask = router.Match(words, null)!; recent.Clear(); return ask.Ask is { } a ? timers.Desk.Do(a) : ask.Act == InstantAct.CancelTimers ? timers.Desk.Cancel(ask.Timers!) : timers.Desk.LeftOf(ask.Timers!); }
        Assert.Equal("There is no timer.", Say("pause the timer"));
        Set(10, said: false);
        Assert.Equal("The timer has 15 minutes left now.", Say("add five minutes"));
        Assert.Equal("The timer has only 15 minutes left.", Say("take twenty minutes off the timer"));
        Assert.Equal("The timer rings in 20 minutes now.", Say("make it twenty"));
        Assert.Equal((TimeSpan.FromMinutes(20), time.Now.AddMinutes(20)), (timers.All[0].Length, timers.All[0].At));
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal("The timer is paused with 15 minutes left.", Say("pause the timer"));
        Assert.Equal("The timer is paused already, with 15 minutes left.", Say("pause the timer"));
        Assert.Equal("The timer has 16 minutes left now.", Say("add a minute to the timer"));
        Assert.Equal("16 minutes left, paused.", Say("how long is left on that timer"));
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal("The timer goes on, with 16 minutes left.", Say("start the timer"));
        Assert.Equal("The timer is running, with 16 minutes left.", Say("resume the timer"));
        Assert.Equal("The timer starts again, with 21 minutes.", Say("restart the timer"));
        Set(5, "Eggs", said: false);
        time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal("Which one? Eggs: 2 minutes left. 21 minute timer: 18 minutes left.", Say("add five minutes to the timer"));
        Assert.Equal("The timer for Eggs has 7 minutes left now.", Say("eggs"));
        Assert.Equal("There is no pasta timer. Eggs: 7 minutes left. 21 minute timer: 18 minutes left.", Say("cancel the pasta timer"));
        Assert.Equal("The 21 minute timer is off.", Say("cancel the 21 minute timer"));
        Assert.Equal("The timer for Eggs is off.", Say("cancel the egg timer"));
        Assert.Empty(timers.All);
    }
}
