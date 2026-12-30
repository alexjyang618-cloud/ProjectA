using Cue.Core.Scenes;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

public class RouterTests
{
    private readonly VirtualTime time = new();
    private readonly FakeScenes scenes = new();
    private readonly RecentTalk recent;
    private readonly Router router;
    private string[] apps = ["Spotify", "Google Chrome", "Notepad", "File Explorer", "Word", "WordPad", "Excel", "OneNote", "Microsoft Teams", "Visual Studio Code", "Adobe Photoshop 2026",
        "Settings", "Calculator", "Sticky Notes", "1Password", "ChatGPT", "Steam", "Steam Support Center", "Zoom Workplace", "Obsidian", "Phone Link", "Slack"];

    public RouterTests() { recent = new RecentTalk(time); router = new Router(() => apps, scenes, recent, time); }

    private static readonly ScreenState Browser = Screens.Of("Google Chrome", "chrome.exe", 1, "News") with
    {
        Windows = [new(1, 1, "Google Chrome", "News", default, Front: true), new(2, 2, "Spotify", "Spotify", default), new(3, 3, "Slack", "general", default), new(4, 4, "Slack", "random", default), new(5, 5, "Word", "Letter", default)],
    };
    private static readonly ScreenState Plain = Screens.Editor();

    private Step? One(string words, ScreenState? screen = null) => router.Match(words, screen ?? Browser)?.Steps.SingleOrDefault();

    // ---- sound ----

    [Theory]
    [InlineData("volume forty", 40)]
    [InlineData("Volume 40.", 40)]
    [InlineData("volume to 40%", 40)]
    [InlineData("set the volume to forty five percent", 45)]
    [InlineData("Set volume at 5", 5)]
    [InlineData("turn the volume up to eighty", 80)]
    [InlineData("turn down the volume to twenty", 20)]
    [InlineData("hey, can you please set the volume to thirty please?", 30)]
    [InlineData("volume one hundred", 100)]
    [InlineData("volume zero", 0)]
    [InlineData("max volume", 100)]
    [InlineData("turn it all the way up", 100)]
    public void Volume_levels(string words, int level) => Assert.Equal(new Step.Volume(level), One(words));

    [Theory]
    [InlineData("turn it up", VolumeMove.Up)]
    [InlineData("louder", VolumeMove.Up)]
    [InlineData("turn up the volume", VolumeMove.Up)]
    [InlineData("volume up please", VolumeMove.Up)]
    [InlineData("turn it down a bit", VolumeMove.Down)]
    [InlineData("turn the sound down", VolumeMove.Down)]
    [InlineData("quieter", VolumeMove.Down)]
    [InlineData("mute", VolumeMove.Mute)]
    [InlineData("Mute.", VolumeMove.Mute)]
    [InlineData("mute the computer", VolumeMove.Mute)]
    [InlineData("unmute", VolumeMove.Unmute)]
    public void Volume_moves(string words, VolumeMove move) => Assert.Equal(new Step.Volume(null, move), One(words));

    [Theory]
    [InlineData("volume up 10")]
    [InlineData("turn the volume up by ten")]
    [InlineData("volume two hundred")]
    [InlineData("volume for tea")]
    [InlineData("turn it up in spotify")]
    [InlineData("mute the third tab")]
    [InlineData("mute sam")]
    [InlineData("turn it down and open spotify")]
    [InlineData("set the volume to forty and play some jazz")]
    public void Unsure_about_sound_goes_to_claude(string words) => Assert.Null(router.Match(words, Browser));

    [Fact]
    public void Mute_in_a_call_is_the_microphone_so_claude_decides()
    {
        Assert.Null(router.Match("mute", Screens.Of("Zoom", "zoom.exe", 1, "Zoom Meeting")));
        Assert.Null(router.Match("unmute", Browser with { Url = "https://meet.google.com/abc" }));
        Assert.Null(router.Match("mute", null));
        Assert.NotNull(router.Match("mute the pc", Screens.Of("Zoom", "zoom.exe", 1, "Zoom Meeting")));
    }

    [Theory]
    [InlineData("pause", MediaKey.Pause)]
    [InlineData("stop the music", MediaKey.Pause)]
    [InlineData("pause the video", MediaKey.Pause)]
    [InlineData("resume", MediaKey.Play)]
    [InlineData("next song", MediaKey.Next)]
    [InlineData("skip this song", MediaKey.Next)]
    [InlineData("play the next track please", MediaKey.Next)]
    [InlineData("previous song", MediaKey.Previous)]
    public void Media(string words, MediaKey key) => Assert.Equal(new Step.Media(key), One(words));

    [Theory]
    [InlineData("next")]
    [InlineData("play some jazz")]
    [InlineData("play music")]
    [InlineData("play the second video")]
    [InlineData("skip")]
    [InlineData("pause the download")]
    [InlineData("stop the timer and the music")]
    [InlineData("stop the music and the timer")]
    public void Unsure_about_media_goes_to_claude(string words) => Assert.Null(router.Match(words, Browser));

    // ---- apps and sites ----

    [Theory]
    [InlineData("open spotify", "Spotify")]
    [InlineData("Open Spotify.", "Spotify")]
    [InlineData("hey could you open spotify for me please", "Spotify")]
    [InlineData("open up excel", "Excel")]
    [InlineData("launch chrome", "Google Chrome")]
    [InlineData("open google chrome", "Google Chrome")]
    [InlineData("open word", "Word")]
    [InlineData("open one note", "OneNote")]
    [InlineData("open vs code", "Visual Studio Code")]
    [InlineData("open visual studio code", "Visual Studio Code")]
    [InlineData("open photoshop", "Adobe Photoshop 2026")]
    [InlineData("start teams", "Microsoft Teams")]
    [InlineData("open the calculator", "Calculator")]
    [InlineData("open the spotify app", "Spotify")]
    [InlineData("open one password", "1Password")]
    [InlineData("open chat gpt", "ChatGPT")]
    [InlineData("open steam", "Steam")]
    [InlineData("open zoom", "Zoom Workplace")]
    [InlineData("open file explorer", "File Explorer")]
    [InlineData("open note pad", "Notepad")]
    [InlineData("switch to obsidian", "Obsidian")]
    public void Opens_the_one_app_that_fits(string words, string app) => Assert.Equal(new Step.Open(app), One(words));

    [Theory]
    [InlineData("open settings")]
    [InlineData("open the file")]
    [InlineData("open the last file")]
    [InlineData("open my notes")]
    [InlineData("open the project")]
    [InlineData("open it")]
    [InlineData("open that link")]
    [InlineData("open photos of my dog")]
    [InlineData("open spotify and play jazz")]
    [InlineData("open spotify, then play jazz")]
    [InlineData("open chrome in a new window")]
    [InlineData("open support")]
    [InlineData("open the word document about cats")]
    [InlineData("open the second result")]
    [InlineData("go to settings")]
    [InlineData("go to downloads")]
    [InlineData("open something nice")]
    public void Unsure_about_opening_goes_to_claude(string words) => Assert.Null(router.Match(words, Plain));

    [Fact]
    public void Two_apps_that_fit_go_to_claude()
    {
        apps = ["Microsoft Teams", "Microsoft Teams (work or school)", "Paint", "Paint 3D", "Affinity Designer 2", "Affinity Photo 2"];
        Assert.Null(One("open affinity"));
        Assert.Equal(new Step.Open("Paint"), One("open paint"));
        apps = [];
        Assert.Null(One("open spotify"));
    }

    [Theory]
    [InlineData("go to youtube dot com", "https://youtube.com")]
    [InlineData("go to YouTube.com", "https://youtube.com")]
    [InlineData("go to you tube dot com", "https://youtube.com")]
    [InlineData("open example.com", "https://example.com")]
    [InlineData("go to github dot com slash microsoft", "https://github.com/microsoft")]
    [InlineData("open news.bbc.co.uk", "https://news.bbc.co.uk")]
    [InlineData("go to youtube", "https://www.youtube.com/")]
    [InlineData("open gmail", "https://mail.google.com/")]
    [InlineData("take me to google docs", "https://docs.google.com/")]
    public void Goes_to_addresses(string words, string url) => Assert.Equal(new Step.Go(url), One(words));

    [Theory]
    [InlineData("open report.pdf")]
    [InlineData("open main.rs")]
    [InlineData("go to the page about cats dot com or so")]
    [InlineData("go to youtube and play some jazz")]
    [InlineData("go to the next page")]
    public void Unsure_about_addresses_goes_to_claude(string words) => Assert.Null(router.Match(words, Browser));

    [Theory]
    [InlineData("search youtube for lo-fi", "youtube", "lo-fi")]
    [InlineData("Search YouTube for Lo-Fi beats.", "youtube", "Lo-Fi beats")]
    [InlineData("search for lo-fi beats on youtube", "youtube", "lo-fi beats")]
    [InlineData("google best pizza in Boston", "google", "best pizza in Boston")]
    [InlineData("search google for tom and jerry", "google", "tom and jerry")]
    [InlineData("search the web for apocalypse now", "google", "apocalypse now")]
    [InlineData("search youtube for the beatles", "youtube", "the beatles")]
    [InlineData("search amazon for a usb c cable please", "amazon", "a usb c cable")]
    [InlineData("look up Ada Lovelace on Wikipedia", "wikipedia", "Ada Lovelace")]
    [InlineData("find running shoes on amazon", "amazon", "running shoes")]
    public void Searches(string words, string site, string query) => Assert.Equal(new Step.Web(site, query), One(words));

    [Theory]
    [InlineData("search youtube for lo-fi and play the first one")]
    [InlineData("search youtube for lo-fi, then open the second")]
    [InlineData("search for lo-fi")]
    [InlineData("look up the weather")]
    [InlineData("search my mail for the invoice")]
    [InlineData("search this page for cats")]
    [InlineData("google it")]
    [InlineData("google this error")]
    [InlineData("search youtube for this song")]
    [InlineData("look up the author on wikipedia")]
    [InlineData("search google for cats in a new tab")]
    [InlineData("find the tax pdf on my computer")]
    [InlineData("find my notes")]
    public void Unsure_about_searches_goes_to_claude(string words) => Assert.Null(router.Match(words, Browser));

    // ---- windows, tabs, scrolling, editing ----

    [Fact]
    public void Windows()
    {
        Assert.Equal(new Step.Snap(1, Slot.Left), One("snap left"));
        Assert.Equal(new Step.Snap(1, Slot.Right), One("put this window on the right side"));
        Assert.Equal(new Step.Snap(1, Slot.Left), One("snap this to the left half of the screen"));
        Assert.Equal(new Step.Snap(2, Slot.Left), One("put spotify on the left"));
        Assert.Equal(new Step.Snap(1, Slot.Full), One("maximize"));
        Assert.Equal(new Step.Minimize(1), One("minimise this window"));
        Assert.Equal(new Step.Minimize(2), One("minimize spotify"));
        Assert.Equal(new Step.Close(1), One("close this window"));
        Assert.Equal(new Step.Close(2), One("close spotify"));
        Assert.Equal(new Step.Focus(2), One("switch to spotify"));
        Assert.Equal(new Step.Focus(3), One("go to slack"));
        Assert.Equal(new Step.System("showdesktop"), One("show the desktop"));
        Assert.Equal(new Step.System("showdesktop"), One("minimize everything"));
        // Two Slack windows: which one to close is not for a table to say.
        Assert.Null(One("close slack"));
        Assert.Null(One("close this"));
        Assert.Null(One("close everything except word"));
        Assert.Null(One("put spotify on the left and word on the right"));
        Assert.Null(router.Match("snap left", null));
        Assert.Null(router.Match("snap left", ScreenState.None));
    }

    [Fact]
    public void Tabs_only_where_there_are_tabs()
    {
        Assert.Equal(new Step.Key(["ctrl", "t"]), One("open a new tab"));
        Assert.Equal(new Step.Key(["ctrl", "w"]), One("close this tab"));
        Assert.Equal(new Step.Key(["ctrl", "tab"]), One("next tab"));
        Assert.Equal(new Step.Key(["ctrl", "shift", "tab"]), One("go to the previous tab"));
        Assert.Equal(new Step.Key(["ctrl", "shift", "t"]), One("reopen the last closed tab"));
        Assert.Equal(new Step.Key(["alt", "left"]), One("go back"));
        Assert.Equal(new Step.Key(["f5"]), One("refresh the page"));
        var ide = Screens.Of("Code", "code.exe", 1, "main.cs");
        Assert.Null(One("close this tab", ide));
        Assert.Null(One("go back", ide));
        Assert.Null(One("close all tabs"));
        Assert.Null(One("close the youtube tab"));
    }

    [Fact]
    public void Scrolling_and_more_of_it()
    {
        Assert.Null(One("more"));
        Assert.Equal(new Step.Scroll(9), One("scroll down"));
        Assert.Equal(new Step.Scroll(9), One("more"));
        Assert.Equal(new Step.Scroll(4), One("a bit more"));
        Assert.Equal(new Step.Scroll(-25), One("scroll up a lot"));
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(One("more"));
        Assert.Equal(new Step.Scroll(1, true), One("scroll to the bottom"));
        Assert.Equal(new Step.Scroll(-1, true), One("go to the top of the page"));
        Assert.Equal(new Step.Scroll(4), One("scroll down a little"));
        One("scroll down"); One("volume ten");
        Assert.Null(One("more"));
        Assert.Null(One("scroll down until you see the price"));
        Assert.Null(One("scroll down to the comments"));
    }

    [Fact]
    public void More_after_something_else_is_not_more_scrolling()
    {
        One("scroll down"); One("what does this say");
        Assert.Null(One("more"));
    }

    [Theory]
    [InlineData("cancel the timer", "timer", "", false)]
    [InlineData("cancel all my timers", "timer", "", true)]
    [InlineData("cancel my reminders", "reminder", "", true)]
    [InlineData("cancel the pasta timer", "timer", "pasta", false)]
    [InlineData("turn off the alarm", "alarm", "", false)]
    [InlineData("cancel the timer for the pasta", "timer", "pasta", false)]
    [InlineData("stop the egg timer", "timer", "egg", false)]
    [InlineData("cancel the kitchen timer", "timer", "kitchen", false)]
    public void Cancelling_timers(string words, string kind, string label, bool all) => Assert.Equal(new TimerPick(kind, label, all), router.Match(words, null)?.Timers);

    [Fact]
    public void Editing()
    {
        Assert.Equal(new Step.Key(["ctrl", "z"]), One("undo that"));
        Assert.Equal(new Step.Key(["ctrl", "c"]), One("copy that"));
        Assert.Equal(new Step.Key(["ctrl", "v"]), One("paste it here"));
        Assert.Equal(new Step.Key(["enter"]), One("press enter"));
        Assert.Equal(new Step.Key(["esc"]), One("press the escape key"));
        Assert.Null(One("copy the second paragraph"));
        Assert.Null(One("press the red button"));
        // Cue just did something: undoing that is not always Ctrl+Z.
        recent.Add("snap left", "moved", "Word", "Letter");
        Assert.Null(One("undo that"));
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.NotNull(One("undo that"));
    }

    // ---- the PC, time, answers ----

    [Fact]
    public void Machine()
    {
        Assert.Equal(new Step.System("lock"), One("lock my computer"));
        Assert.Equal(new Step.System("screenshot"), One("take a screenshot"));
        Assert.Equal(new Step.System("darkmode"), One("turn on dark mode"));
        Assert.Equal(new Step.System("lightmode"), One("turn dark mode off"));
        Assert.Equal(new Step.Brightness(50), One("set the brightness to fifty percent"));
        Assert.Equal(new Step.Brightness(70), One("brightness 70"));
        Assert.Equal(new Step.Open("settings:bluetooth"), One("open bluetooth settings"));
        Assert.Equal(new Step.Open("downloads"), One("open my downloads folder"));
        Assert.Null(One("go to sleep"));
        Assert.Null(One("lock the door"));
        Assert.Null(One("take a screenshot and send it to sam"));
        Assert.Equal(new Step.System("shutdown"), One("shut down"));
        Assert.Equal(new Step.System("restart"), One("restart the computer"));
        Assert.Null(One("open youtube settings"));
        Assert.Null(One("brighter"));
        Assert.Equal(new Step.Brightness(0, 10), One("brightness up 10"));
        Assert.Equal(new Step.Brightness(0, 20), One("turn up the brightness"));
        Assert.Equal(new Step.Brightness(0, 20), One("make the screen a bit brighter"));
        Assert.Equal(new Step.Brightness(0, -20), One("dim the screen"));
        Assert.Equal(new Step.Brightness(0, -20), One("turn the brightness down a little"));
        Assert.Equal(new Step.Open("browser"), One("open my browser"));
    }

    [Theory]
    [InlineData("set a timer for ten minutes", 600, "")]
    [InlineData("Set a timer for 10 minutes.", 600, "")]
    [InlineData("timer for ten minutes", 600, "")]
    [InlineData("ten minute timer", 600, "")]
    [InlineData("set a 10-minute timer", 600, "")]
    [InlineData("set a timer for an hour and a half", 5400, "")]
    [InlineData("set a timer for half an hour", 1800, "")]
    [InlineData("set a timer for one and a half hours", 5400, "")]
    [InlineData("timer 90 seconds", 90, "")]
    [InlineData("set a timer for 1 hour and 20 minutes", 4800, "")]
    [InlineData("set a pasta timer for eight minutes", 480, "Pasta")]
    [InlineData("set a timer for eight minutes for the pasta", 480, "Pasta")]
    [InlineData("start a 25 minute timer called focus", 1500, "Focus")]
    [InlineData("set another timer for ten minutes", 600, "")]
    [InlineData("set a kitchen timer for ten minutes", 600, "Kitchen")]
    public void Timer(string words, int seconds, string label) => Assert.Equal(new Step.Timer(TimeSpan.FromSeconds(seconds), label), One(words));

    [Theory]
    [InlineData("set a timer")]
    [InlineData("set a timer for five")]
    [InlineData("set a timer for ten minutes and play some music")]
    [InlineData("set two timers for ten minutes")]
    [InlineData("pause the timer for ten minutes and then go on")]
    [InlineData("don't set a timer for ten minutes")]
    [InlineData("set a timer for when the game starts")]
    public void Unsure_about_timers_goes_to_claude(string words) => Assert.Null(router.Match(words, Browser));

    [Theory]
    [InlineData("remind me at five to six to go home", "2026-12-23 17:55", "Go home")]
    [InlineData("remind me at 10 past four to call", "2026-12-23 16:10", "Call")]
    [InlineData("remind me at five pm to call mom", "2026-12-23 17:00", "Call mom")]
    [InlineData("Remind me to call mom at 5 p.m.", "2026-12-23 17:00", "Call mom")]
    [InlineData("remind me to call mom at five", "2026-12-23 17:00", "Call mom")]
    [InlineData("remind me in twenty minutes to check the oven", "2026-12-23 14:20", "Check the oven")]
    [InlineData("remind me to check the oven in twenty minutes", "2026-12-23 14:20", "Check the oven")]
    [InlineData("remind me tomorrow at 9 to send the invoice", "2026-12-24 09:00", "Send the invoice")]
    [InlineData("remind me to send the invoice tomorrow at nine am", "2026-12-24 09:00", "Send the invoice")]
    [InlineData("remind me at half past six to feed Tom and Jerry", "2026-12-23 18:30", "Feed Tom and Jerry")]
    [InlineData("remind me on friday at noon about the rent", "2026-12-25 12:00", "The rent")]
    [InlineData("remind me at 1 pm to call", "2026-12-24 13:00", "Call")]
    [InlineData("remind me to call mom after work at 6 pm", "2026-12-23 18:00", "Call mom after work")]
    [InlineData("remind me to take the second pill at 9 pm", "2026-12-23 21:00", "Take the second pill")]
    [InlineData("remind me to be at the airport at 11 pm", "2026-12-23 23:00", "Be at the airport")]
    [InlineData("remind me to call mom friday at 5 pm", "2026-12-25 17:00", "Call mom")]
    [InlineData("remind me at 5 pm that I have a call", "2026-12-23 17:00", "I have a call")]
    [InlineData("remind me call mom at 5 pm", "2026-12-23 17:00", "Call mom")]
    [InlineData("set an alarm for 7:15 am", "2026-12-24 07:15", "Alarm")]
    [InlineData("wake me up at seven in the morning", "2026-12-24 07:00", "Alarm")]
    public void Reminders(string words, string at, string label) => Assert.Equal(new Step.Remind(DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture), label), One(words) is Step.Remind r ? r with { In = null } : null);

    [Theory]
    [InlineData("remind me to call mom")]
    [InlineData("remind me at two to call mom")]
    [InlineData("remind me to call mom tomorrow")]
    [InlineData("remind me to leave when it rains")]
    [InlineData("remind me every day at nine to stretch")]
    [InlineData("remind me to meet sam at five in the park")]
    [InlineData("remind me at 25 to call")]
    [InlineData("remind me next week at 5 pm")]
    [InlineData("remind me to call mom next week at 5 pm")]
    [InlineData("remind me to call mom next friday at 5 pm")]
    [InlineData("remind me about the meeting at 4 pm")]
    [InlineData("remind me to pay the rent on January 5th at 9 am")]
    [InlineData("remind me to pay the rent on January 5, 2027 at 9 am")]
    [InlineData("remind me to pay the rent on january fifth at 9 am")]
    [InlineData("remind me to pay the rent on the 5th of January at 9 am")]
    [InlineData("remind me to pay the rent on the 5th at 9 am")]
    [InlineData("remind me to pay the rent on the first at 9 am")]
    [InlineData("remind me to pay the rent on 1/5 at 9 am")]
    [InlineData("remind me to call mom the day after tomorrow at 9 am")]
    [InlineData("remind me to call mom a week from friday at 3 pm")]
    [InlineData("remind me to call mom 3 days from now at 5 pm")]
    [InlineData("remind me to call mom in a couple of days at 5 pm")]
    [InlineData("remind me to call mom on wednesday at 5 pm")]
    [InlineData("remind me to call mom on monday and tuesday at 5 pm")]
    [InlineData("remind me to call mom at 9 pm and at 10 pm")]
    [InlineData("remind me to take my pills daily at 9 pm")]
    [InlineData("remind me to take my pills on weekdays at 9 pm")]
    [InlineData("remind me to water the plants on mondays at 9 am")]
    [InlineData("remind me to water the plants every two weeks at 9 am")]
    [InlineData("remind me an hour before my flight at 6 pm")]
    [InlineData("remind me that the meeting is at 4 pm")]
    [InlineData("remind me that I have a call at 10 pm")]
    [InlineData("remind me my flight leaves at 6 pm")]
    [InlineData("remind me that the rent is due tomorrow at 9 am")]
    [InlineData("remind me to leave ten minutes before the meeting at 4 pm")]
    [InlineData("wake me up at seven")]
    [InlineData("set an alarm for seven")]
    public void Unsure_about_reminders_goes_to_claude(string words) => Assert.Null(router.Match(words, Browser));

    [Theory]
    [InlineData("what time is it", "It is 2:00 PM.")]
    [InlineData("Hey, what's the time?", "It is 2:00 PM.")]
    [InlineData("what's the date today", "Today is Wednesday, December 23.")]
    [InlineData("what day is it", "Today is Wednesday, December 23.")]
    [InlineData("what's twelve times eight", "12 times 8 is 96.")]
    [InlineData("what's 15 percent of 80", "15 percent of 80 is 12.")]
    [InlineData("What is 15% of 80?", "15 percent of 80 is 12.")]
    [InlineData("12 times 8", "12 times 8 is 96.")]
    [InlineData("what's 10 minus 3 to the power of 2", "10 minus 3 to the power of 2 is 1.")]
    [InlineData("what's 3 times 2 to the power of 3", "3 times 2 to the power of 3 is 24.")]
    [InlineData("what's 2 to the power of 10", "2 to the power of 10 is 1,024.")]
    [InlineData("2 to the power of 3 plus 1", "2 to the power of 3 plus 1 is 9.")]
    [InlineData("how much is 1,200 divided by 7", "1200 divided by 7 is about 171.4286.")]
    [InlineData("what's 3 plus 4 times 2", "3 plus 4 times 2 is 11.")]
    [InlineData("what's the square root of 144", "The square root of 144 is 12.")]
    [InlineData("what scenes do I have", "You have Thesis and Deep work.")]
    [InlineData("7 x 8", "7 x 8 is 56.")]
    public void Answers(string words, string answer)
    {
        var said = Assert.IsType<Step.Say>(One(words)).Text;
        if (words.Contains("twelve")) Assert.Equal("Twelve times eight is 96.", said); else Assert.Equal(answer, said);
    }

    [Theory]
    [InlineData("what time is it in tokyo")]
    [InlineData("24/7")]
    [InlineData("what's 9 11")]
    [InlineData("what's 80 plus 20 percent")]
    [InlineData("how much is 20 dollars in euros")]
    [InlineData("what's 5 divided by 0")]
    [InlineData("what's on my calendar")]
    [InlineData("what's this")]
    [InlineData("call 555 1234")]
    [InlineData("what is the date of the meeting")]
    public void Unsure_about_answers_goes_to_claude(string words) => Assert.Null(router.Match(words, Browser));

    // ---- scenes ----

    [Fact]
    public void Scenes()
    {
        Assert.Equal(new Step.Scene(SceneAct.Open, "Thesis"), One("open my thesis scene"));
        Assert.Equal(new Step.Scene(SceneAct.Open, "Deep work"), One("open the deep-work scene"));
        Assert.Equal(new Step.Scene(SceneAct.Open, "Deep work"), One("start deep work"));
        Assert.Equal(new Step.Scene(SceneAct.Open, "Thesis"), One("set the stage for my thesis"));
        Assert.Equal(new Step.Scene(SceneAct.Save, "Deep work"), One("save this as deep work"));
        Assert.Equal(new Step.Scene(SceneAct.Save, "Taxes"), One("save this as taxes"));
        Assert.Equal(new Step.Scene(SceneAct.Save, "Taxes"), One("save this layout as taxes", Plain));
        Assert.Null(One("open my cooking scene"));
        Assert.Null(One("save this as taxes", Plain));
        // Word on the left and a browser on the right: "this" is the desktop. A new document wants a file name, also there.
        ScreenState Beside(string title) => Screens.Of("Word", "winword.exe", 5, title) with { Windows = [new(1, 5, "Word", title, new(0, 0, 960, 1040), Front: true), new(2, 6, "Google Chrome", "Sources", new(960, 0, 960, 1040)), new(3, 7, "Spotify", "Spotify", default, Minimized: true)] };
        Assert.Equal(new Step.Scene(SceneAct.Save, "Essay"), One("save this as essay", Beside("Chapter 2.docx - Word")));
        Assert.Null(One("save this as essay", Beside("Document1 - Word")));
        Assert.Null(One("save this as essay", Beside("Chapter 2.docx - Word") with { Windows = [new(1, 5, "Word", "Chapter 2.docx - Word", new(0, 0, 1920, 1040), Front: true), new(2, 6, "Google Chrome", "Sources", new(100, 0, 960, 1040))] }));
        Assert.Null(One("save this as a pdf"));
        Assert.Null(One("save this as report.docx"));
        Assert.Null(One("save this as an image"));
        Assert.Null(One("save this as it is"));
        Assert.Null(One("save this as sam's resume"));
        Assert.Null(One("delete my thesis scene"));
        // Nothing is open: said at once, not after Claude has tried.
        Assert.Equal(new Step.Say(SceneDirector.NoScene), One("that's a wrap"));
        Assert.Null(One("wrap this up"));
        Assert.Equal(new Step.Scene(SceneAct.Wrap, "Thesis"), One("wrap up my thesis"));
        Assert.Null(One("wrap up the email"));
        Assert.Equal(new Step.Scene(SceneAct.Wrap, "Thesis"), One("close my thesis scene"));
        Assert.Equal(new Step.Say(SceneDirector.NoScene), One("close the scene"));
        scenes.Current = "Thesis";
        Assert.Equal(new Step.Scene(SceneAct.Wrap, "Thesis"), One("Okay, that's a wrap for today"));
        Assert.Equal(new Step.Scene(SceneAct.Wrap, "Thesis"), One("And that's a wrap!"));
        Assert.Null(One("wrap this in a box"));
        scenes.Known = ["Spotify"];
        Assert.Equal(new Step.Open("Spotify"), One("open spotify"));
        Assert.Equal(new Step.Scene(SceneAct.Open, "Spotify"), One("open the spotify scene"));
        // Said or heard a little differently.
        scenes.Known = ["PhD thesis", "Wind down", "Work"];
        Assert.Equal(new Step.Scene(SceneAct.Open, "PhD thesis"), One("open my thesis scene"));
        Assert.Equal(new Step.Scene(SceneAct.Open, "Wind down"), One("start the wine down scene"));
        Assert.Null(One("open the notes file from my work scene"));
        Assert.Null(One("set the stage for a work trip"));
        Assert.Null(One("open the thesis"));
    }

    [Fact]
    public void Questions_about_scenes()
    {
        scenes.Notes["Thesis"] = "You were working on Chapter 2.docx."; scenes.Notes[""] = "Thesis: You were working on Chapter 2.docx.";
        foreach (var words in new[] { "what was I doing in thesis?", "what was I working on in my thesis scene", "where did I leave off with the thesis", "what was I up to in the thesis scene last time" })
            Assert.Equal(new Step.Say("You were working on Chapter 2.docx."), One(words));
        Assert.Equal(new Step.Say("Thesis: You were working on Chapter 2.docx."), One("where did I leave off?"));
        Assert.Null(One("what was I doing in the kitchen"));
        Assert.Null(One("what was I doing in deep work"));
    }

    // ---- not commands ----

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("reply that I will be there at six")]
    [InlineData("what does this error mean")]
    [InlineData("write an email to sam about friday")]
    [InlineData("click save")]
    [InlineData("type hello world")]
    [InlineData("make this paragraph shorter")]
    [InlineData("yes")]
    [InlineData("continue")]
    [InlineData("send it")]
    [InlineData("delete this")]
    [InlineData("play")]
    public void Everything_else_is_for_claude(string words)
    {
        if (words == "play") Assert.NotNull(router.Match(words, Browser)); else Assert.Null(router.Match(words, Browser));
    }

    [Theory]
    [InlineData("stop", true)]
    [InlineData("Stop!", true)]
    [InlineData("okay stop please", true)]
    [InlineData("Never mind.", true)]
    [InlineData("nevermind", true)]
    [InlineData("cancel that", true)]
    [InlineData("stop the music", false)]
    [InlineData("cancel my timer", false)]
    [InlineData("stop sharing my screen", false)]
    [InlineData("cancel the meeting", false)]
    public void Stop_words(string words, bool stop) => Assert.Equal(stop, Router.IsStop(words));

    [Theory]
    [InlineData("zoom in", "ctrl+plus")]
    [InlineData("zoom out a bit", "ctrl+-")]
    [InlineData("reset the zoom", "ctrl+0")]
    [InlineData("open a new window", "ctrl+n")]
    [InlineData("open an incognito window", "ctrl+shift+n")]
    [InlineData("go to the second tab", "ctrl+2")]
    [InlineData("switch to the last tab", "ctrl+9")]
    public void Browser_keys(string words, string keys)
    {
        Assert.Equal(new Step.Key(keys.Split('+')), One(words));
        Assert.Null(One(words, Plain));
    }

    [Fact]
    public void Save_is_for_editors()
    {
        Assert.Equal(new Step.Key(["ctrl", "s"]), One("save this", Plain));
        Assert.Equal(new Step.Key(["ctrl", "s"]), One("Save the document.", Plain));
        // On a web page it may be a recipe, a post or a file.
        Assert.Null(One("save this"));
        Assert.Null(router.Match("save it", null));
    }

    [Fact]
    public void Copy_that_means_the_selection_when_there_is_one()
    {
        recent.Add("what is this about", "said: trees", "", "", "Trees.");
        Assert.Equal(new Step.Copy("Trees."), One("copy that"));
        Assert.Null(router.Match("copy that", null));
        Assert.NotNull(router.Match("copy", null));
        Assert.Equal(new Step.Key(["ctrl", "c"]), One("copy that", Browser with { Selection = "words" }));
        Assert.Equal(new Step.Key(["ctrl", "c"]), One("copy"));
        recent.Add("volume up", "volume is 40%", "", "");
        Assert.Equal(new Step.Key(["ctrl", "c"]), One("copy that"));
    }

    [Theory]
    [InlineData("no, the other one", true)]
    [InlineData("Actually, make it six.", true)]
    [InlineData("tell Mia instead", true)]
    [InlineData("I meant the blue one", true)]
    [InlineData("and open my calendar", false)]
    [InlineData("now archive it", false)]
    [InlineData("note that down", false)]
    public void Corrections(string words, bool replaces) => Assert.Equal(replaces, Router.Replaces(words));

    [Fact]
    public void A_correction_can_be_a_plain_command()
    {
        Assert.Equal(new Step.Volume(10), One("No, volume ten."));
        Assert.Equal(new Step.Open("Word"), One("Oh no, sorry, open Word."));
        Assert.Equal(new Step.Media(MediaKey.Next), One("actually next song"));
        Assert.Null(One("no more"));
        Assert.Null(One("no"));
    }

    [Theory]
    [InlineData("okay", true)]
    [InlineData("Thanks, Cue.", true)]
    [InlineData("that's all", true)]
    [InlineData("okay open spotify", false)]
    [InlineData("thank Sam for the flowers", false)]
    [InlineData("yes", false)]
    [InlineData("sure", false)]
    public void Nods(string words, bool nod) => Assert.Equal(nod, Router.IsNod(words));

    [Theory]
    [InlineData("yes", true)]
    [InlineData("Yes, please.", true)]
    [InlineData("yeah go ahead", true)]
    [InlineData("OK do it", true)]
    [InlineData("send it", true)]
    [InlineData("no", false)]
    [InlineData("No, don't do that!", false)]
    [InlineData("don't", false)]
    [InlineData("cancel", false)]
    [InlineData("yes but later", null)]
    [InlineData("yes and delete the old one", null)]
    [InlineData("I don't know", null)]
    [InlineData("what does it say", null)]
    public void Yes_or_no(string words, bool? answer) => Assert.Equal(answer, Router.YesOrNo(words));
}
