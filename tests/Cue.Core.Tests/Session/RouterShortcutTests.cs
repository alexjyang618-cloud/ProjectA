using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Keys that mean something only in one kind of program, the keys of Windows itself, and several programs in one sentence.</summary>
public class RouterShortcutTests
{
    private readonly VirtualTime time = new();
    private string[] apps = ["Spotify", "Notion", "Google Chrome", "Slack", "Outlook", "File Explorer", "Google Play Games", "Notepad", "Word", "Excel", "Clock"];
    private readonly Router router;
    public RouterShortcutTests() => router = new Router(() => apps, new FakeScenes(), new RecentTalk(time), time);

    private static readonly ScreenState Browser = Screens.Of("Google Chrome", "chrome.exe", 1, "News - Google Chrome", ("link", "World"), ("button", "Menu")) with { Url = "https://news.example/today" };
    private static readonly ScreenState Edge = Browser with { App = "Microsoft Edge", Exe = "msedge.exe" }, Arc = Browser with { App = "Arc", Exe = "arc.exe" };
    private static readonly ScreenState Files = Screens.Of("File Explorer", "explorer.exe", 7, "Reports", ("listitem", "Report.docx")), Desktop = Screens.Of("File Explorer", "explorer.exe", 9, "Desktop");
    private static readonly ScreenState Word = Screens.Of("Word", "winword.exe", 5, "Letter.docx - Word"), Mail = Screens.Of("Outlook", "outlook.exe", 6, "Inbox - Outlook"), Code = Screens.Of("Visual Studio Code", "code.exe", 8, "a.cs");

    private string? Keys(string words, ScreenState screen) => router.Match(words, screen)?.Steps.SingleOrDefault() is Step.Key k ? string.Join('+', k.Keys) : null;
    private static string K(string keys) => string.Join('+', KeyNames.Parse(keys)!);

    [Theory]
    [InlineData("find on page", "ctrl+f")] [InlineData("Find on this page.", "ctrl+f")] [InlineData("open the find bar", "ctrl+f")]
    [InlineData("print", "ctrl+p")] [InlineData("Print this.", "ctrl+p")] [InlineData("print this page", "ctrl+p")] [InlineData("could you print the page please", "ctrl+p")]
    [InlineData("full screen", "f11")] [InlineData("go fullscreen", "f11")] [InlineData("make it full screen", "f11")]
    [InlineData("focus the address bar", "ctrl+l")] [InlineData("go to the address bar", "ctrl+l")] [InlineData("click the address bar", "ctrl+l")]
    [InlineData("open history", "ctrl+h")] [InlineData("show my browsing history", "ctrl+h")] [InlineData("open my browser history", "ctrl+h")]
    [InlineData("open browser downloads", "ctrl+j")] [InlineData("open the downloads page", "ctrl+j")] [InlineData("show chrome downloads", "ctrl+j")]
    [InlineData("bookmark this", "ctrl+d")] [InlineData("Bookmark this page.", "ctrl+d")] [InlineData("add this page to my bookmarks", "ctrl+d")]
    public void In_a_browser(string words, string keys)
    {
        Assert.Equal(K(keys), Keys(words, Browser));
        Assert.Null(router.Match(words, Mail));
        Assert.Null(router.Match(words, Code));
        Assert.Null(router.Match(words, null));
        Assert.Null(router.Match(words, Browser with { Blocked = true }));
    }

    [Fact]
    public void Only_where_the_key_does_that()
    {
        Assert.Equal(K("ctrl+shift+k"), Keys("duplicate this tab", Edge));
        Assert.Null(Keys("duplicate this tab", Browser));
        foreach (var words in new[] { "open history", "open browser downloads", "bookmark this" }) Assert.Null(Keys(words, Arc));
        Assert.Equal(K("ctrl+f"), Keys("find on page", Arc));
        Assert.Equal(K("ctrl+p"), Keys("print this", Word));
        Assert.Null(Keys("full screen", Word));
        // A player has a full screen of its own, and a page can have a history.
        Assert.Null(Keys("full screen", Browser with { Url = "https://www.youtube.com/watch?v=abc" }));
        Assert.Null(Keys("full screen", Browser with { Controls = [new Control(1, "button", "Full screen (f)", default)] }));
        Assert.Null(Keys("open history", Browser with { Controls = [new Control(1, "link", "Order history", default)] }));
        Assert.NotNull(Keys("open browser history", Browser with { Controls = [new Control(1, "link", "Order history", default)] }));
        // The folder, as ever.
        foreach (var on in new[] { Browser, Edge, Word, Files }) Assert.Equal(new Step.Open("downloads"), router.Match("open downloads", on)!.Steps.Single());
    }

    [Theory]
    [InlineData("switch windows", "alt+tab")] [InlineData("Switch window.", null)] [InlineData("alt tab", "alt+tab")] [InlineData("switch to the last window", "alt+tab")] [InlineData("go back to the previous window", "alt+tab")]
    [InlineData("task view", "win+tab")] [InlineData("open task view", "win+tab")] [InlineData("show all windows", "win+tab")] [InlineData("show me all my open windows", "win+tab")]
    [InlineData("open the start menu", "win")] [InlineData("start menu", "win")] [InlineData("open the notification center", "win+n")] [InlineData("open quick settings", "win+a")] [InlineData("open the emoji picker", "win+.")] [InlineData("show emojis", "win+.")]
    [InlineData("open clipboard history", "win+v")] [InlineData("clipboard history", "win+v")] [InlineData("open task manager", "ctrl+shift+esc")] [InlineData("open a new file explorer window", "win+e")]
    public void Of_windows(string words, string? keys)
    {
        foreach (var on in new[] { Browser, Files, Word }) Assert.Equal(keys is null ? null : K(keys), Keys(words, on));
    }

    [Fact]
    public void A_program_that_is_there_is_opened_as_one()
    {
        Assert.Equal(new Step.Open("File Explorer"), router.Match("open file explorer", Browser)!.Steps.Single());
        Assert.Equal(new Step.Open("File Explorer"), router.Match("file explorer", Browser)!.Steps.Single());
        apps = ["Task Manager"];
        Assert.Equal(new Step.Open("Task Manager"), router.Match("open the task manager", Browser)!.Steps.Single());
        Assert.Equal(K("win+e"), Keys("open file explorer", Browser));
    }

    [Theory]
    [InlineData("new folder", "ctrl+shift+n")] [InlineData("Make a new folder.", "ctrl+shift+n")] [InlineData("create a folder", "ctrl+shift+n")] [InlineData("rename this", "f2")] [InlineData("rename the file", "f2")]
    [InlineData("go up", "alt+up")] [InlineData("go up one folder", "alt+up")] [InlineData("up a level", "alt+up")] [InlineData("refresh", "f5")] [InlineData("refresh the folder", "f5")]
    public void In_a_folder(string words, string? keys)
    {
        Assert.Equal(keys is null ? null : K(keys), Keys(words, Files));
        Assert.Null(Keys(words, Word));
        if (keys is "alt+up" or "f5") Assert.Null(Keys(words, Desktop));
    }

    [Theory]
    // Something more than the key does, or something else.
    [InlineData("find the price on the page")] [InlineData("find on the page where it says total")] [InlineData("search the page for prices")] [InlineData("print two copies")] [InlineData("print this in color")] [InlineData("print the first page")] [InlineData("print the tax form")] [InlineData("print it and close the tab")] [InlineData("print this as a pdf")]
    [InlineData("print this twice")] [InlineData("print the letter")] [InlineData("full screen the video")] [InlineData("exit full screen")] [InlineData("leave full screen")] [InlineData("take a full screen screenshot")] [InlineData("type example in the address bar")] [InlineData("copy the address bar")]
    [InlineData("clear my history")] [InlineData("delete my browsing history")] [InlineData("open the history book")] [InlineData("open my order history")] [InlineData("find it in my history")] [InlineData("history")] [InlineData("clear my downloads")] [InlineData("open the last download")] [InlineData("open downloads and sort them")]
    [InlineData("open my bookmarks")] [InlineData("bookmark all tabs")] [InlineData("bookmark this in the work folder")] [InlineData("remove this bookmark")] [InlineData("remember this page")] [InlineData("close all tabs")] [InlineData("close the other tabs")] [InlineData("duplicate this")] [InlineData("duplicate this page in word")]
    [InlineData("switch to the other window")] [InlineData("switch windows and paste")] [InlineData("switch to the second window")] [InlineData("close all windows")] [InlineData("switch to windows")] [InlineData("open start")] [InlineData("start")] [InlineData("open the tools menu")] [InlineData("what's in the start menu")]
    [InlineData("read my notifications")] [InlineData("open notifications")] [InlineData("clear all notifications")] [InlineData("any notifications")] [InlineData("send a smile emoji")] [InlineData("add an emoji")] [InlineData("clear the clipboard")] [InlineData("clear clipboard history")] [InlineData("what's on my clipboard")]
    [InlineData("kill it in task manager")] [InlineData("open task manager and close Chrome")]
    public void Not_a_key(string words) { Assert.Null(router.Match(words, Browser)); Assert.Null(Keys(words, Files)); }

    [Theory]
    [InlineData("new folder called taxes")] [InlineData("make a folder for each month")] [InlineData("create a folder named taxes on the desktop")] [InlineData("rename the file to budget")] [InlineData("rename this to budget")] [InlineData("rename all files")] [InlineData("rename report")] [InlineData("go up two folders")] [InlineData("go up a bit")] [InlineData("go up to the top folder and refresh")]
    [InlineData("move this to a new folder")] [InlineData("open the new folder")] [InlineData("delete this folder")] [InlineData("refresh my memory")]
    public void Not_a_key_in_a_folder(string words) => Assert.Null(router.Match(words, Files));

    // ---- several programs ----

    [Theory]
    [InlineData("Open Spotify and Notion", "Spotify|Notion")] [InlineData("open Chrome, Slack and Outlook.", "Google Chrome|Slack|Outlook")] [InlineData("open chrome, slack, and outlook", "Google Chrome|Slack|Outlook")] [InlineData("launch Spotify & Slack", "Spotify|Slack")]
    [InlineData("could you open Word and Excel please", "Word|Excel")] [InlineData("start slack and spotify for me", "Slack|Spotify")] [InlineData("open up Notion and the Spotify app", "Notion|Spotify")]
    public void Several_programs(string words, string names) => Assert.Equal(names.Split('|').Select(n => (Step)new Step.Open(n)), router.Match(words, Browser)!.Steps);

    [Theory]
    [InlineData("open Spotify and Figma")] [InlineData("open Spotify and play some jazz")] [InlineData("open Spotify and play")] [InlineData("open Slack and close Spotify")] [InlineData("open Word and Excel and put them side by side")] [InlineData("open Word and Excel side by side")] [InlineData("open Slack and the report")]
    [InlineData("open Slack and it")] [InlineData("open Slack and Slack")] [InlineData("open Slack and")] [InlineData("open Slack or Notion")] [InlineData("open Slack and youtube.com")] [InlineData("open Chrome and Slack on the left")] [InlineData("open Slack, then Notion")] [InlineData("open Notion and write a page")] [InlineData("close Slack and Notion")]
    [InlineData("open Spotify and Notion in an hour")] [InlineData("open Slack and the file")] [InlineData("open Slack, Notion, Word, Excel, Outlook and Spotify")] [InlineData("open the Word and Excel files")] [InlineData("don't open Slack and Notion")] [InlineData("open Spotify and turn it up")]
    public void One_part_that_is_no_program_makes_it_a_job(string words) => Assert.Null(router.Match(words, Browser));

    [Fact]
    public void A_name_with_an_and_and_a_scene()
    {
        apps = ["Command and Conquer", "Command", "Conquer", "Slack"];
        Assert.Equal(new Step.Open("Command and Conquer"), router.Match("open command and conquer", Browser)!.Steps.Single());
        var scenes = new FakeScenes();
        Assert.Contains("Deep work", scenes.Names);
        Assert.Null(new Router(() => ["Slack", "Deep work"], scenes, new RecentTalk(time), time).Match("open Slack and deep work", Browser));
    }

    [Fact]
    public async Task They_need_no_turn()
    {
        using var rig = new Rig(real: true);
        rig.Pc.Screen = Browser with { Text = "News" };
        foreach (var words in new[] { "open Spotify and Notepad", "print this", "find on page", "bookmark this", "switch windows", "open the start menu" }) await rig.Ask(words);
        Assert.Empty(rig.Prompt.Turns);
        Assert.Equal(["Open", "Open", "Key", "Key", "Key", "Key", "Key"], rig.Pc.Steps.Select(s => s.GetType().Name));
    }
}
