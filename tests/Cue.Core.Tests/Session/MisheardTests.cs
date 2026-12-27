using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Session;

/// <summary>"Close via" while Dia is open, and "my browser". The second half of each list is the one that matters: a window that was not named must never close.</summary>
public class MisheardTests
{
    private readonly VirtualTime time = new();
    private readonly DataFolders folders;
    private readonly NameBook book;
    private readonly Router router;
    private string? browser = "dia.exe";
    private string[] apps = ["Dia", "Spotify", "Google Chrome", "Notepad", "File Explorer", "Word", "Excel", "Microsoft Teams", "Visual Studio Code", "Slack", "Discord", "Zotero 7", "Obsidian", "Zoom Workplace",
        "Settings", "Calculator", "Photos", "Mail", "Paint", "Microsoft Store", "Event Viewer", "ODBC Data Sources (64-bit)", "Claude", "Steam", "Notion"];

    public MisheardTests()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
        folders = new DataFolders(folder, folder);
        book = new NameBook(folders, time);
        router = new Router(() => apps, new FakeScenes(), new RecentTalk(time), time, book, () => browser);
    }

    private static OpenWindow W(int n, string app, string exe, string title = "A page", bool front = false, bool web = false) => new(n, n, app, title, default, Front: front, Exe: exe, WebApp: web);
    private static ScreenState On(params OpenWindow[] windows) => Screens.Of(windows[0].App, windows[0].Exe, 1, windows[0].Title) with { Windows = windows };

    private static readonly OpenWindow Notepad = W(1, "Notepad", "notepad.exe", "notes.txt - Notepad", true), Dia = W(2, "Dia", "dia.exe", "Budget - Dia"), Spotify = W(3, "Spotify", "spotify.exe", "Spotify");
    private static readonly ScreenState Usual = On(Notepad, Dia, Spotify);

    // ---- which name was meant ----

    [Theory]
    [InlineData("Close via.", "via", "Close Dia")] [InlineData("close view", "view", "Close Dia")] [InlineData("quit deal", "deal", "Quit Dia")] [InlineData("close DM", "dm", "Close Dia")]
    [InlineData("minimize data", "data", "Minimize Dia")] [InlineData("maximise theater", "theater", "Maximise Dia")] [InlineData("open via please", "via", "Open Dia")] [InlineData("open up data", "data", "Open up Dia")]
    [InlineData("switch to deal", "deal", "Switch to Dia")] [InlineData("focus via", "via", "Focus Dia")] [InlineData("put via on the left", "via", "Put Dia on the left")]
    [InlineData("move view to the right half of the screen", "view", "Move Dia to the right half of the screen")] [InlineData("close the via", null, null)] [InlineData("close via window", "via", "Close Dia window")]
    [InlineData("close dya", "dya", "Close Dia")] [InlineData("close spotted fly", null, null)] [InlineData("close spotifly", "spotifly", "Close Spotify")] [InlineData("open discard", "discard", "Open Discord")]
    [InlineData("open zotaro", "zotaro", "Open Zotero 7")] [InlineData("open zum", "zum", "Open Zoom Workplace")]
    public void Asks_about_the_one_that_is_near(string words, string? heard, string? meant)
    {
        var slip = router.Misheard(words, Usual);
        Assert.Equal((heard, meant), (slip?.Heard, slip?.Words));
        if (slip is not null) { Assert.False(slip.Sure); Assert.Null(router.Match(words, Usual)); }
    }

    [Theory]
    // Not the name of an app at all, or more than one.
    [InlineData("close it")] [InlineData("close all")] [InlineData("close everything")] [InlineData("close the deal")] [InlineData("close this view")] [InlineData("close the door")] [InlineData("close tab")] [InlineData("close my data")]
    [InlineData("close the other tabs")] [InlineData("open the data")] [InlineData("open a deal")] [InlineData("close via and spotify")] [InlineData("open file")] [InlineData("open notes")] [InlineData("open 3")] [InlineData("open mail 2")]
    // Somewhere else in a sentence, or where a place in a page is meant.
    [InlineData("go to data")] [InlineData("show me the data")] [InlineData("show me deals")] [InlineData("search for data")] [InlineData("send it via mail")] [InlineData("type via")] [InlineData("what is a deal")] [InlineData("click view")]
    [InlineData("open via rail dot com")] [InlineData("close via then open word")] [InlineData("tell sam the deal is off")] [InlineData("put the data on the left")] [InlineData("put the data in the sheet")] [InlineData("save this as data")]
    // Heard right: an app, a window, a scene, a folder, a site, a page of the settings.
    [InlineData("close dia")] [InlineData("open spotify")] [InlineData("open thesis")] [InlineData("open downloads")] [InlineData("open youtube")] [InlineData("open bluetooth")] [InlineData("open studio")] [InlineData("open viewer")]
    // Words that are near to nothing here.
    [InlineData("close banana")] [InlineData("open garage")] [InlineData("close firefox")] [InlineData("open door")] [InlineData("open day")] [InlineData("close main")] [InlineData("open story")] [InlineData("open print")] [InlineData("open words")]
    // An app that is not open cannot be closed.
    [InlineData("close slick")] [InlineData("close discard")] [InlineData("close zum")] [InlineData("minimize zotaro")]
    [InlineData("")] [InlineData("close")] [InlineData("open")]
    public void Leaves_alone(string words) => Assert.Null(router.Misheard(words, Usual));

    [Fact]
    public void A_word_that_is_in_sight_was_heard_right()
    {
        Assert.Null(router.Misheard("close data", On(Notepad, Dia, W(3, "Excel", "excel.exe", "data.xlsx - Excel"))));
        Assert.NotNull(router.Misheard("close data", On(Notepad, Dia, W(3, "Excel", "excel.exe", "data for may.xlsx - Excel"))));
        var sheet = Usual with { Controls = [new(1, "tab", "Data", default), new(2, "menuitem", "View", default)] };
        Assert.Null(router.Misheard("switch to data", sheet));
        Assert.Null(router.Misheard("open view", sheet));
        Assert.NotNull(router.Misheard("close view", sheet));                                   // nobody closes a menu
        Assert.Null(router.Misheard("close data", On(Dia with { Front = true }) with { Controls = [new(1, "tab", "Data", default)] }));   // but a tab of the browser
    }

    [Fact]
    public void Nothing_is_asked_when_it_is_not_known_what_is_there()
    {
        Assert.Null(router.Misheard("close via", null));
        Assert.Null(router.Misheard("close via", ScreenState.None));
        apps = [];
        Assert.Null(router.Misheard("close via", Usual));
        Assert.Null(new Router(() => ["Dia"], null, new RecentTalk(time), time).Misheard("close via", Usual));
    }

    [Fact]
    public void A_real_app_of_that_name_is_never_taken_for_another()
    {
        book.Yes("via", "Dia"); book.Yes("via", "Dia");
        Assert.True(router.Misheard("close via", Usual)!.Sure);
        apps = [.. apps, "Via"];
        Assert.Null(router.Misheard("close via", Usual));
        apps = [.. apps[..^1], "Via Transit"];
        Assert.Null(router.Misheard("open via", Usual));
        Assert.Null(router.Misheard("close via", On(Notepad, Dia, W(3, "VIA", "via.exe"))));
    }

    [Fact]
    public void Two_that_are_near_are_no_answer()
    {
        apps = [.. apps, "Slick", "Slock"];
        Assert.Null(router.Misheard("open slyck", Usual));
    }

    [Fact]
    public void A_pair_counts_only_for_what_can_be_meant_now()
    {
        book.Yes("via", "Dia"); book.Yes("via", "Dia");
        Assert.Null(router.Misheard("close via", On(Notepad, Spotify)));
        Assert.Equal("Open Dia", router.Misheard("open via", On(Notepad, Spotify))!.Words);
        apps = ["Spotify"];
        Assert.Null(router.Misheard("open via", On(Notepad, Spotify)));
        // Nothing else in a sentence changes for it.
        Assert.Null(router.Misheard("send it via slack", Usual)); Assert.Null(router.Misheard("go to via", Usual)); Assert.Null(router.Misheard("close the via", Usual));
    }

    /// <summary>A rough check of the rule itself: of the common words, how many would bring up a question about these apps.</summary>
    [Fact]
    public void Few_ordinary_words_are_near_to_an_app()
    {
        string[] common = ["account", "address", "album", "alarm", "article", "bank", "bill", "blog", "book", "box", "budget", "button", "card", "cart", "case", "channel", "class", "comment", "contract", "course", "deck", "design", "desk", "diagram", "dialog",
            "diary", "dictionary", "draft", "drawer", "drive", "event", "family", "flight", "form", "game", "graph", "group", "home", "house", "image", "invoice", "job", "keyboard", "letter", "library", "list", "log", "map", "meeting", "memo", "money", "movie", "news", "number",
            "order", "panel", "paper", "phone", "plan", "player", "playlist", "podcast", "post", "print", "profile", "radio", "recipe", "resume", "road", "room", "school", "screen", "search", "sheet", "shop", "sign", "slide", "space", "stage", "start", "story", "study",
            "table", "task", "team", "test", "text", "thread", "ticket", "time", "today", "todo", "tool", "travel", "trip", "video", "wallet", "water", "week", "work", "world", "year"];
        Assert.Equal([], common.Where(w => router.Misheard("open " + w, Usual) is not null));
    }

    [Theory]
    [InlineData("via", "dia", true)] [InlineData("theater", "dia", true)] [InlineData("dear", "dia", false)] [InlineData("dia", "dia", false)] [InlineData("d", "dia", false)] [InlineData("x", "vlc", false)] [InlineData("main", "mail", false)] [InlineData("teens", "teams", false)] [InlineData("story", "store", false)] [InlineData("discard", "discord", true)]
    [InlineData("obsidium", "obsidian", true)] [InlineData("notepad", "notion", false)] [InlineData("day", "dia", false)]
    public void Near(string heard, string name, bool near) => Assert.Equal(near, NearSound.Near(heard, name));

    // ---- what is remembered ----

    [Fact]
    public void The_second_yes_makes_a_pair_sure_and_it_is_kept()
    {
        var told = 0;
        book.Changed += () => told++;
        book.Yes("via", "Dia");
        Assert.False(router.Misheard("close via", Usual)!.Sure);
        book.Yes("Via", "Dia");
        Assert.True(router.Misheard("open via", Usual)!.Sure);
        Assert.False(router.Misheard("close deal", Usual)!.Sure);
        Assert.Equal(2, told);
        var again = new NameBook(folders, time);
        Assert.Equal(("Dia", 2), (again.Of("VIA")!.Meant, again.Of("via")!.Times));
        again.Remove(again.All.Single());
        Assert.Empty(new NameBook(folders, time).All);
    }

    [Fact]
    public void A_no_holds_until_cue_starts_again_and_takes_a_yes_back()
    {
        book.Yes("via", "Dia");
        book.No("via", "Dia");
        Assert.Empty(book.All);
        Assert.Null(router.Misheard("close via", Usual));
        Assert.Null(router.Misheard("open via", Usual));
        Assert.NotNull(router.Misheard("close deal", Usual));
        Assert.False(new NameBook(folders, time).Refused("via", "Dia"));
    }

    [Fact]
    public void Another_meaning_takes_the_place_of_the_first()
    {
        book.Yes("slick", "Slack"); book.Yes("slick", "Slack"); book.Yes("slick", "Slic3r");
        Assert.Equal(("Slic3r", 1), (book.All.Single().Meant, book.All.Single().Times));
        book.Yes("", "Dia"); book.Yes("x", " ");
        Assert.Single(book.All);
        for (var i = 0; i < NameBook.Most + 5; i++) book.Yes("word" + i, "Dia");
        Assert.Equal(NameBook.Most, book.All.Count);
    }

    [Theory]
    [InlineData("[{\"heard\":null,\"meant\":null}]")] [InlineData("nonsense")] [InlineData("[{\"heard\":\"via\",\"meant\":\"Dia\",\"times\":0}]")] [InlineData("[null,{\"meant\":\"Dia\",\"times\":4}]")]
    public void A_broken_file_is_an_empty_one(string text)
    {
        Directory.CreateDirectory(folders.Roaming);
        File.WriteAllText(Path.Combine(folders.Roaming, "names.json"), text);
        Assert.Empty(new NameBook(folders, time).All);
    }

    [Theory]
    [InlineData("forget that via is Dia", true)] [InlineData("forget that Dia is via", true)] [InlineData("forget via means Dia", true)] [InlineData("forget that via is via", true)]
    [InlineData("forget that my car is a golf", false)] [InlineData("forget that Dia is my browser", false)] [InlineData("forget that deal is Dia", false)] [InlineData("forget what you did", false)]
    public void Forgetting_a_pair_by_word(string words, bool pair)
    {
        book.Yes("via", "Dia");
        Assert.Equal(pair, router.Match(words, Usual)?.Act == InstantAct.ForgetName);
        Assert.Single(book.All);               // finding a rule changes nothing
    }

    // ---- my browser ----

    private Step? One(string words, params OpenWindow[] windows) => router.Match(words, On(windows))?.Steps.Single();
    private static readonly OpenWindow Chrome = W(2, "Google Chrome", "chrome.exe"), Dia3 = W(3, "Dia", "dia.exe");

    [Theory]
    [InlineData("close my browser")] [InlineData("quit the browser")] [InlineData("close browser")] [InlineData("close my web browser window")] [InlineData("close the default browser")]
    public void The_one_browser_closes(string words) => Assert.Equal(new Step.Close(2), One(words, Notepad, Dia, Spotify));

    [Fact]
    public void The_browser_moves_and_comes_forward()
    {
        Assert.Equal(new Step.Minimize(2), One("minimise the browser", Notepad, Dia));
        Assert.Equal(new Step.Snap(2, Slot.Full), One("maximize my browser", Notepad, Dia));
        Assert.Equal(new Step.Snap(2, Slot.Left), One("put my browser on the left", Notepad, Dia));
        Assert.Equal(new Step.Snap(2, Slot.Right), One("move the browser to the right side of the screen", Notepad, Dia));
        Assert.Equal(new Step.Focus(2), One("switch to my browser", Notepad, Dia));
        Assert.Equal(new Step.Focus(2), One("go to the browser", Notepad, Dia));
        Assert.Equal(new Step.Open("browser"), One("open my browser", Notepad, Dia));
        Assert.Equal(new Step.Snap(2, Slot.Full), One("maximise dia", Notepad, Dia));
    }

    [Fact]
    public void Of_several_browsers_the_one_in_front_or_last_used()
    {
        Assert.Equal(new Step.Minimize(2), One("minimize my browser", Notepad, Chrome, Dia3));
        Assert.Equal(new Step.Focus(2), One("focus my browser", Notepad, Chrome, Dia3));
        // In front, so there is no doubt which one.
        Assert.Equal(new Step.Close(1), One("close my browser", Chrome with { N = 1, Front = true }, Dia3));
        Assert.Equal(new Step.Close(1), One("close this browser", Chrome with { N = 1, Front = true }, Dia3));
        Assert.Equal(new Step.Close(3), One("close my default browser", Chrome with { N = 1, Front = true }, Dia3));
        // Nobody switches to what is in front.
        Assert.Equal(new Step.Focus(3), One("switch to my browser", Chrome with { N = 1, Front = true }, W(2, "Microsoft Edge", "msedge.exe"), Dia3));
        browser = null;
        Assert.Equal(new Step.Focus(2), One("switch to my browser", Chrome with { N = 1, Front = true }, W(2, "Microsoft Edge", "msedge.exe"), Dia3));
    }

    [Fact]
    public void Closing_leaves_every_doubt_to_claude()
    {
        Assert.Null(One("close my browser", Notepad, Chrome, Dia3));                          // the last used is not the owner's usual one
        Assert.Equal(new Step.Close(2), One("close my browser", Notepad, Dia, W(3, "Google Chrome", "chrome.exe")));
        Assert.Null(One("close my browser", Notepad, Dia, Dia3));                             // two windows of it
        Assert.Null(One("close this browser", Notepad, Dia));                                 // "this" is Notepad
        Assert.Null(One("close the browser tab", Notepad, Dia));
        Assert.Null(One("close my browsers", Notepad, Dia)); Assert.Null(One("close all browser windows", Notepad, Dia)); Assert.Null(One("close my browser and spotify", Notepad, Dia));
        Assert.Null(One("close the browser history", Notepad, Dia)); Assert.Null(One("close the file browser", Notepad, Dia));
        browser = null;
        Assert.Null(One("close my browser", Notepad, Dia, W(3, "Google Chrome", "chrome.exe")));
        Assert.Null(One("close the default browser", Notepad, Dia));
        Assert.Null(router.Match("close my browser", null));
        Assert.Null(router.Match("close my browser", ScreenState.None));
    }

    [Fact]
    public void Without_a_browser_it_says_so()
    {
        Assert.Equal(new Step.Say("No browser is open."), One("close my browser", Notepad, Spotify));
        Assert.Equal(new Step.Say("No browser is open."), One("put my browser on the left", Notepad, Spotify));
        Assert.Equal(new Step.Open("browser"), One("switch to my browser", Notepad, Spotify)); Assert.Equal(new Step.Open("browser"), One("focus my browser", Notepad, Spotify));
        Assert.Equal(new Step.Say("Your default browser is not open."), One("close my default browser", Notepad, Chrome));
        // A site installed as an app is not the browser, and a window that hides its program may be one.
        Assert.Equal(new Step.Say("No browser is open."), One("close my browser", Notepad, Chrome with { WebApp = true }));
        Assert.Null(One("close my browser", Notepad, W(2, "Something", "")));
    }

    // ---- the whole way ----

    private static Rig WithDia()
    {
        var rig = new Rig();
        rig.Pc.Apps = ["Dia", "Spotify", "Notepad", "Word"];
        rig.Pc.Screen = Usual;
        return rig;
    }

    private static async Task Said(Rig rig, string words)
    {
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Asking });
    }

    [Fact]
    public async Task Yes_does_what_was_asked_and_the_third_time_nobody_is_asked()
    {
        using var rig = WithDia();
        for (var i = 1; i <= 2; i++)
        {
            await Said(rig, "close via");
            Assert.Equal((true, "Did you mean Dia?"), (rig.Stage.Now.YesNo, rig.Stage.Now.Line));
            Assert.Equal(i - 1, rig.Pc.Steps.Count);
            // The windows have another order by the time of the answer.
            rig.Pc.Screen = On(Notepad, Spotify with { N = 2 }, Dia with { N = 3 });
            rig.Speak("yes");
            await rig.Until(() => rig.Pc.Steps.Count == i && !rig.Conductor.Busy);
            Assert.Equal(Dia.Handle, rig.Pc.Did.Last().Seen.Windows.Single(w => w.N == ((Step.Close)rig.Pc.Steps[^1]).Window).Handle);
            rig.Pc.Screen = Usual;
            rig.Time.Advance(TimeSpan.FromSeconds(30));
        }
        await rig.Ask2("open via");
        Assert.Equal(new Step.Open("Dia"), rig.Pc.Steps[^1]);
        Assert.Equal(2, rig.Stage.Questions.Count);
        Assert.Empty(rig.Brain.Begun);
        rig.Speak("forget that Dia is via");
        await rig.Until(() => rig.Stage.Now.Line.StartsWith("Okay. When I hear"));
        Assert.Empty(rig.Conductor.Names.All);
    }

    [Fact]
    public async Task No_closes_nothing_and_is_not_asked_again()
    {
        using var rig = WithDia();
        await Said(rig, "close via");
        rig.Speak("no");
        await rig.Until(() => rig.Stage.Now.Line == "Okay, I left it." && !rig.Conductor.Busy);
        rig.Brain.Then(new Step.Say("Nothing is called via."));
        rig.Speak("close via");
        await rig.Until(() => rig.Stage.Now.Line == "Nothing is called via." && !rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Steps);
        Assert.Single(rig.Stage.Questions);
        Assert.Equal("close via", rig.Prompt.Turns[0].Request);
    }

    [Theory]
    [InlineData("esc")] [InlineData("silence")] [InlineData("other")]
    public async Task Anything_but_a_yes_closes_nothing(string how)
    {
        using var rig = WithDia();
        await Said(rig, "close via");
        switch (how)
        {
            case "esc": rig.Keys.Esc(); break;
            case "silence": rig.Time.Advance(TimeSpan.FromMinutes(20)); break;
            default: rig.Speak("volume forty"); break;
        }
        if (how == "other") { await rig.Until(() => rig.Stage.Toasts.Count + rig.Pc.Steps.Count > 0); rig.Keys.Esc(); }
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.DoesNotContain(rig.Pc.Steps, s => s is Step.Close);
        Assert.Empty(rig.Conductor.Names.All);
    }

    [Fact]
    public async Task With_two_windows_of_it_claude_gets_the_right_name()
    {
        using var rig = WithDia();
        rig.Pc.Screen = On(Notepad, Dia, Dia3);
        rig.Brain.Then(new Step.Say("Which one?"));
        await Said(rig, "close via");
        rig.Stage.Yes.SetResult(true);
        await rig.Until(() => rig.Prompt.Turns.Count == 1 && !rig.Conductor.Busy);
        Assert.Equal("Close Dia", rig.Prompt.Turns[0].Request);
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task The_window_that_is_gone_by_the_time_of_the_yes_takes_no_other_with_it()
    {
        using var rig = WithDia();
        await Said(rig, "close via");
        rig.Pc.Screen = On(Notepad, Spotify with { N = 2 });
        rig.Brain.Then(new Step.Say("Dia is not open."));
        rig.Speak("yes");
        await rig.Until(() => rig.Prompt.Turns.Count == 1 && !rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Steps);
    }
}

internal static class MisheardRig
{
    /// <summary>Like Ask, for a request that is written down with another name than the one it was said with.</summary>
    public static async Task Ask2(this Rig rig, string words)
    {
        var before = rig.Conductor.Recent.All.Count;
        rig.Speak(words);
        await rig.Until(() => !rig.Conductor.Busy && rig.Conductor.Recent.All.Count > before);
    }
}
