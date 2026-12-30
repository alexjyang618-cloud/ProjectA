using System.Globalization;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Which words set something for a time, what they set, and which are about something else. It is Wednesday, December 23, two in the afternoon.</summary>
public sealed class ScheduleWordsTests : IDisposable
{
    private readonly VirtualTime time = new();
    private readonly DataFolders folders;
    private readonly RoutineBook book;
    private readonly Timers timers, schedules;
    private readonly FakeScenes scenes = new() { Known = ["Thesis", "Planning"] };
    private readonly Router router;

    public ScheduleWordsTests()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
        folders = new DataFolders(folder, folder);
        book = new RoutineBook(folders, time);
        timers = new Timers(folders, time, time);
        schedules = new Timers(folders, time, time, "schedules.json", timers.Rings);
        router = new Router(() => ["Spotify", "Notepad", "Google Chrome"], scenes, new RecentTalk(time), time) { Routines = book, Timers = timers, Schedules = schedules };
        Assert.Null(book.Save("Focus time", ["open my thesis scene", "volume 20"]));
        Assert.Null(book.Save("Wind down", ["pause the music", "turn on night light"]));
        Assert.Null(book.Save("Morning", ["open Spotify", "summarize my inbox"]));
        Assert.Null(book.Save("Good night", ["mute the pc", "lock the pc"]));
    }

    public void Dispose()
    {
        schedules.Dispose(); timers.Dispose();
        try { Directory.Delete(folders.Roaming, true); } catch (IOException) { }
    }

    private ScheduleAsk? Read(string words) => router.Match(words, null) is { Act: InstantAct.Schedule } i ? i.Schedule : null;
    private static string At(DateTime at) => at.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

    // ---- must be set ----

    [Theory]
    [InlineData("Every weekday at nine, run focus time.", "Focus time", "12-24 09:00", Repeat.Weekdays)]
    [InlineData("every weekday at 9 AM run focus time", "Focus time", "12-24 09:00", Repeat.Weekdays)]
    [InlineData("Run focus time every weekday at 9:00 a.m.", "Focus time", "12-24 09:00", Repeat.Weekdays)]
    [InlineData("Every weekday, run focus time at nine.", "Focus time", "12-24 09:00", Repeat.Weekdays)]
    [InlineData("Monday to Friday at 9 run focus time", "Focus time", "12-24 09:00", Repeat.Weekdays)]
    [InlineData("On weekdays at half past eight start focus time.", "Focus time", "12-24 08:30", Repeat.Weekdays)]
    [InlineData("Hey Cue, can you run wind down at ten tonight?", "Wind down", "12-23 22:00", Repeat.Once)]
    [InlineData("Run wind down at 10 tonight.", "Wind down", "12-23 22:00", Repeat.Once)]
    [InlineData("Tonight at ten, wind down.", "Wind down", "12-23 22:00", Repeat.Once)]
    [InlineData("At 8:30 tomorrow, start my morning routine.", "Morning", "12-24 08:30", Repeat.Once)]
    [InlineData("Start my morning routine tomorrow at 8:30.", "Morning", "12-24 08:30", Repeat.Once)]
    [InlineData("Run wind down every night at eleven.", "Wind down", "12-23 23:00", Repeat.Daily)]
    [InlineData("Run focus time daily at 9 a.m.", "Focus time", "12-24 09:00", Repeat.Daily)]
    [InlineData("Run focus time on Friday at 10.", "Focus time", "12-25 10:00", Repeat.Once)]
    [InlineData("Schedule focus time for every weekday at nine.", "Focus time", "12-24 09:00", Repeat.Weekdays)]
    [InlineData("schedule focus time for tomorrow at nine", "Focus time", "12-24 09:00", Repeat.Once)]
    [InlineData("No, run focus time tomorrow at 10.", "Focus time", "12-24 10:00", Repeat.Once)]
    [InlineData("In half an hour run focus time", "Focus time", "12-23 14:30", Repeat.Once)]
    public void A_routine_for_a_time(string words, string name, string at, Repeat every)
    {
        var ask = Read(words)!;
        Assert.Equal((ScheduleOp.Set, name, true, TimeKind.Sure), (ask.Op, ask.What, ask.Routine, ask.When!.Kind));
        Assert.Equal((at, every), (At(ask.When.At), ask.When.Every));
    }

    [Theory]
    [InlineData("Every Monday at 9, open my planning scene.", "open my planning scene", "12-28 09:00", Repeat.Weekly)]
    [InlineData("Open my planning scene on Mondays at 9.", "Open my planning scene", "12-28 09:00", Repeat.Weekly)]
    [InlineData("every wednesday at 5 pm open my planning scene", "open my planning scene", "12-23 17:00", Repeat.Weekly)]
    [InlineData("every wednesday at 9 am open my planning scene", "open my planning scene", "12-30 09:00", Repeat.Weekly)]
    [InlineData("In twenty minutes, pause the music.", "pause the music", "12-23 14:20", Repeat.Once)]
    [InlineData("Pause the music in 20 minutes.", "Pause the music", "12-23 14:20", Repeat.Once)]
    [InlineData("pause in an hour and a half", "pause", "12-23 15:30", Repeat.Once)]
    [InlineData("At six, turn on dark mode.", "turn on dark mode", "12-23 18:00", Repeat.Once)]
    [InlineData("At 6 turn on dark mode", "turn on dark mode", "12-23 18:00", Repeat.Once)]
    [InlineData("Turn on dark mode at 6 p.m.", "Turn on dark mode", "12-23 18:00", Repeat.Once)]
    [InlineData("Every evening at eleven, mute the PC.", "mute the PC", "12-23 23:00", Repeat.Daily)]
    [InlineData("every night at 11 mute", "mute", "12-23 23:00", Repeat.Daily)]
    [InlineData("Every day at noon, volume 20.", "volume 20", "12-24 12:00", Repeat.Daily)]
    [InlineData("at midnight mute the pc", "mute the pc", "12-24 00:00", Repeat.Once)]
    [InlineData("every day at midnight mute the pc", "mute the pc", "12-24 00:00", Repeat.Daily)]
    [InlineData("On the 31st of every month at 9 AM, open Spotify.", "open Spotify", "12-31 09:00", Repeat.Monthly)]
    [InlineData("On the first of every month at 9 in the morning open Notepad", "open Notepad", "01-01 09:00", Repeat.Monthly)]
    [InlineData("on the last day of every month at 5 pm open notepad", "open notepad", "12-31 17:00", Repeat.Monthly)]
    [InlineData("open Spotify every morning at quarter past eight", "open Spotify", "12-24 08:15", Repeat.Daily)]
    [InlineData("close Spotify at 11 pm", "close Spotify", "12-23 23:00", Repeat.Once)]
    [InlineData("At nine tomorrow, open YouTube.", "open YouTube", "12-24 09:00", Repeat.Once)]
    [InlineData("Every morning at eight tell me the weather", "tell me the weather", "12-24 08:00", Repeat.Daily)]
    [InlineData("Every weekday at five, turn on do not disturb", "turn on do not disturb", "12-23 17:00", Repeat.Weekdays)]
    [InlineData("tomorrow at 17:30 brightness 40", "brightness 40", "12-24 17:30", Repeat.Once)]
    public void A_plain_command_for_a_time(string words, string what, string at, Repeat every)
    {
        var ask = Read(words)!;
        Assert.Equal((ScheduleOp.Set, what, false, TimeKind.Sure), (ask.Op, ask.What, ask.Routine, ask.When!.Kind));
        Assert.Equal((at, every), (At(ask.When.At), ask.When.Every));
    }

    [Theory]
    [InlineData("Every weekday at seven run focus time")]
    [InlineData("run focus time tomorrow at seven")]
    [InlineData("At seven, open Spotify.")]
    [InlineData("at 7:15 tomorrow open Spotify")]
    public void Seven_without_morning_or_evening_is_asked_about(string words)
    {
        var ask = Read(words)!;
        Assert.Equal((ScheduleOp.Set, TimeKind.Which), (ask.Op, ask.When!.Kind));
        Assert.Equal(7, ScheduleTimes.Chosen(ask.When, "in the morning", time.Now)!.At.Hour);
        Assert.Equal(19, ScheduleTimes.Chosen(ask.When, "7 PM please", time.Now)!.At.Hour);
        Assert.Equal(19, ScheduleTimes.Chosen(ask.When, "The evening.", time.Now)!.At.Hour);
        Assert.Null(ScheduleTimes.Chosen(ask.When, "yes", time.Now));
    }

    [Theory]
    [InlineData("every weekday at seven in the morning run focus time", 7)]
    [InlineData("every morning at seven run focus time", 7)]
    [InlineData("at 7 pm open spotify", 19)]
    [InlineData("tonight at seven open spotify", 19)]
    public void Seven_with_a_word_for_it_is_not(string words, int hour) => Assert.Equal((TimeKind.Sure, hour), (Read(words)!.When!.Kind, Read(words)!.When!.At.Hour));

    [Theory]
    [InlineData("Every weekday run focus time", "at nine", "12-24 09:00")]
    [InlineData("run focus time every weekday", "9:30", "12-24 09:30")]
    [InlineData("run focus time tomorrow", "nine in the morning", "12-24 09:00")]
    [InlineData("run wind down tonight", "at ten", "12-23 22:00")]
    public void Without_a_clock_time_it_asks(string words, string answer, string at)
    {
        var ask = Read(words)!;
        Assert.Equal((ScheduleOp.Set, TimeKind.NoClock), (ask.Op, ask.When!.Kind));
        Assert.Equal(at, At(ScheduleTimes.Added(ask.When, answer, time.Now)!.At));
    }

    // ---- must not ----

    [Theory]
    [InlineData("run focus time")]
    [InlineData("Focus time.")]
    [InlineData("at nine")]
    [InlineData("tomorrow")]
    [InlineData("every weekday at nine")]
    [InlineData("Remind me at nine to run.")]
    [InlineData("remind me every weekday at nine to run focus time")]
    [InlineData("At nine, remind me to run focus time")]
    [InlineData("wake me up at seven")]
    [InlineData("Set an alarm for 7 AM.")]
    [InlineData("set a timer for ten minutes")]
    [InlineData("set an alarm for every weekday at nine")]
    [InlineData("volume 20")]
    [InlineData("pause for ten minutes")]
    [InlineData("pause the timer in the kitchen")]
    [InlineData("mute the PC today")]
    [InlineData("open the notes from Monday")]
    [InlineData("what's the weather tomorrow")]
    [InlineData("What's the weather tomorrow at nine?")]
    [InlineData("tomorrow at nine what's the weather")]
    [InlineData("what time is it in Tokyo at nine")]
    [InlineData("how long until nine")]
    [InlineData("Tell Sam we meet at five.")]
    [InlineData("Text Mia that I'm home in twenty minutes")]
    [InlineData("email Ana the report at five")]
    [InlineData("Add dinner with Sam tomorrow at seven")]
    [InlineData("put lunch in my calendar every Friday at noon")]
    [InlineData("Create an event tomorrow at nine called planning")]
    [InlineData("Tomorrow at nine, create an event called planning.")]
    [InlineData("What's on my schedule tomorrow?")]
    [InlineData("What's scheduled for tomorrow?")]
    [InlineData("show me my schedule")]
    [InlineData("play the song Friday")]
    [InlineData("search for flights on Friday at nine")]
    [InlineData("move my meeting to tomorrow at nine")]
    [InlineData("when I say work, run focus time every day at nine")]
    [InlineData("write down that the plumber comes tomorrow at nine")]
    [InlineData("cancel the meeting tomorrow at nine")]
    [InlineData("turn it up a notch")]
    [InlineData("is Spotify open")]
    [InlineData("skip this song")]
    [InlineData("stop the music")]
    public void Everything_else_is_not_ours(string words) => Assert.Null(Read(words));

    // ---- refused, and why ----

    [Theory]
    [InlineData("Shut down at eleven.")]
    [InlineData("shut down the PC in ten minutes")]
    [InlineData("At eleven, turn off the computer.")]
    [InlineData("restart the PC tomorrow at 3 AM")]
    [InlineData("every night at eleven put the pc to sleep")]
    [InlineData("lock the pc at six")]
    [InlineData("hibernate every day at 11 pm")]
    [InlineData("sign me out at five")]
    public void What_ends_the_session_is_never_set(string words)
    {
        var ask = Read(words)!;
        Assert.Equal((ScheduleOp.Remind, Router.NoPower), (ask.Op, ask.Why));
    }

    [Fact]
    public void Nor_a_routine_with_such_a_step()
    {
        var ask = Read("every night at eleven run good night")!;
        Assert.Equal((ScheduleOp.Remind, $"Good night has the step “lock the pc”. {Router.NoPower}"), (ask.Op, ask.Why));
    }

    [Theory]
    [InlineData("At five, reply to Sam that I'm leaving.", "reply to Sam that I'm leaving", "12-23 17:00")]
    [InlineData("Every morning at 8 summarize my inbox", "summarize my inbox", "12-24 08:00")]
    [InlineData("summarize my inbox every morning at eight", "summarize my inbox", "12-24 08:00")]
    [InlineData("in ten minutes text Mia I'm on my way", "text Mia I'm on my way", "12-23 14:10")]
    public void What_needs_Claude_is_told_and_a_reminder_offered(string words, string what, string at)
    {
        var ask = Read(words)!;
        Assert.Equal((ScheduleOp.Remind, what, Router.NoClaude, at), (ask.Op, ask.What, ask.Why, At(ask.When!.At)));
    }

    [Theory]
    [InlineData("run focus time every other day at nine", Router.NotSoOften)]
    [InlineData("every hour mute the pc", Router.NotSoOften)]
    [InlineData("every monday and friday at nine run focus time", Router.NotSoOften)]
    [InlineData("run focus time on weekends at nine", Router.NotSoOften)]
    [InlineData("run focus time today at nine in the morning", Router.NoSuchTime)]
    [InlineData("run focus time next monday at nine", Router.NoSuchTime)]
    [InlineData("on january 5th at nine run focus time", Router.NoSuchTime)]
    [InlineData("at six turn on dark mode and volume 20", Router.OneThing)]
    [InlineData("run my workout routine at nine", "There is no routine called Workout. You have Focus time, Wind down, Morning and Good night.")]
    public void What_cannot_be_set_is_told(string words, string answer) => Assert.Equal((ScheduleOp.Tell, answer), (Read(words)?.Op, Read(words)?.What));

    // ---- what is set already ----

    private void Fill()
    {
        schedules.Add(new(2026, 12, 24, 9, 0, 0), "Focus time", true, every: Repeat.Weekdays, routine: true);
        schedules.Add(new(2026, 12, 23, 22, 0, 0), "Wind down", true, every: Repeat.Daily, routine: true);
        schedules.Add(new(2026, 12, 24, 15, 0, 0), "Focus time", true, routine: true);
        schedules.Add(new(2026, 12, 23, 23, 0, 0), "mute the PC", true, every: Repeat.Daily, routine: false);
    }

    [Theory]
    [InlineData("What is scheduled?")]
    [InlineData("what's scheduled")]
    [InlineData("What runs on its own?")]
    [InlineData("what do you do by yourself")]
    [InlineData("which routines run on their own")]
    [InlineData("list my schedules")]
    [InlineData("show me the scheduled routines")]
    [InlineData("is anything scheduled")]
    public void The_list(string words) => Assert.Equal(ScheduleOp.List, Read(words)?.Op);

    [Theory]
    [InlineData("Cancel the nine o'clock focus time.", ScheduleOp.Cancel, "1", "")]
    [InlineData("cancel focus time at 9 AM", ScheduleOp.Cancel, "1", "")]
    [InlineData("Stop running focus time every weekday", ScheduleOp.Cancel, "1", "")]
    [InlineData("Stop running wind down at night.", ScheduleOp.Cancel, "2", "")]
    [InlineData("don't run wind down any more", ScheduleOp.Cancel, "2", "")]
    [InlineData("cancel wind down", ScheduleOp.Cancel, "2", "")]
    [InlineData("cancel the focus time at three", ScheduleOp.Cancel, "3", "")]
    [InlineData("stop muting the pc", null, "", "")]
    [InlineData("cancel mute the pc at eleven", ScheduleOp.Cancel, "4", "")]
    [InlineData("cancel the scheduled mute", ScheduleOp.Cancel, "4", "")]
    [InlineData("cancel all schedules", ScheduleOp.Cancel, "1,2,3,4", "")]
    [InlineData("cancel everything that is scheduled", ScheduleOp.Cancel, "1,2,3,4", "")]
    [InlineData("skip wind down tomorrow", ScheduleOp.Skip, "2", "12-24 00:00")]
    [InlineData("don't run wind down tonight", ScheduleOp.Skip, "2", "12-23 00:00")]
    [InlineData("cancel wind down tomorrow", ScheduleOp.Skip, "2", "12-24 00:00")]
    [InlineData("skip focus time on Monday", ScheduleOp.Skip, "1", "12-28 00:00")]
    [InlineData("skip wind down", ScheduleOp.Skip, "2", "")]
    [InlineData("stop the music", null, "", "")]
    [InlineData("cancel the nine o'clock meeting", null, "", "")]
    [InlineData("cancel my nine o'clock", null, "", "")]
    [InlineData("cancel all timers", null, "", "")]
    [InlineData("cancel focus time", ScheduleOp.Tell, "", "")]
    [InlineData("when does wind down run", ScheduleOp.Tell, "", "")]
    public void Ending_or_skipping_one(string words, object? op, string ids, string day)
    {
        Fill();
        var ask = Read(words);
        Assert.Equal((ScheduleOp?)op, ask?.Op);
        if (ask is not { Op: ScheduleOp.Cancel or ScheduleOp.Skip }) return;
        Assert.Equal(ids, string.Join(',', ask.Ids!.Order()));
        Assert.Equal(day, ask.On is { } d ? At(d) : "");
    }

    [Fact]
    public void Two_of_a_name_are_told_with_their_times()
    {
        Fill();
        Assert.Equal("There are 2 of those: Focus time every weekday at 9:00 AM and Focus time tomorrow at 3:00 PM. Say it again with the time.", Read("cancel focus time")!.What);
        Assert.Equal("Wind down runs every day at 10:00 PM.", Read("when does wind down run?")!.What);
    }

    [Theory]
    [InlineData("Focus time", true, "run focus time")]
    [InlineData("mute the PC", false, "mute the PC")]
    [InlineData("Open my planning scene", false, "open your planning scene")]
    [InlineData("volume 20", false, "do this: volume 20")]
    [InlineData("next song", false, "do this: next song")]
    public void How_the_question_says_it(string label, bool routine, string said) => Assert.Equal(said, ScheduleWords.What(label, routine));

    [Fact]
    public void The_time_in_words()
    {
        var at = new DateTime(2026, 12, 31, 9, 0, 0);
        Assert.Equal("on the last day of every month at 9:00 AM", ScheduleTimes.Say(at, Repeat.Monthly, 31, time));
        Assert.Equal("on the 22nd of every month at 9:00 AM", ScheduleTimes.Say(at, Repeat.Monthly, 22, time));
        Assert.Equal("every Thursday at 9:00 AM", ScheduleTimes.Say(at, Repeat.Weekly, null, time));
        Assert.Equal("tomorrow at 8:00 AM", ScheduleTimes.Say(new(2026, 12, 24, 8, 0, 0), Repeat.Once, null, time));
    }
}
