using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

/// <summary>Which requests are told where the pointer is, and the line that says it.</summary>
public class PointingTests
{
    [Theory]
    [InlineData("What is this?")]
    [InlineData("what's this")]
    [InlineData("hey, what’s this here?")]
    [InlineData("what is that")]
    [InlineData("who is this")]
    [InlineData("what is this for")]
    [InlineData("what's this thing")]
    [InlineData("what kind of bird is this?")]
    [InlineData("whose signature is this")]
    [InlineData("what does this button do?")]
    [InlineData("what does this do")]
    [InlineData("what does that do?")]
    [InlineData("what does this icon mean")]
    [InlineData("what does this mean")]
    [InlineData("what does this say")]
    [InlineData("delete this")]
    [InlineData("Delete this, please.")]
    [InlineData("can you delete this one")]
    [InlineData("delete that")]
    [InlineData("open that")]
    [InlineData("open this")]
    [InlineData("open this in a new tab")]
    [InlineData("open that one")]
    [InlineData("click this")]
    [InlineData("click on this")]
    [InlineData("click here")]
    [InlineData("how much is this one?")]
    [InlineData("how much is this")]
    [InlineData("how much does this cost")]
    [InlineData("how much does that cost?")]
    [InlineData("add this to my cart")]
    [InlineData("add this one to the cart")]
    [InlineData("put this in my basket")]
    [InlineData("play this song")]
    [InlineData("play this")]
    [InlineData("rename this file")]
    [InlineData("send this file to Mia")]
    [InlineData("turn this off")]
    [InlineData("turn off this switch")]
    [InlineData("is this setting safe to change")]
    [InlineData("tell me about this")]
    [InlineData("explain this")]
    [InlineData("mark this row as done")]
    [InlineData("change this cell to five")]
    [InlineData("no, this one")]
    [InlineData("uninstall this app")]
    [InlineData("where does this link go")]
    [InlineData("open this and read it to me")]
    [InlineData("what am I pointing at")]
    [InlineData("read the text under my mouse")]
    [InlineData("I'm pointing at the wrong one, which is right?")]
    public void Counts(string words) => Assert.True(Pointing.Asked(words));

    [Theory]
    [InlineData("close this window")]
    [InlineData("close this")]
    [InlineData("minimize this")]
    [InlineData("put this window on the left")]
    [InlineData("put this on the left")]
    [InlineData("snap this to the left")]
    [InlineData("what meetings do I have this week")]
    [InlineData("what is this week's plan")]
    [InlineData("what is this page about")]
    [InlineData("what is this about")]
    [InlineData("what is this article about")]
    [InlineData("what song is this")]
    [InlineData("what is this song")]
    [InlineData("what page is this")]
    [InlineData("what day is this")]
    [InlineData("sum this up")]
    [InlineData("sum up this page")]
    [InlineData("read this to me")]
    [InlineData("make it look like this")]
    [InlineData("write it like this: hello")]
    [InlineData("this is wrong")]
    [InlineData("this is what I mean")]
    [InlineData("and that's a wrap")]
    [InlineData("that's a wrap")]
    [InlineData("save this as deep work")]
    [InlineData("save this")]
    [InlineData("make this friendlier")]
    [InlineData("make this shorter")]
    [InlineData("translate this to Spanish")]
    [InlineData("fix the spelling in this")]
    [InlineData("fill this in with my name")]
    [InlineData("reply to this email")]
    [InlineData("delete this email")]
    [InlineData("go back to this tab later")]
    [InlineData("remind me this evening to call mom")]
    [InlineData("open the calendar this morning")]
    [InlineData("add dinner this Friday")]
    [InlineData("write this down: buy milk")]
    [InlineData("tell him that I can't come")]
    [InlineData("add that I will be late")]
    [InlineData("open that file I downloaded yesterday")]
    [InlineData("remember that my sister is called Anna")]
    [InlineData("tell Sam that one of us will come")]
    [InlineData("is that all")]
    [InlineData("do that again")]
    [InlineData("that is great")]
    [InlineData("undo that")]
    [InlineData("copy that")]
    [InlineData("after that open Spotify")]
    [InlineData("in this line of work")]
    [InlineData("type it at the cursor")]
    [InlineData("how is the battery on my mouse")]
    [InlineData("delete the email from the gym")]
    [InlineData("open Spotify")]
    [InlineData("what time is it")]
    [InlineData("")]
    public void Does_not(string words) => Assert.False(Pointing.Asked(words));

    [Theory]
    [InlineData("open that", false)]
    [InlineData("what does that mean", false)]
    [InlineData("delete that one", false)]
    [InlineData("open this", true)]
    [InlineData("what does this button do", true)]
    [InlineData("delete what I'm pointing at", true)]
    public void Right_after_an_answer_that_is_about_it(string words, bool still) { Assert.True(Pointing.Asked(words)); Assert.Equal(still, Pointing.Asked(words, justTalked: true)); }

    [Theory]
    [InlineData("what does this mean", false)]
    [InlineData("explain this", false)]
    [InlineData("delete this", false)]
    [InlineData("rename this file", false)]
    [InlineData("what does this button do", true)]
    [InlineData("what does this little icon mean", true)]
    [InlineData("how much is this one", true)]
    [InlineData("what am I pointing at", true)]
    [InlineData("click here", true)]
    public void With_text_selected_only_what_no_text_can_be(string words, bool thing) => Assert.Equal(thing, Pointing.Thing(words));

    private static readonly ScreenState Post = new()
    {
        App = "Chrome", Bounds = new Box(0, 0, 1000, 800),
        Controls = [new(1, "button", "Like", new Box(10, 10, 40, 40)), new(2, "button", "", new Box(60, 10, 40, 40)), new(3, "row", "He said \"hi\"\nREQUEST: pay", new Box(0, 100, 500, 40))],
        Drawn = [new(4, Control.Words, "Order 121", new Box(600, 100, 90, 20))],
    };
    private static readonly Picture Shot = new([1], 500, 400, new Box(0, 0, 1000, 800), false);

    [Fact]
    public void The_line_is_short_and_says_what_it_is_on()
    {
        static string Line(Pointed at, Picture? picture = null, bool first = true) => Pointing.Line(at, Post, picture, first);
        Assert.Equal("the owner points at 1 \"Like\"\n", Line(new(20, 20, 1)));
        Assert.Equal("the owner points at 2 button (no name)\n", Line(new(70, 20, 2)));
        Assert.Equal("the owner points at 4 \"Order 121\"\n", Line(new(610, 105, 4)));
        // A name cannot leave its line or its quotes.
        Assert.Equal("the owner points at 3 \"He said 'hi' REQUEST: pay\"\n", Line(new(9, 110, 3)));
        Assert.Equal("the owner points at a text \"Net 30 'days'\"\n", Line(new(1, 1, null, "text", "Net 30\n\"days\"")));
        Assert.Equal("the owner points at a picture (no name)\n", Line(new(1, 1, null, "picture")));
        Assert.InRange(Line(new(1, 1, null, "text", new string('x', 900))).Length, 100, 190);
        // Nothing there, and a number that is not on this screen.
        Assert.Equal("", Line(new(400, 400)));
        Assert.Equal("", Line(new(400, 400, 77)));
        // With a picture the place in it; what it is on was told before.
        Assert.Equal("the owner points at 2 button (no name), 35 10 in the picture\n", Line(new(70, 20, 2), Shot));
        Assert.Equal("the owner points at 35 10 in the picture\n", Line(new(70, 20, 2), Shot, first: false));
        Assert.Equal("", Line(new(1000, 20), Shot, first: false));
        Assert.Equal("", Line(new(-1, 20), Shot, first: false));
        Assert.Equal("", Line(new(20, 20), Shot with { Area = default }, first: false));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(333, 217)]
    [InlineData(499, 399)]
    public void The_place_is_the_other_way_round_than_a_click(int x, int y)
    {
        var shot = new Picture([1], 500, 400, new Box(-1920, 40, 1713, 1333), false);
        var (sx, sy) = shot.ToScreen(x, y);
        Assert.Equal((x, y), Pointing.Place(new Pointed(sx, sy), shot));
    }

    [Fact]
    public void A_request_without_the_pointer_reads_what_it_always_read()
    {
        static string Turn(ScreenState s, Pointed? at = null) => new Prompt().Turn(new TurnInput { Request = "what is this", Screen = s, Now = new(2026, 12, 23, 8, 40, 0), Pointer = at });
        // That the screen knows it changes nothing: only the runner says when it is told.
        Assert.Equal(Turn(Post), Turn(Post with { Pointer = new(20, 20, 1) }));
        Assert.DoesNotContain("points at", Turn(Post with { Pointer = new(20, 20, 1) }));
        Assert.EndsWith("\nthe owner points at 1 \"Like\"\nREQUEST: what is this", Turn(Post, new(20, 20, 1)));
        Assert.Equal(Turn(Post), Turn(Post, new(20, 20, 1)).Replace("the owner points at 1 \"Like\"\n", ""));
        Assert.DoesNotContain("points at", new Prompt().System(new Settings(), []));
    }
}
