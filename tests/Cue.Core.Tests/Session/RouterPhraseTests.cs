using System.Globalization;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>More ways to say what Cue already did at once: timers, the sound, folders, a search.</summary>
public sealed class RouterPhraseTests : IDisposable
{
    private readonly VirtualTime time = new();
    private readonly DataFolders folder = new(Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N")), "");
    private readonly RecentTalk recent;
    private readonly Timers timers;
    private readonly Router router;

    public RouterPhraseTests()
    {
        recent = new RecentTalk(time);
        timers = new Timers(folder, time, time);
        router = new Router(() => ["Spotify", "Clock", "Word", "YouTube Music"], new FakeScenes(), recent, time) { Timers = timers };
    }

    public void Dispose() { timers.Dispose(); try { Directory.Delete(folder.Roaming, true); } catch (IOException) { } }

    private void Set(double minutes) => timers.Add(default, "", false, TimeSpan.FromMinutes(minutes), after: TimeSpan.FromMinutes(minutes));
    private Step? One(string words) => router.Match(words, Screens.Editor())?.Steps.SingleOrDefault();

    // ---- timers ----

    [Theory]
    [InlineData("set a half hour timer", 1800)]
    [InlineData("Set a half-hour timer.", 1800)]
    [InlineData("half hour timer", 1800)]
    [InlineData("set a timer for a half hour", 1800)]
    [InlineData("set a timer for half an hour", 1800)]
    [InlineData("timer for a quarter of an hour", 900)]
    [InlineData("set a timer for three quarters of an hour", 2700)]
    [InlineData("set a timer for a couple of minutes", 120)]
    [InlineData("set a timer for a couple minutes", 120)]
    [InlineData("set another 5 minute timer", 300)]
    [InlineData("Set another five-minute timer.", 300)]
    [InlineData("start a new 10 minute timer", 600)]
    [InlineData("add a timer for 5 minutes", 300)]
    [InlineData("add another timer for five minutes", 300)]
    [InlineData("add a 5 minute timer", 300)]
    [InlineData("start a countdown for 5 minutes", 300)]
    [InlineData("start a five minute countdown", 300)]
    [InlineData("countdown for 30 seconds", 30)]
    [InlineData("set a timer for 2 point 5 minutes", 150)]
    [InlineData("set a timer for 2.5 minutes", 150)]
    public void A_timer_in_other_words(string words, int seconds)
    {
        Assert.Equal(new Step.Timer(TimeSpan.FromSeconds(seconds), ""), One(words));
        // The same beside one that runs.
        Set(20);
        Assert.Equal(new Step.Timer(TimeSpan.FromSeconds(seconds), ""), One(words));
    }

    [Theory]
    [InlineData("extend the timer 5 minutes", 5)]
    [InlineData("extend my timer another five minutes", 5)]
    [InlineData("take 2 minutes off", -2)]
    [InlineData("take off two minutes", -2)]
    [InlineData("knock five minutes off", -5)]
    public void Longer_or_shorter_without_the_little_words(string words, int minutes)
    {
        Set(20);
        var ask = router.Match(words, Screens.Editor())?.Ask;
        Assert.Equal((TimerOp.Add, TimeSpan.FromMinutes(minutes)), (ask!.Op, ask.By));
    }

    [Theory]
    [InlineData("how much time do I have left")] [InlineData("how long do I have left")] [InlineData("how much time do I have")] [InlineData("how much time do i still have")]
    public void What_is_left_is_about_the_timer_only_when_one_runs(string words)
    {
        Assert.Null(router.Match(words, Screens.Editor()));
        timers.Add(time.Now.AddHours(1), "Call mom", true);
        Assert.Null(router.Match(words, Screens.Editor()));
        Set(20);
        Assert.Equal(InstantAct.TimersLeft, router.Match(words, Screens.Editor())!.Act);
    }

    [Theory]
    [InlineData("what's left on the timer")] [InlineData("What is left on my timer?")] [InlineData("what's remaining on the timer")]
    public void What_is_left_on_the_timer(string words) => Assert.Equal(InstantAct.TimersLeft, router.Match(words, null)!.Act);

    [Theory]
    [InlineData("take 2 minutes off")] [InlineData("extend the deadline 5 minutes")] [InlineData("take the day off")] [InlineData("take off")] [InlineData("take ten percent off")] [InlineData("take the first five minutes off the video")]
    [InlineData("what's left on the list")] [InlineData("what's left")] [InlineData("what's left on my plate")] [InlineData("how long do I have to wait")] [InlineData("how much time do I have before the meeting")]
    [InlineData("set a timer for a couple of days")] [InlineData("set a timer for a few minutes")] [InlineData("set a timer for a quarter")] [InlineData("set a half timer")] [InlineData("add a timer")] [InlineData("start a countdown")] [InlineData("countdown from ten")]
    [InlineData("set another 5 minute timer and open Spotify")] [InlineData("set another timer")] [InlineData("add a timer for 5 minutes to the page")] [InlineData("start a countdown for 5 minutes in Clock")] [InlineData("make a five minute video")] [InlineData("set a 5 minute timer on my phone")]
    [InlineData("extend the timer")] [InlineData("extend the timer to 5 pm")] [InlineData("extend the meeting 5 minutes")]
    public void Not_about_a_timer_or_not_sure(string words) => Assert.Null(router.Match(words, Screens.Editor()));

    [Theory]
    [InlineData("take the day off")] [InlineData("take it off")] [InlineData("take ten off")] [InlineData("take ten percent off")] [InlineData("take the first five minutes off the video")] [InlineData("how much time do I have before the meeting")] [InlineData("extend the timer")]
    public void Not_even_beside_a_running_timer(string words) { Set(20); Assert.Null(router.Match(words, Screens.Editor())); }

    // ---- moments ----

    [Theory]
    [InlineData("remind me to call mom at 530 pm", "12-23 17:30")]
    [InlineData("remind me at 1030 am to call mom", "12-24 10:30")]
    [InlineData("remind me to call mom at midnight tonight", "12-24 00:00")]
    [InlineData("remind me tonight at midnight to call mom", "12-24 00:00")]
    [InlineData("remind me to call mom in a half hour", "12-23 14:30")]
    [InlineData("remind me in a quarter of an hour to call mom", "12-23 14:15")]
    [InlineData("remind me in a couple of hours to call mom", "12-23 16:00")]
    public void Moments_of_a_reminder(string words, string at)
    {
        var step = Assert.IsType<Step.Remind>(One(words));
        Assert.Equal((at, "Call mom"), (step.At.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), step.Label));
    }

    [Theory]
    [InlineData("wake me up tomorrow at 7", "12-24 07:00")]
    [InlineData("Wake me up tomorrow at 7.", "12-24 07:00")]
    [InlineData("wake me tomorrow at seven thirty", "12-24 07:30")]
    [InlineData("wake me up at 6:45 tomorrow", "12-24 06:45")]
    [InlineData("wake me up at half past six tomorrow", "12-24 06:30")]
    [InlineData("wake me up tomorrow at 9 pm", "12-24 21:00")]
    public void Nobody_is_woken_in_the_evening(string words, string at)
    {
        var step = Assert.IsType<Step.Remind>(One(words));
        Assert.Equal((at, "Alarm"), (step.At.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), step.Label));
    }

    [Theory]
    [InlineData("wake me up at seven")] [InlineData("wake me up at 7")] [InlineData("set an alarm for tomorrow at 7")] [InlineData("wake me up tomorrow at 2")] [InlineData("wake me up tomorrow at 12")] [InlineData("wake me up tomorrow")] [InlineData("wake me up tomorrow at 7 and at 8")]
    [InlineData("wake me up tomorrow at 7 or 8")] [InlineData("wake me up every day at 7")] [InlineData("wake me up on Friday at 7")] [InlineData("wake me up tomorrow when it is light")] [InlineData("wake me up tomorrow at 7 with music")] [InlineData("wake me up tomorrow at 25")]
    [InlineData("remind me to call mom at 1360 pm")] [InlineData("remind me to call mom at 580 pm")] [InlineData("remind me to call mom at 530")] [InlineData("remind me to call mom tonight at 12")] [InlineData("remind me to call mom tomorrow night at midnight")] [InlineData("remind me to call mom in a couple of days")]
    public void A_moment_that_can_be_read_in_two_ways_is_asked_about(string words) => Assert.Null(router.Match(words, Screens.Editor()));

    [Fact]
    public void After_midnight_tomorrow_may_be_this_morning()
    {
        time.Advance(TimeSpan.FromHours(11));
        Assert.Null(One("wake me up tomorrow at 7"));
    }

    // ---- sound ----

    [Theory]
    [InlineData("turn it down to 20", 20)] [InlineData("Turn it up to 80%.", 80)] [InlineData("turn it down to twenty percent", 20)] [InlineData("set volume to half", 50)] [InlineData("set the volume to half", 50)] [InlineData("volume at half", 50)]
    [InlineData("turn the music down to 30", 30)] [InlineData("turn down the music to thirty", 30)]
    public void Levels(string words, int level) => Assert.Equal(new Step.Volume(level), One(words));

    [Theory]
    [InlineData("turn the music down", VolumeMove.Down)] [InlineData("turn down the music a bit", VolumeMove.Down)] [InlineData("turn my music up", VolumeMove.Up)] [InlineData("Turn up the music!", VolumeMove.Up)]
    public void Moves(string words, VolumeMove move) => Assert.Equal(new Step.Volume(null, move), One(words));

    [Theory]
    [InlineData("volume up 10")] [InlineData("turn the volume up by 10")] [InlineData("turn it down to 200")] [InlineData("turn it down to earth")] [InlineData("turn it down to 20 and pause")] [InlineData("turn it to 20")] [InlineData("turn the music off and on")] [InlineData("turn the music down in Spotify")]
    [InlineData("turn the music down when the call starts")] [InlineData("turn the lights down")] [InlineData("turn the font up to 20")] [InlineData("cut the volume in half")] [InlineData("turn it down by half")] [InlineData("skip")] [InlineData("next")] [InlineData("play music")] [InlineData("go to sleep")]
    public void Not_sure_about_the_sound(string words) => Assert.Null(router.Match(words, Screens.Editor()));

    [Theory]
    [InlineData("set the brightness to 80")] [InlineData("dim the screen")] [InlineData("zoom in")] [InlineData("set the font size to 12")]
    public void Right_after_something_else_that_has_a_level_it_is_that(string before)
    {
        recent.Add(before, "done", "", "");
        Assert.Null(One("turn it down to 20"));
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.NotNull(One("turn it down to 20"));
    }

    // ---- sums ----

    [Theory]
    [InlineData("20 percent off 50", "40")] [InlineData("What's 20% off 50?", "40")] [InlineData("what is 15 percent off of 80", "68")] [InlineData("2 point 5 times 4", "10")] [InlineData("What is 2 point 5 times 4?", "10")] [InlineData("what's 3 point 25 plus 1", "4.25")] [InlineData("what's 1 point five times 2", "3")]
    public void More_sums(string words, string answer) => Assert.EndsWith($" is {answer}.", Assert.IsType<Step.Say>(One(words)).Text);

    [Theory]
    [InlineData("20 percent off")] [InlineData("20 percent off the jacket")] [InlineData("120 percent off 50")] [InlineData("what's 20 percent off")] [InlineData("find 20 percent off 50 dollar shoes")] [InlineData("2 point")] [InlineData("what is point 5")]
    public void No_sums(string words) => Assert.Null(router.Match(words, Screens.Editor()));

    // ---- places ----

    [Theory]
    [InlineData("open documents")] [InlineData("open my documents")] [InlineData("Show me the documents.")]
    public void The_folder_of_documents(string words) => Assert.Equal(new Step.Open("documents"), One(words));

    [Theory]
    [InlineData("youtube cats", "youtube", "cats")] [InlineData("YouTube Taylor Swift", "youtube", "Taylor Swift")] [InlineData("Youtube how to tie a tie.", "youtube", "how to tie a tie")] [InlineData("wikipedia Marie Curie", "wikipedia", "Marie Curie")]
    public void The_site_first(string words, string site, string query) => Assert.Equal(new Step.Web(site, query), One(words));

    [Theory]
    [InlineData("youtube")] [InlineData("youtube music")] [InlineData("youtube is down")] [InlineData("youtube isn't loading")] [InlineData("youtube settings")] [InlineData("youtube this song")] [InlineData("youtube it")] [InlineData("youtube cats and play the first one")] [InlineData("youtube cats in a new tab")] [InlineData("youtube cats on the tv")]
    [InlineData("youtube full screen")] [InlineData("youtube play cats")] [InlineData("youtube link")] [InlineData("wikipedia says he was born in 1950")] [InlineData("wikipedia page")] [InlineData("youtube on the left")] [InlineData("amazon shoes")] [InlineData("youtube window")] [InlineData("youtube, then netflix")]
    [InlineData("open documents and sort them")] [InlineData("open two documents")] [InlineData("open the document")] [InlineData("open documents from last week")] [InlineData("show documents")] [InlineData("go to documents")]
    public void Not_sure_where_to(string words) => Assert.Null(router.Match(words, Screens.Editor()));

    // ---- the whole way ----

    [Fact]
    public async Task All_of_them_need_no_turn()
    {
        using var rig = new Rig(real: true);
        foreach (var words in new[] { "set a half hour timer", "extend the timer 5 minutes", "how much time do I have left", "take 2 minutes off", "wake me up tomorrow at 7", "turn the music down", "turn it down to 20", "what's 20 percent off 50", "open documents", "youtube cats", "is it possible that bluetooth is off?" }) await rig.Ask(words);
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Stage.Questions);
        Assert.Contains(new Step.Volume(20), rig.Pc.Steps);
        Assert.Contains(new Step.Web("youtube", "cats"), rig.Pc.Steps);
        Assert.Contains(new Step.System("bluetooth"), rig.Pc.Steps);
    }
}
