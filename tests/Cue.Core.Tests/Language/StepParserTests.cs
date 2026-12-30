using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

public class StepParserTests
{
    public static TheoryData<string, Step> Good => new()
    {
        // controls
        { "click 4 \"Save\"", new Step.Click(4, "Save") },
        { "click 4", new Step.Click(4) },
        { "click #4 \"Save\"", new Step.Click(4, "Save") },
        { "click 4: \"Save\"", new Step.Click(4, "Save") },
        { "click 4 Save as", new Step.Click(4, "Save as") },
        { "click 4\"Save\"", new Step.Click(4, "Save") },
        { "CLICK 4 \"Save\"", new Step.Click(4, "Save") },
        { "Click 4 \"Save\".", new Step.Click(4, "Save") },
        { "click 4 “Save”", new Step.Click(4, "Save") },
        { "click 4 \"Save\" (saves the file)", new Step.Click(4, "Save") },
        { "click 4 \"Say \\\"hi\\\"\"", new Step.Click(4, "Say \"hi\"") },
        { "click 12 \"2024\"", new Step.Click(12, "2024") },
        { "double 4 \"x\"", new Step.Click(4, "x", ClickKind.Double) },
        { "double-click 4 \"x\"", new Step.Click(4, "x", ClickKind.Double) },
        { "right 4 \"x\"", new Step.Click(4, "x", ClickKind.Right) },
        { "- click 4 \"Save\"", new Step.Click(4, "Save") },
        { "1. click 4 \"Save\"", new Step.Click(4, "Save") },
        { "`click 4 \"Save\"`", new Step.Click(4, "Save") },
        { "  click   4   \"Save\"  ", new Step.Click(4, "Save") },
        { "type 4 \"hello\"", new Step.Type(4, "hello") },
        { "type \"hello\"", new Step.Type(null, "hello") },
        { "type \"4\"", new Step.Type(null, "4") },
        { "type 4 \"\"", new Step.Type(4, "") },
        { "type 4 hello there", new Step.Type(4, "hello there") },
        { "type hello there", new Step.Type(null, "hello there") },
        { "type 4 \"a\\nb\\tc \\\"q\\\" \\\\ d\"", new Step.Type(4, "a\nb\tc \"q\" \\ d") },
        { "type 4 \"She said \"hi\" to me\"", new Step.Type(4, "She said \"hi\" to me") },
        { "type 4 \"  spaced  \"", new Step.Type(4, "  spaced  ") },
        { "type 4 \"no end quote", new Step.Type(4, "no end quote") },
        { "type 4 \"C:\\new\\table.txt\"", new Step.Type(4, @"C:\new\table.txt") },
        { "type 4 \"see C:\\new\\table.txt and\\nmore\"", new Step.Type(4, "see C:\\new\\table.txt and\nmore") },
        { "type 4 \"C:\\\\new\\nmore\"", new Step.Type(4, "C:\\new\nmore") },
        { "type 4 \"“curly” inside\"", new Step.Type(4, "“curly” inside") },
        { "type \"=SUM(B2:B11)\"", new Step.Type(null, "=SUM(B2:B11)") },
        { "type 4 \"caf\\u00e9\"", new Step.Type(4, "café") },
        { "pick 7 \"Canada\"", new Step.Pick(7, "Canada") },
        { "pick 7 “Canada”.", new Step.Pick(7, "Canada") },
        { "pick 7 'Canada'", new Step.Pick(7, "Canada") },
        { "pick 7 \"Canada\" in \"Country\"", new Step.Pick(7, "Canada", "Country") },
        { "pick 7 “Canada” from “Country”.", new Step.Pick(7, "Canada", "Country") },
        { "pick 7 \"15\" laptop\"", new Step.Pick(7, "15\" laptop") },
        { "pick 7 \"Canada\"  # her country", new Step.Pick(7, "Canada") },
        { "pick 7 \"Country\" \"Canada\"", new Step.Pick(7, "Canada", "Country") },
        { "pick 7 “Country” “Canada”", new Step.Pick(7, "Canada", "Country") },
        { "pick 7 \"Screen\" \"15\\\" wide\"", new Step.Pick(7, "15\" wide", "Screen") },
        { "pick 7 \"New\\nYork\"", new Step.Pick(7, "New York") },
        { "pick 7 \"Canada\" (closes by itself)", new Step.Pick(7, "Canada") },
        { "choose 7 \"Canada\"", new Step.Pick(7, "Canada") },
        { "select 7 \"Country\" \"Canada\"", new Step.Pick(7, "Canada", "Country") },
        { "check 9 \"Events\"", new Step.Check(9, "Events") },
        { "check 9", new Step.Check(9) },
        { "uncheck 9 \"Events\"", new Step.Check(9, "Events", false) },
        { "uncheck 9 “Events”.", new Step.Check(9, "Events", false) },
        { "check 9 \"Events\" off", new Step.Check(9, "Events", false) },
        { "check 9 \"Events\" on", new Step.Check(9, "Events") },
        { "check 9 off", new Step.Check(9, null, false) },
        { "check 9 \"On sale\"", new Step.Check(9, "On sale") },
        { "check 9 \"Turn it off\"", new Step.Check(9, "Turn it off") },
        { "scroll down 9", new Step.Scroll(9) },
        { "scroll up 3", new Step.Scroll(-3) },
        { "scroll down", new Step.Scroll(9) },
        { "scroll down 5000", new Step.Scroll(100) },
        { "scroll top", new Step.Scroll(-1, true) },
        { "scroll to the bottom", new Step.Scroll(1, true) },
        { "scroll down end", new Step.Scroll(1, true) },
        { "scroll down page", new Step.Scroll(1, Page: true) },
        { "scroll up page", new Step.Scroll(-1, Page: true) },
        { "scroll down one page", new Step.Scroll(1, Page: true) },
        { "scroll down the page", new Step.Scroll(1, Page: true) },
        { "scroll page down", new Step.Scroll(1, Page: true) },
        // Two at once would pass over what is on the first.
        { "scroll down 2 pages", new Step.Scroll(1, Page: true) },
        { "scroll to the bottom of the page", new Step.Scroll(1, true) },
        { "scroll top of page", new Step.Scroll(-1, true) },
        { "drag 3 7", new Step.Drag(3, 7) },
        { "drag 3 to 7", new Step.Drag(3, 7) },
        { "drag 3 \"a file\" 7 \"Folder\"", new Step.Drag(3, 7) },
        { "point 640 210 \"red play button\"", new Step.Point(640, 210, "red play button") },
        { "point 640, 210 \"play\"", new Step.Point(640, 210, "play") },
        { "point 0 0 \"corner\"", new Step.Point(0, 0, "corner") },
        { "point double 640 210 \"file\"", new Step.Point(640, 210, "file", ClickKind.Double) },
        { "point 640 210 \"file\" right", new Step.Point(640, 210, "file", ClickKind.Right) },
        { "double 640 210 \"file\"", new Step.Point(640, 210, "file", ClickKind.Double) },
        { "click 640 210 \"play\"", new Step.Point(640, 210, "play") },
        // look
        { "look", new Step.Look() }, { "Look.", new Step.Look() }, { "look again", new Step.Look() },
        { "read", new Step.Read() }, { "read page", new Step.Read() },
        { "see", new Step.See() }, { "see window", new Step.See() }, { "see screen", new Step.See(true) }, { "SEE SCREEN", new Step.See(true) },
        { "wait 3", new Step.Wait(3) }, { "wait 3s", new Step.Wait(3) }, { "wait 90 seconds", new Step.Wait(15) }, { "wait", new Step.Wait(2) },
        // apps, windows, web
        { "open \"Spotify\"", new Step.Open("Spotify") },
        { "open Spotify", new Step.Open("Spotify") },
        { "Open Spotify", new Step.Open("Spotify") },
        { "open Spotify.", new Step.Open("Spotify") },
        { "open Visual Studio Code", new Step.Open("Visual Studio Code") },
        { "launch \"Spotify\"", new Step.Open("Spotify") },
        { "open \"C:\\Users\\me\\new file.pdf\"", new Step.Open(@"C:\Users\me\new file.pdf") },
        { "open \"C:\\\\Users\\\\me\\\\new file.pdf\"", new Step.Open(@"C:\Users\me\new file.pdf") },
        { "open \"C:\\\"", new Step.Open(@"C:\") },
        { "open \"\\\\nas\\photos\"", new Step.Open(@"\\nas\photos") },
        { "open \"\\\\\\\\nas\\\\photos\"", new Step.Open(@"\\nas\photos") },
        { "open \"settings:bluetooth\"", new Step.Open("settings:bluetooth") },
        { "open 'Spotify'", new Step.Open("Spotify") },
        { "open \"https://example.com/a\"", new Step.Go("https://example.com/a") },
        { "focus 2", new Step.Focus(2) }, { "focus 2 \"Inbox - Gmail\"", new Step.Focus(2) },
        { "close 2", new Step.Close(2) }, { "minimize 2", new Step.Minimize(2) }, { "minimize all", new Step.Minimize(null) }, { "minimise all", new Step.Minimize(null) },
        { "snap 2 left", new Step.Snap(2, Slot.Left) }, { "snap 2 top left", new Step.Snap(2, Slot.TopLeft) }, { "snap 2 top-right", new Step.Snap(2, Slot.TopRight) },
        { "snap 2 \"Word\" to rightthird", new Step.Snap(2, Slot.RightThird) }, { "maximize 2", new Step.Snap(2, Slot.Full) }, { "snap 1 Left Wide", new Step.Snap(1, Slot.LeftWide) },
        { "web youtube \"jazz\"", new Step.Web("youtube", "jazz") },
        { "web youtube jazz piano", new Step.Web("youtube", "jazz piano") },
        { "web YouTube.com \"jazz\"", new Step.Web("youtube", "jazz") },
        { "web twitter \"cats\"", new Step.Web("x", "cats") },
        { "web \"best pizza\"", new Step.Web("google", "best pizza") },
        { "web best pizza in town", new Step.Web("google", "best pizza in town") },
        { "web nytimes.com \"housing\"", new Step.Web("nytimes.com", "housing") },
        { "web google flights \"boston to lisbon\"", new Step.Web("google flights", "boston to lisbon") },
        { "web \"google flights\" \"boston to lisbon\"", new Step.Web("google flights", "boston to lisbon") },
        { "web google \"weather \"new york\"\"", new Step.Web("google", "weather \"new york\"") },
        { "web youtube", new Step.Web("youtube", "") },
        { "go \"example.com/page\"", new Step.Go("example.com/page") }, { "go example.com", new Step.Go("example.com") },
        { "go \"https://example.com/a?b=c#d\"", new Step.Go("https://example.com/a?b=c#d") }, { "go \"localhost:3000\"", new Step.Go("localhost:3000") },
        // the PC
        { "volume 40", new Step.Volume(40) }, { "volume 40%", new Step.Volume(40) }, { "volume 400", new Step.Volume(100) }, { "volume to 40", new Step.Volume(40) }, { "volume set 40", new Step.Volume(40) },
        { "volume up", new Step.Volume(null, VolumeMove.Up) }, { "volume up 10", new Step.Volume(10, VolumeMove.Up) }, { "volume down by 5", new Step.Volume(5, VolumeMove.Down) },
        { "volume mute", new Step.Volume(null, VolumeMove.Mute) }, { "volume unmute", new Step.Volume(null, VolumeMove.Unmute) },
        { "media play", new Step.Media(MediaKey.Play) }, { "media pause", new Step.Media(MediaKey.Pause) }, { "media next", new Step.Media(MediaKey.Next) }, { "media previous", new Step.Media(MediaKey.Previous) }, { "media playpause", new Step.Media(MediaKey.PlayPause) },
        { "brightness 60", new Step.Brightness(60) }, { "brightness 60 percent", new Step.Brightness(60) }, { "brightness up", new Step.Brightness(0, 20) }, { "brightness down 10", new Step.Brightness(0, -10) },
        { "system lock", new Step.System("lock") }, { "system dark mode", new Step.System("darkmode") }, { "system kind: darkmode", new Step.System("darkmode") }, { "darkmode", new Step.System("darkmode") }, { "system empty recycle bin", new Step.System("emptybin") }, { "system \"screenshot\"", new Step.System("screenshot") }, { "system showdesktop", new Step.System("showdesktop") }, { "system volume up", new Step.Volume(null, VolumeMove.Up) },
        { "find \"tax pdf 2025\"", new Step.Find("tax pdf 2025") }, { "find tax pdf", new Step.Find("tax pdf") },
        { "run \"Get-PSDrive C\"", new Step.Run("Get-PSDrive C") },
        { "run Get-Process | Sort-Object CPU", new Step.Run("Get-Process | Sort-Object CPU") },
        { "run \"Get-ChildItem \"C:\\new folder\" | Select-Object Name\"", new Step.Run("Get-ChildItem \"C:\\new folder\" | Select-Object Name") },
        { "run \"Get-Content \\\"C:\\temp\\notes.txt\\\"\"", new Step.Run("Get-Content \"C:\\temp\\notes.txt\"") },
        { "timer 10m \"pasta\"", new Step.Timer(TimeSpan.FromMinutes(10), "pasta") }, { "timer 1h30m \"pasta\"", new Step.Timer(TimeSpan.FromMinutes(90), "pasta") },
        { "timer 1 hour 30 minutes \"pasta\"", new Step.Timer(TimeSpan.FromMinutes(90), "pasta") }, { "timer 90s", new Step.Timer(TimeSpan.FromSeconds(90), "") }, { "timer \"10m\" \"pasta\"", new Step.Timer(TimeSpan.FromMinutes(10), "pasta") }, { "timer 1.5h nap", new Step.Timer(TimeSpan.FromMinutes(90), "nap") },
        { "remind \"2026-12-24 17:30\" \"call mom\"", new Step.Remind(new(2026, 12, 24, 17, 30, 0), "call mom") },
        { "remind 2026-12-24 9:05 call mom", new Step.Remind(new(2026, 12, 24, 9, 5, 0), "call mom") },
        { "remind \"2026-12-24T17:30\" \"call mom\"", new Step.Remind(new(2026, 12, 24, 17, 30, 0), "call mom") },
        { "remind \"2026-12-24 09:00\" \"stretch\" every weekday", new Step.Remind(new(2026, 12, 24, 9, 0, 0), "stretch", Repeat.Weekdays) },
        { "remind \"2026-12-24 09:00\" \"stretch\" daily", new Step.Remind(new(2026, 12, 24, 9, 0, 0), "stretch", Repeat.Daily) },
        { "remind \"2026-12-24 09:00\" \"rent\", every month.", new Step.Remind(new(2026, 12, 24, 9, 0, 0), "rent", Repeat.Monthly) },
        { "remind \"2026-12-24 09:00\" \"plan the week\"", new Step.Remind(new(2026, 12, 24, 9, 0, 0), "plan the week") },
        { ": click 2 \"Mia\"", new Step.Click(2, "Mia") }, { "cancel \"pasta\"", new Step.Cancel("pasta") }, { "cancel timer \"pasta\"", new Step.Cancel("pasta") }, { "cancel timer", new Step.Cancel("timer") }, { "cancel all timers", new Step.Cancel("all") }, { "cancel \"\"", new Step.Cancel("") },
        { "search \"lakers score\"", new Step.Search("lakers score") }, { "search google \"lakers score\"", new Step.Search("lakers score") }, { "search youtube \"jazz\"", new Step.Web("youtube", "jazz") }, { "search lakers score", new Step.Search("lakers score") },
        { "calc \"(1200 + 850) / 2\"", new Step.Calc("(1200 + 850) / 2") }, { "calc 3 * 4", new Step.Calc("3 * 4") },
        { "place left app \"Notion\"", new Step.Put(Slot.Left, PutKind.App, "Notion") }, { "place 3 left", new Step.Snap(3, Slot.Left) },
        { "copy \"a\\nb\"", new Step.Copy("a\nb") }, { "clipboard", new Step.Clipboard() },
        { "weather \"Boston\"", new Step.Weather("Boston") }, { "weather \"Boston\" \"tomorrow\"", new Step.Weather("Boston") }, { "weather Boston tomorrow", new Step.Weather("Boston") }, { "weather", new Step.Weather("") }, { "weather \"\"", new Step.Weather("") }, { "weather \"tomorrow\"", new Step.Weather("") },
        // scenes
        { "scene open \"Thesis\"", new Step.Scene(SceneAct.Open, "Thesis") }, { "scene save \"Thesis\"", new Step.Scene(SceneAct.Save, "Thesis") }, { "scene wrap", new Step.Scene(SceneAct.Wrap) }, { "scene delete Thesis", new Step.Scene(SceneAct.Delete, "Thesis") }, { "scene list", new Step.Scene(SceneAct.List) },
        { "open scene \"Thesis\"", new Step.Scene(SceneAct.Open, "Thesis") }, { "open \"Scene It\"", new Step.Open("Scene It") }, { "type \"caffeine\" (where the cursor is)", new Step.Type(null, "caffeine") },
        { "stage \"Laptop shopping\"", new Step.Stage("Laptop shopping") },
        { "put left url \"https://rtings.com\"", new Step.Put(Slot.Left, PutKind.Url, "https://rtings.com") },
        { "put right app \"Notion\"", new Step.Put(Slot.Right, PutKind.App, "Notion") },
        { "put bottom file \"C:\\new\\a.docx\"", new Step.Put(Slot.Bottom, PutKind.File, @"C:\new\a.docx") },
        { "put top left web google \"best laptops\"", new Step.Put(Slot.TopLeft, PutKind.Web, "google", "best laptops") },
        { "put leftwide web \"best laptops\"", new Step.Put(Slot.LeftWide, PutKind.Web, "google", "best laptops") },
        { "put bottomright web site \"rtings.com laptop reviews\"", new Step.Put(Slot.BottomRight, PutKind.Web, "google", "rtings.com laptop reviews") },
        { "put left \"https://rtings.com\"", new Step.Put(Slot.Left, PutKind.Url, "https://rtings.com") }, { "put left \"Notion\"", new Step.Put(Slot.Left, PutKind.App, "Notion") }, { "put left \"C:\\a.txt\"", new Step.Put(Slot.Left, PutKind.File, @"C:\a.txt") },
        { "curtain \"Everything is up.\"", new Step.Curtain("Everything is up.") }, { "curtain", new Step.Curtain("") },
        // talk
        { "say \"Sixteen ounces.\"", new Step.Say("Sixteen ounces.") }, { "say Sixteen ounces.", new Step.Say("Sixteen ounces.") }, { "Say The capital is Paris.", new Step.Say("The capital is Paris.") }, { "say: \"Hi\"", new Step.Say("Hi") }, { "say \"5 | 6\"", new Step.Say("5 | 6") },
        { "say \"It's \"Dreams\" by Fleetwood Mac.\"", new Step.Say("It's \"Dreams\" by Fleetwood Mac.") },
        { "say «Bonjour»", new Step.Say("Bonjour") }, { "say „Guten Tag“", new Step.Say("Guten Tag") },
        { "ask \"A or B?\"", new Step.Ask("A or B?") }, { "note \"x = 4\"", new Step.Note("x = 4") }, { "remember \"likes tea\"", new Step.Remember("likes tea") }, { "forget \"tea\"", new Step.Forget("tea") },
        { "write \"short text\"", new Step.Write("short text") }, { "card \"**hi**\"", new Step.Card("**hi**") },
        { "hard", new Step.Hard() }, { "done", new Step.Done() }, { "Done.", new Step.Done() }, { "done!", new Step.Done() }, { "done (saved)", new Step.Done() },
    };

    [Theory, MemberData(nameof(Good))]
    public void Reads(string line, Step want) => Assert.Equal(want, StepParser.Parse(line));

    [Theory]
    [InlineData("")] [InlineData("   ")] [InlineData("Sure! I'll do that.")] [InlineData("click")] [InlineData("click Save")] [InlineData("click \"Save\"")] [InlineData("click four \"Save\"")] [InlineData("click -4 \"Save\"")] [InlineData("click 4.5 \"Save\"")]
    [InlineData("click 0 \"Save\"")] [InlineData("click 999999 \"Save\"")] [InlineData("click ４ \"Save\"")] [InlineData("click 4 7")] [InlineData("click 4 \"Save\" and then 5 \"Open\" too")] [InlineData("type")] [InlineData("type 4")]
    [InlineData("pick 7")] [InlineData("pick 7 Canada")] [InlineData("pick 2 or 3 songs you like")] [InlineData("pick 3 of them")] [InlineData("Pick 2 that you like.")] [InlineData("pick 7 \"Canada\" and \"Chile\"")] [InlineData("pick 7 \"Canada\" please")] [InlineData("pick 7 \"\"")] [InlineData("pick \"Canada\"")] [InlineData("pick Canada")] [InlineData("choose 2 of these")] [InlineData("Choose 2 of these.")] [InlineData("select 7")] [InlineData("select \"Canada\"")] [InlineData("pick one of them")]
    [InlineData("check")] [InlineData("Check the page.")] [InlineData("check the page")] [InlineData("check \"Events\"")] [InlineData("check 9 boxes")] [InlineData("Check 9 of them.")] [InlineData("uncheck")] [InlineData("uncheck 9 on")] [InlineData("check 0 \"Events\"")]
    [InlineData("key")] [InlineData("key foo")] [InlineData("key ctrl+")] [InlineData("scroll")] [InlineData("scroll left")] [InlineData("scroll 9")] [InlineData("scroll down nine")] [InlineData("scroll down 0")] [InlineData("drag 3")] [InlineData("drag 3 3")] [InlineData("point 640 \"x\"")] [InlineData("point 640 210")] [InlineData("point -5 210 \"x\"")]
    [InlineData("look at the list")] [InlineData("read the book")] [InlineData("see you later")] [InlineData("wait for it")] [InlineData("open")] [InlineData("open \"\"")] [InlineData("Open the file and click Save.")] [InlineData("Type your name in the box.")]
    [InlineData("focus Chrome")] [InlineData("close the window")] [InlineData("close 2 now")] [InlineData("minimize")] [InlineData("snap 2")] [InlineData("snap left")] [InlineData("snap 2 sideways")] [InlineData("go back")] [InlineData("go \"best pizza\"")] [InlineData("go home")] [InlineData("web")]
    [InlineData("volume")] [InlineData("volume loud")] [InlineData("volume -5")] [InlineData("media")] [InlineData("media explode")] [InlineData("brightness sideways")] [InlineData("system")] [InlineData("system format")] [InlineData("system selfdestruct")] [InlineData("find")] [InlineData("run")] [InlineData("run \"\"")]
    [InlineData("timer")] [InlineData("timer 10 \"pasta\"")] [InlineData("timer pasta")] [InlineData("timer 0m \"x\"")] [InlineData("timer 999h \"x\"")] [InlineData("remind tomorrow \"call\"")] [InlineData("remind \"2026-13-24 17:30\" \"x\"")] [InlineData("remind \"2026-12-24 25:30\" \"x\"")] [InlineData("remind \"2026-12-24 17:30\"")]
    [InlineData("scene")] [InlineData("scene open")] [InlineData("scene burn \"Thesis\"")] [InlineData("stage")] [InlineData("put")] [InlineData("put left")] [InlineData("put nowhere app \"x\"")] [InlineData("put left url \"not an address\"")] [InlineData("say")] [InlineData("say \"\"")] [InlineData("ask")] [InlineData("note")]
    [InlineData("write")] [InlineData("card")] [InlineData("write Dear Dana")] [InlineData("hard to say")] [InlineData("done with that, what next?")] [InlineData("format c:")] [InlineData("delete 4")] [InlineData("click 4 \"a\"\nclick 5 \"b\"")] [InlineData("```")] [InlineData("# Steps")]
    public void Leaves(string line) => Assert.Null(StepParser.Parse(line));

    [Fact]
    public void SeveralStepsOnOneLine()
    {
        Assert.Equal<Step>([new Step.Click(11, "All Clear"), new Step.Click(22, "1"), new Step.Done()], StepParser.ParseLine("click 11 \"All Clear\" | click 22 \"1\" | done"));
        Assert.Null(StepParser.Parse("click 11 \"All Clear\" | done"));
        Assert.Equal<Step>([new Step.Type(null, "a | b"), new Step.Done()], StepParser.ParseLine("type \"a | b\" | done"));
        Assert.Equal<Step>([new Step.Say("“a | b”"), new Step.Done()], StepParser.ParseLine("say \"“a | b”\" | done"));
        Assert.Equal<Step>([new Step.Pick(7, "Canada"), new Step.Check(9, "Events", false), new Step.Check(10)], StepParser.ParseLine("pick 7 \"Canada\" | uncheck 9 \"Events\" | check 10"));
        // One bad part: nothing runs.
        Assert.Empty(StepParser.ParseLine("click 11 \"a\" | explode | done"));
        // A pipe in PowerShell is not a step mark.
        Assert.Equal<Step>([new Step.Run("Get-Process | Sort-Object \"CPU\" | Select-Object -First 5")], StepParser.ParseLine("run \"Get-Process | Sort-Object \"CPU\" | Select-Object -First 5\""));
        Assert.Equal<Step>([new Step.Done()], StepParser.ParseLine("done |"));
    }

    [Theory]
    [InlineData("ctrl+s", "ctrl+s")] [InlineData("Ctrl + Shift + T", "ctrl+shift+t")] [InlineData("shift+ctrl+t", "ctrl+shift+t")] [InlineData("ctrl s", "ctrl+s")] [InlineData("ctrl-shift-t", "ctrl+shift+t")] [InlineData("cmd+s", "ctrl+s")] [InlineData("command+c", "ctrl+c")] [InlineData("option+tab", "alt+tab")]
    [InlineData("return", "enter")] [InlineData("Enter", "enter")] [InlineData("escape", "esc")] [InlineData("Esc", "esc")] [InlineData("del", "delete")] [InlineData("pgdn", "pagedown")] [InlineData("page down", "pagedown")] [InlineData("Page Up", "pageup")] [InlineData("alt+Left", "alt+left")] [InlineData("alt+left arrow", "alt+left")] [InlineData("alt+ArrowLeft", "alt+left")]
    [InlineData("win", "win")] [InlineData("windows key", "win")] [InlineData("win+shift+s", "shift+win+s")] [InlineData("alt", "alt")] [InlineData("f5", "f5")] [InlineData("F24", "f24")] [InlineData("ctrl++", "ctrl+plus")] [InlineData("ctrl+plus", "ctrl+plus")] [InlineData("ctrl+=", "ctrl+=")] [InlineData("*", "*")] [InlineData("ctrl+-", "ctrl+-")] [InlineData("ctrl+minus", "ctrl+-")] [InlineData("+", "+")] [InlineData("?", "?")]
    [InlineData("ctrl+.", "ctrl+.")] [InlineData(".", ".")] [InlineData("print screen", "printscreen")] [InlineData("spacebar", "space")] [InlineData("ctrl+alt+delete", "ctrl+alt+delete")]
    public void Keys(string combo, string want)
    {
        Assert.Equal(want, string.Join('+', KeyNames.Parse(combo)!));
        Assert.Equal(want, string.Join('+', ((Step.Key)StepParser.Parse("key " + combo)!).Keys));
        Assert.All(KeyNames.Parse(combo)!, k => Assert.Contains(k, KeyNames.All));
    }

    [Theory]
    [InlineData("")] [InlineData("ctrl")] [InlineData("ctrl+shift")] [InlineData("a+b")] [InlineData("tab tab")] [InlineData("down 3")] [InlineData("ctrl+ctrl+s")] [InlineData("f25")] [InlineData("ctrl+save")] [InlineData("ctrl+k ctrl+s")] [InlineData("ä")]
    public void NoSuchKeys(string combo) => Assert.Null(KeyNames.Parse(combo));

    [Fact]
    public void KeyStepWithAFullStopAndAlias()
    {
        Assert.Equal(new Step.Key(["ctrl", "s"]), StepParser.Parse("press ctrl+s."));
        Assert.Equal(new Step.Key(["ctrl", "."]), StepParser.Parse("key ctrl+."));
        Assert.Equal(new Step.Key(["enter"]), StepParser.Parse("key \"enter\""));
    }

    [Fact]
    public void NeverThrowsOnRubbish()
    {
        var bits = new[] { "click", "pick", "check", "uncheck", "off", "7", "type", "say", "\"", "\\", "4", "|", " ", "“", "”", "put", "left", "web", "\\n", "'", "`", ".", "remind", "2026-12-24", "17:30", "key", "+", "ctrl", "\u202e", "😀", "\ud83d", "-", "C:\\", "timer", "10m", "«", "run", "$(" };
        var random = new Random(7);
        for (var i = 0; i < 60_000; i++)
        {
            var line = string.Concat(Enumerable.Range(0, random.Next(1, 9)).Select(_ => bits[random.Next(bits.Length)] + (random.Next(2) == 0 ? " " : "")));
            StepParser.ParseLine(line);
            StepParser.Parse(line);
        }
    }

    /// <summary>A folder in the middle of a sentence keeps its backslashes, also when its name begins with n, t or r and one before it has a space.</summary>
    [Theory]
    [InlineData(@"It is in C:\Program Files\nodejs now.")] [InlineData(@"It is in C:\Users\Sam Ortiz\Documents\taxes\returns")] [InlineData(@"I moved it to ~\Documents\taxes")] [InlineData(@"See C:\Program Files (x86)\tools")]
    public void AFolderInASentenceHasNoLineBreaks(string text) => Assert.Equal(new Step.Say(text), StepParser.Parse($"say \"{text}\""));

    [Theory]
    [InlineData(@"It is in C:\Program Files\nThanks", "It is in C:\\Program Files\nThanks")] [InlineData(@"Put it in C:\Reports please\nthanks", "Put it in C:\\Reports please\nthanks")]
    [InlineData(@"Open C:\a.txt and\nthen save", "Open C:\\a.txt and\nthen save")] [InlineData(@"milk\neggs\tbread", "milk\neggs\tbread")]
    public void ALineBreakBehindAFolderIsOne(string text, string typed) => Assert.Equal(new Step.Type(4, typed), StepParser.Parse($"type 4 \"{text}\""));
}
