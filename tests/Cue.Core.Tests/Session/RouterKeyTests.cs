using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>"Press control C": one key or one combination, by the names people say.</summary>
public class RouterKeyTests
{
    private readonly VirtualTime time = new();
    private readonly Router router;
    public RouterKeyTests() => router = new Router(() => ["Spotify", "Settings"], new FakeScenes(), new RecentTalk(time), time);

    private static readonly ScreenState Plain = Screens.Editor();
    private Step? One(string words, ScreenState? screen = null) => router.Match(words, screen ?? Plain)?.Steps.SingleOrDefault();

    [Theory]
    [InlineData("Press control C.", "ctrl+c")]
    [InlineData("press ctrl C", "ctrl+c")]
    [InlineData("Press Ctrl+C.", "ctrl+c")]
    [InlineData("press Ctrl + C", "ctrl+c")]
    [InlineData("press Ctrl-C", "ctrl+c")]
    [InlineData("press control plus c", "ctrl+c")]
    [InlineData("press control and c", "ctrl+c")]
    [InlineData("could you press control S please", "ctrl+s")]
    [InlineData("press ctrl shift T", "ctrl+shift+t")]
    [InlineData("press control shift escape", "ctrl+shift+esc")]
    [InlineData("press alt tab", "alt+tab")]
    [InlineData("Press Alt+F4.", "alt+f4")]
    [InlineData("press alt left", "alt+left")]
    [InlineData("press F5", "f5")]
    [InlineData("press the F5 key", "f5")]
    [InlineData("press f 11", "f11")]
    [InlineData("press F five", "f5")]
    [InlineData("press shift F10", "shift+f10")]
    [InlineData("press delete", "delete")]
    [InlineData("press the delete key", "delete")]
    [InlineData("press backspace", "backspace")]
    [InlineData("press back space", "backspace")]
    [InlineData("Press page down.", "pagedown")]
    [InlineData("press page up", "pageup")]
    [InlineData("press the down arrow", "down")]
    [InlineData("press the up arrow key", "up")]
    [InlineData("press arrow left", "left")]
    [InlineData("press home", "home")]
    [InlineData("press end", "end")]
    [InlineData("press the space bar", "space")]
    [InlineData("press space", "space")]
    [InlineData("press shift tab", "shift+tab")]
    [InlineData("hit control Z", "ctrl+z")]
    [InlineData("hit enter", "enter")]
    [InlineData("press escape", "esc")]
    [InlineData("press windows D", "win+d")]
    [InlineData("press the windows key", "win")]
    [InlineData("press windows key D", "win+d")]
    [InlineData("press windows down", "win+down")]
    [InlineData("press windows shift S", "win+shift+s")]
    [InlineData("press control 1", "ctrl+1")]
    [InlineData("press control plus", "ctrl+plus")]
    [InlineData("press control minus", "ctrl+-")]
    [InlineData("press print screen", "printscreen")]
    public void One_key_or_one_combination(string words, string keys)
    {
        var step = Assert.IsType<Step.Key>(One(words));
        Assert.Equal(KeyNames.Parse(keys), step.Keys);
    }

    [Theory]
    // A letter that was heard as a word is not guessed.
    [InlineData("press control see")] [InlineData("press control sea")] [InlineData("press control vee")] [InlineData("press control tea")] [InlineData("press control be")] [InlineData("press control and see")]
    // Several, or one held down.
    [InlineData("press control C and control V")] [InlineData("press control C then control V")] [InlineData("press control A control C")] [InlineData("press tab twice")] [InlineData("press tab three times")] [InlineData("press the down arrow five times")]
    [InlineData("press and hold shift")] [InlineData("hold control")] [InlineData("press enter and then escape")] [InlineData("press down down")] [InlineData("press A B")] [InlineData("press F5 again")] [InlineData("press control C in word")]
    // Only a held key, or one letter that would be typed.
    [InlineData("press control")] [InlineData("press the shift key")] [InlineData("press alt")] [InlineData("press shift a")] [InlineData("press a")] [InlineData("press 5")] [InlineData("press five")] [InlineData("press minus")] [InlineData("press plus")] [InlineData("press down")]
    // Not a key.
    [InlineData("press the button")] [InlineData("press play")] [InlineData("press the red button")] [InlineData("press on")] [InlineData("press control panel")] [InlineData("press the home button")] [InlineData("press the start button")] [InlineData("press F25")] [InlineData("press F0")]
    [InlineData("press delete account")] [InlineData("press delete on the third one")] [InlineData("press any key")] [InlineData("hit it")] [InlineData("hit the home")] [InlineData("press the end")] [InlineData("hit the road")] [InlineData("hit me")]
    // A question, or not now.
    [InlineData("what does control C do")] [InlineData("should I press enter")] [InlineData("don't press enter")] [InlineData("why does F5 not work")] [InlineData("press F5 in ten seconds")] [InlineData("control C")] [InlineData("I pressed control C")]
    public void Anything_else_is_no_key(string words) => Assert.False(One(words) is Step.Key, words);

    [Fact]
    public void Between_a_key_and_a_button_of_that_name_claude_decides()
    {
        var files = Screens.Of("File Explorer", "explorer.exe", 7, "Documents", ("button", "Delete"), ("tab", "Home"), ("listitem", "Report.docx"));
        Assert.Null(One("press delete", files));
        Assert.Null(One("press home", files));
        Assert.Null(router.Match("press delete", null));
        Assert.Equal(new Step.Click(1, "Delete"), One("click delete", files));
        Assert.Equal(new Step.Click(1, "Delete"), One("press the delete button", files));
        Assert.Equal(["delete"], Assert.IsType<Step.Key>(One("press the delete key", files)).Keys);
    }

    [Fact]
    public void Windows_l_locks_because_nobody_can_send_that_key() => Assert.Equal(new Step.System("lock"), One("press windows L"));
}
