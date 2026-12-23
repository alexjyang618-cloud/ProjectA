using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public class WindowPickTests
{
    private static long? Pick(SceneItem item, Expected e, int ms, params SeenWindow[] windows) => WindowPick.Choose(item, e, windows, TimeSpan.FromMilliseconds(ms));

    [Fact]
    public void ANewBrowserWindowIsTakenAtOnce()
    {
        var item = Make.Page("https://a.example/");
        var e = new Expected("chrome.exe");
        SeenWindow old = new(1, "chrome.exe", "Chrome_WidgetWin_1", "B - Google Chrome", false, Front: true), other = new(2, "slack.exe", "Chrome_WidgetWin_1", "Slack", true);
        Assert.Null(Pick(item, e, 200, old, other));
        Assert.Equal(3, Pick(item, e, 200, old, other, new(3, "chrome.exe", "Chrome_WidgetWin_1", "", true)));
        // It opened as a tab in the window that was there.
        Assert.Equal(1, Pick(item, e, 2600, old, other));
    }

    [Fact]
    public void AFileIsFoundByItsTitleNotByTheSplash()
    {
        var item = Make.Word();
        var e = new Expected("winword.exe");
        SeenWindow splash = new(1, "winword.exe", "MsoSplash", "Opening - Word", true), empty = new(2, "winword.exe", "OpusApp", "Word", true), other = new(3, "winword.exe", "OpusApp", "Notes.docx - Word", false);
        Assert.Null(Pick(item, e, 500, splash, empty, other));
        Assert.Equal(4, Pick(item, e, 500, splash, empty, other, new(4, "winword.exe", "OpusApp", "Chapter 2.docx - Word", true)));
        // The title never tells: after a while the new window of the right app is good enough.
        Assert.Equal(2, Pick(item, e, 2100, splash, empty, other));
    }

    [Fact]
    public void AFileInAnotherAppIsFound() =>
        Assert.Equal(1, Pick(Make.Word(), new("winword.exe"), 400, new SeenWindow(1, "soffice.bin", "SALFRAME", "Chapter 2.docx - LibreOffice Writer", true)));

    [Fact]
    public void AFileThatOpenedAsATabIsFound()
    {
        SeenWindow notepad = new(1, "notepad.exe", "Notepad", "a.txt - Notepad", false);
        var item = new SceneItem { Kind = PutKind.File, What = @"C:\x\a.txt" };
        Assert.Null(Pick(item, new(), 500, notepad));
        Assert.Equal(1, Pick(item, new(), 1300, notepad));
    }

    [Fact]
    public void ASingleInstanceAppIsReused()
    {
        SeenWindow slack = new(1, "slack.exe", "Chrome_WidgetWin_1", "Slack", false);
        Assert.Null(Pick(Make.App("Slack", "slack.exe"), new("slack.exe"), 300, slack));
        Assert.Equal(1, Pick(Make.App("Slack", "slack.exe"), new("slack.exe"), 800, slack));
    }

    [Fact]
    public void StoreAppsAreFoundByTheirId() =>
        Assert.Equal(2, Pick(Make.App("Clock"), new("", "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App", "Clock"), 100,
            new SeenWindow(1, "applicationframehost.exe", "ApplicationFrameWindow", "Calculator", true, Aumid: "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
            new SeenWindow(2, "applicationframehost.exe", "ApplicationFrameWindow", "Clock", true, Aumid: "microsoft.windowsalarms_8wekyb3d8bbwe!App")));

    [Fact]
    public void AnAppBehindAStubIsFoundByItsNameThenByBeingNew()
    {
        var item = Make.App("Discord");
        SeenWindow w = new(1, "discord.exe", "Chrome_WidgetWin_1", "Friends", true), x = new(2, "whatever.exe", "X", "Something", true);
        Assert.Null(Pick(item, new(AppName: "Discord"), 100, w));
        Assert.Equal(1, Pick(item, new(AppName: "Discord"), 600, x, w));
        Assert.Null(Pick(item, new(AppName: "Discord"), 600, x));
        Assert.Equal(2, Pick(item, new(AppName: "Discord"), 4100, x));
    }
}
