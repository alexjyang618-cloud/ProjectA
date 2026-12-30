using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>"Click Save": what is clicked at once because one control has that very name, and what is left to Claude.</summary>
public class RouterClickTests
{
    private readonly VirtualTime time = new();
    private readonly Router router;
    public RouterClickTests() => router = new Router(() => ["Spotify", "Settings", "Google Chrome", "Microsoft Teams", "File Explorer"], new FakeScenes(), new RecentTalk(time), time);

    private static readonly ScreenState Form = Screens.Of("Google Chrome", "chrome.exe", 1, "Shop",
        ("button", "Save"), ("button", "Submit"), ("link", "Sign in"), ("button", "Cancel"), ("button", "Next"), ("menuitem", "File"), ("tab", "Layout"), ("tab", "Home"), ("checkbox", "Remember me"),
        ("listitem", "Report.docx"), ("listitem", "Downloads"), ("link", "Café menu"), ("button", "Don't save"), ("link", "Terms & Conditions"), ("switch", "Dark mode"), ("radio", "Express delivery"), ("slider", "Brightness"),
        ("field", "Email address"), ("button", "Buy now"), ("button", "OK"), ("link", "Edit"), ("button", "Edit"), ("button", "More options"), ("link", "Page 2"), ("button", "Red"), ("popup", "Country"), ("button", "Play all"),
        ("button", "Save and close"), ("link", "Log-in help"), ("button", "Menu"), ("button", "Update"), ("link", "Inbox"), ("checkbox", "Notifications"), ("button", "Delete"), ("button", "It"), ("button", "Second"), ("link", "Here"));

    private Step? One(string words, ScreenState? screen = null) => router.Match(words, screen ?? Form)?.Steps.SingleOrDefault();
    private static string? Name(Step? step) => step switch { Step.Click c => c.Label, Step.Check c => c.Label, _ => null };

    [Theory]
    [InlineData("Click Save.", "Save")]
    [InlineData("click save", "Save")]
    [InlineData("click on save", "Save")]
    [InlineData("click the save button", "Save")]
    [InlineData("could you click Save please", "Save")]
    [InlineData("Press the Submit button", "Submit")]
    [InlineData("press submit", "Submit")]
    [InlineData("click on Sign in", "Sign in")]
    [InlineData("Click sign-in.", "Sign in")]
    [InlineData("click the sign in link", "Sign in")]
    [InlineData("hit Cancel", "Cancel")]
    [InlineData("tap Next", "Next")]
    [InlineData("tap on next", "Next")]
    [InlineData("click file", "File")]
    [InlineData("click the file menu", "File")]
    [InlineData("open the File menu", "File")]
    [InlineData("open the café menu", "Café menu")]
    [InlineData("click cafe menu", "Café menu")]
    [InlineData("go to the Layout tab", "Layout")]
    [InlineData("select the Home tab", "Home")]
    [InlineData("click the home tab", "Home")]
    [InlineData("switch to the layout tab", "Layout")]
    [InlineData("click don't save", "Don't save")]
    [InlineData("click dont save", "Don't save")]
    [InlineData("click terms & conditions", "Terms & Conditions")]
    [InlineData("click buy now", "Buy now")]
    [InlineData("click more options", "More options")]
    [InlineData("click page 2", "Page 2")]
    [InlineData("click the email address field", "Email address")]
    [InlineData("click the country dropdown", "Country")]
    [InlineData("press play all", "Play all")]
    [InlineData("click the menu", "Menu")]
    [InlineData("click the menu button", "Menu")]
    [InlineData("click inbox", "Inbox")]
    [InlineData("click save now", "Save")]
    [InlineData("click delete", "Delete")]
    public void One_control_of_that_name_is_clicked(string words, string name)
    {
        var step = Assert.IsType<Step.Click>(One(words));
        Assert.Equal((name, ClickKind.Single), (step.Label, step.Kind));
        Assert.Equal(name, Form.Controls.Single(c => c.N == step.N).Label);
    }

    [Theory]
    [InlineData("Double click Report.docx", "Report.docx", ClickKind.Double)]
    [InlineData("double-click report dot docx", "Report.docx", ClickKind.Double)]
    [InlineData("double click on the downloads folder", "Downloads", ClickKind.Double)]
    [InlineData("right click Downloads", "Downloads", ClickKind.Right)]
    [InlineData("Right-click on downloads.", "Downloads", ClickKind.Right)]
    [InlineData("left click save", "Save", ClickKind.Single)]
    public void Two_clicks_or_the_other_button(string words, string name, ClickKind kind) => Assert.Equal((name, kind), One(words) is Step.Click c ? (c.Label, c.Kind) : default);

    [Theory]
    [InlineData("check Remember me", "Remember me", true)]
    [InlineData("Check the remember me box.", "Remember me", true)]
    [InlineData("tick remember me", "Remember me", true)]
    [InlineData("uncheck Remember me", "Remember me", false)]
    [InlineData("untick the remember me checkbox", "Remember me", false)]
    [InlineData("check express delivery", "Express delivery", true)]
    [InlineData("uncheck dark mode", "Dark mode", false)]
    [InlineData("tick notifications", "Notifications", true)]
    public void A_box_is_checked(string words, string name, bool on) => Assert.Equal((name, on), One(words) is Step.Check c ? (c.Label, c.On) : default);

    [Theory]
    // Nothing has that name, or two have it, or it is of another kind.
    [InlineData("click send")] [InlineData("click edit")] [InlineData("click savee")] [InlineData("click more")] [InlineData("click remember")] [InlineData("click the save link")] [InlineData("open the save menu")] [InlineData("click the sign in button")]
    [InlineData("go to the save tab")] [InlineData("check save")] [InlineData("uncheck express delivery")] [InlineData("check downloads")] [InlineData("click conditions")] [InlineData("click the layout link")]
    // A place, a number, a colour or a word that only points.
    [InlineData("click the file")] [InlineData("double click the file")] [InlineData("click the folder")] [InlineData("click the file icon")] [InlineData("click it")] [InlineData("click this")] [InlineData("click that")] [InlineData("click here")] [InlineData("click there")] [InlineData("click")] [InlineData("click the button")] [InlineData("press the button")] [InlineData("click the link")]
    [InlineData("click the first one")] [InlineData("click the second")] [InlineData("click second")] [InlineData("click the first link")] [InlineData("click the red one")] [InlineData("press the red button")] [InlineData("click the red button")] [InlineData("click the last button")]
    [InlineData("click number two")] [InlineData("click two")] [InlineData("click 3")] [InlineData("click the third result")] [InlineData("click the other one")] [InlineData("click the big button")] [InlineData("click the blue link")]
    [InlineData("click twice")] [InlineData("click again")] [InlineData("click somewhere else")] [InlineData("click outside")] [InlineData("double click")] [InlineData("right click")] [InlineData("double click it")] [InlineData("right click here")]
    // One or two letters say too little.
    [InlineData("click OK")] [InlineData("press ok")] [InlineData("click x")] [InlineData("click the x")]
    // A second part.
    [InlineData("click save and close")] [InlineData("click save and then cancel")] [InlineData("click save then next")] [InlineData("click save, then next")] [InlineData("click next twice")] [InlineData("click next three times")] [InlineData("click save if it is there")]
    [InlineData("click save but not cancel")] [InlineData("click save when it is done")] [InlineData("click save after that")] [InlineData("check remember me and sign in")] [InlineData("don't click save")] [InlineData("click save in word")] [InlineData("click save on the left")]
    // It asks to be told, or is about something else.
    [InlineData("check my inbox")] [InlineData("check notifications")] [InlineData("check the notifications")] [InlineData("check for updates")] [InlineData("check out the terms")] [InlineData("check if dark mode is on")] [InlineData("check the time")]
    [InlineData("where do I click save")] [InlineData("should I click save")] [InlineData("did you click save")] [InlineData("what happens when I click save")] [InlineData("why can't I click save")] [InlineData("show me where to click save")]
    // A slider would jump to its middle.
    [InlineData("click brightness")]
    // Without "click" it is not said that something is clicked.
    [InlineData("save")] [InlineData("submit")] [InlineData("select save")] [InlineData("choose express delivery")]
    // Many.
    [InlineData("click all the buttons")] [InlineData("click everything")] [InlineData("check all the boxes")] [InlineData("uncheck everything")] [InlineData("check all")]
    public void In_doubt_claude_clicks(string words) => Assert.False(One(words) is Step.Click or Step.Check, words);

    [Theory]
    [InlineData("click save")] [InlineData("open the file menu")] [InlineData("check remember me")]
    public void A_screen_that_is_not_fully_known_is_left_to_claude(string words)
    {
        Assert.NotNull(One(words));
        Assert.Null(router.Match(words, null));
        Assert.Null(router.Match(words, Form with { Partial = true }));
        Assert.Null(router.Match(words, Form with { Blocked = true }));
        Assert.Null(router.Match(words, Form with { Controls = [] }));
        Assert.Null(router.Match(words, Form with { Controls = [.. Form.Controls, .. Form.Controls.Select(c => c with { N = c.N + 100 })] }));
    }

    [Fact]
    public void Words_in_a_picture_of_the_window_may_be_the_ones_that_are_meant() =>
        Assert.Null(router.Match("click save", Form with { Drawn = [new Control(90, Control.Words, "Save", new Box(5, 5, 40, 10))] }));

    [Fact]
    public void What_other_rules_know_stays_as_it_was()
    {
        // The place of a tab, and the start menu.
        Assert.False(One("go to the next tab") is Step.Click);
        Assert.False(One("open a new tab") is Step.Click);
        // "Press play" is a button only where one has exactly that name.
        Assert.Null(One("press play"));
        Assert.Equal(new Step.Click(1, "Play"), One("press play", Screens.Of("Player", "player.exe", 1, "Song", ("button", "Play"), ("button", "Next"))));
    }
}
