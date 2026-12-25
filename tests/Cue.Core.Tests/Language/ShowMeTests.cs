using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.Core.Tests.Language;

/// <summary>The line between "show me how" and "do it": a new word needs a row in the first list and must leave the second alone.</summary>
public class ShowMeTests
{
    [Theory]
    [InlineData("show me how to add a layer mask")]
    [InlineData("Can you show me how I export this?")]
    [InlineData("where do I change the margins?")]
    [InlineData("where is the mute button")]
    [InlineData("Where's the mute button?")]
    [InlineData("hey cue, where can I find the export settings")]
    [InlineData("okay so where are my saved searches")]
    [InlineData("tell me where I turn that off")]
    [InlineData("walk me through exporting this as a PDF")]
    [InlineData("guide me through the setup")]
    [InlineData("teach me how to make a pivot table")]
    [InlineData("which button do I press to buy this")]
    [InlineData("what do I click to go back")]
    [InlineData("I can't find the save button")]
    [InlineData("help me find the crop tool")]
    [InlineData("show me the export option")]
    [InlineData("take me through it step by step")]
    [InlineData("how do I add a mask, show me")]
    [InlineData("I want to do it myself, what do I press")]
    [InlineData("show me how you do that")]
    [InlineData("show me where you do it")]
    [InlineData("teach me how do you do it")]
    [InlineData("where's the like button")]
    [InlineData("where is the heart on this post")]
    [InlineData("where was the like button again")]
    [InlineData("can you tell me where the like button is")]
    [InlineData("do you know where the share button is on Instagram")]
    [InlineData("outline the like button")]
    [InlineData("Can you highlight the share button for me?")]
    [InlineData("circle the bookmark icon on this page")]
    [InlineData("draw a blue outline around the like button")]
    [InlineData("put a ring around the save button please")]
    [InlineData("find the like button")]
    [InlineData("which one is the like button")]
    [InlineData("which icon is for sharing")]
    [InlineData("tell me where to search for songs")]
    [InlineData("open spotify and then tell me where to search for songs")]
    [InlineData("open spotify and show me where the search is")]
    [InlineData("go to my mail and tell me where the archive button is")]
    [InlineData("open spotify and then outline the search bar")]
    [InlineData("open the photo, then highlight the like button")]
    [InlineData("highlight the search box")]
    public void It_is_to_be_shown(string words) => Assert.True(ShowMe.Asked(words));

    [Theory]
    [InlineData("show me the photo of the cat")]
    [InlineData("show me my calendar")]
    [InlineData("show me the email from Priya")]
    [InlineData("show the desktop")]
    [InlineData("how do I take a screenshot")]
    [InlineData("how do you say where is the train station in french")]
    [InlineData("did Priya say where the meeting is")]
    [InlineData("add a layer mask")]
    [InlineData("export this as a PDF")]
    [InlineData("click the mute button")]
    [InlineData("press the archive button")]
    [InlineData("write Sam where we meet")]
    [InlineData("find my lease")]
    [InlineData("find the export of last week and mail it to Sam")]
    [InlineData("open the wifi settings")]
    [InlineData("guide to Lisbon")]
    [InlineData("tell her where are we meeting is on the invite")]
    [InlineData("what does she want from me")]
    [InlineData("show me how to add a mask, no, just do it")]
    [InlineData("no, do it for me")]
    [InlineData("where is the export? you do it")]
    [InlineData("show me how this works. No, you do it")]
    [InlineData("show me how, or do it for me")]
    [InlineData("like this post")]
    [InlineData("click the like button")]
    [InlineData("find the save button and click it")]
    [InlineData("highlight the second paragraph")]
    [InlineData("highlight the title and press the bold button")]
    [InlineData("outline the plan for tomorrow")]
    [InlineData("circle back with Sam about the button")]
    [InlineData("draw a circle around the face")]
    [InlineData("draw a red box around the title")]
    [InlineData("which one is the cheapest")]
    [InlineData("tell Sam where the car is")]
    [InlineData("tell me where the meeting is")]
    [InlineData("where was the meeting held")]
    [InlineData("find the menu of the Italian place")]
    [InlineData("tell me where to eat in Lisbon")]
    [InlineData("tell me where to buy a charger")]
    [InlineData("where to search for cheap flights")]
    [InlineData("open spotify and then play some jazz")]
    [InlineData("copy the text and then highlight the first paragraph")]
    public void It_is_not(string words) => Assert.False(ShowMe.Asked(words));

    [Fact]
    public void No_plain_command_takes_such_words()
    {
        var router = new Router(() => ["Spotify", "Word", "Google Chrome", "Settings"], null, new RecentTalk(new SystemClock()), new SystemClock());
        foreach (var words in new[] { "show me how to use word", "where is the mute button", "walk me through settings", "show me how to mute the sound", "where do I change the volume", "teach me how to use chrome", "show me how to go back", "outline the like button", "find the like button", "where's the like button", "highlight the share button" })
            Assert.Null(router.Match(words, null));
    }

    [Theory]
    [InlineData("where is the archive button", true)]
    [InlineData("where do I change the margins", true)]
    [InlineData("show me where I turn the wifi off", true)]
    [InlineData("show me how to delete this", true)]
    [InlineData("show me how you do that", true)]
    [InlineData("outline the like button", true)]
    [InlineData("where's the like button", true)]
    [InlineData("tell me where the like button is", true)]
    [InlineData("where is the budget review", false)]       // a mail may have to be opened to answer it
    [InlineData("I can't find the link that Sam sent me", false)]
    [InlineData("where are my keys", false)]
    [InlineData("show me how to delete this, or no, you do it", false)]
    // An order first: that part is Cue's to do, so Claude decides what is done and what is shown.
    [InlineData("open spotify and show me where the search is", false)]
    [InlineData("open spotify and then tell me where the like button is", false)]
    [InlineData("search for miles davis, then show me where the like button is", false)]
    [InlineData("okay and show me how to delete this", true)]       // no order before it
    [InlineData("so where is the archive button", true)]
    public void The_clicks_are_the_owners(string words, bool theirs) => Assert.Equal(theirs, ShowMe.Theirs(words));

    [Theory]
    [InlineData("open spotify and then tell me where to search for songs", true)]
    [InlineData("open spotify and show me where the search is", true)]
    [InlineData("go to my mail, then tell me where the archive button is", true)]
    [InlineData("can you open spotify and after that show me how to make a playlist", true)]
    [InlineData("show me how to open spotify and then play a song", false)]     // the asking comes first: all of it is to be shown
    [InlineData("where is the archive button", false)]
    [InlineData("okay and show me how to delete this", false)]
    [InlineData("open spotify and then play some jazz", false)]                  // nothing is asked
    public void An_order_before_the_asking_is_for_Cue(string words, bool ordered) => Assert.Equal(ordered, ShowMe.Ordered(words));

    [Theory]
    [InlineData("done")]
    [InlineData("Done!")]
    [InlineData("okay, next")]
    [InlineData("carry on")]
    [InlineData("What's next?")]
    [InlineData("I did it")]
    [InlineData("I'm done")]
    [InlineData("and now?")]
    [InlineData("now what")]
    [InlineData("keep going")]
    [InlineData("I've clicked it")]
    public void It_was_done(string words) => Assert.True(ShowMe.Next(words));

    [Theory]
    [InlineData("open the next one")]
    [InlineData("stop")]
    [InlineData("okay")]
    [InlineData("next song")]
    [InlineData("I'm done with this mail, archive it")]
    public void It_was_not(string words) => Assert.False(ShowMe.Next(words));

    [Theory]
    [InlineData("I don't see it", true)]
    [InlineData("no, the other one", true)]
    [InlineData("what does that do", true)]
    [InlineData("which one", true)]
    [InlineData("open spotify", false)]
    [InlineData("write a mail to Sam", false)]
    [InlineData("where is the crop tool", false)]
    public void About_the_ring(string words, bool about) => Assert.Equal(about, ShowMe.About(words));

    private static readonly Control[] Bar = [new(1, "tab", "File", default), new(2, "tab", "Insert", default), new(3, "tab", "Layout", default), new(4, "button", "Save", default), new(5, "button", "Save as", default), new(6, "button", "", default), new(7, "button", "Close", default), new(8, "button", "Close", default)];

    [Theory]
    [InlineData("Click Layout to find the margins", 2, 3)]      // the words name another control
    [InlineData("Click Layout to find the margins", 3, null)]
    [InlineData("Click here, then Save", 1, null)]              // Save is not what is to be clicked now
    [InlineData("Click Save as", 4, null)]                      // the number fits, so it holds
    [InlineData("Click Save as", 1, 5)]                         // the longer name
    [InlineData("Click Insert, then Layout", 2, null)]
    [InlineData("Click Close", 6, null)]                        // two of them: nobody can tell
    [InlineData("Type a name", 1, null)]
    [InlineData("Click the Layout tab", 1, 3)]
    public void The_words_say_which_one_is_meant(string caption, int n, int? meant) => Assert.Equal(meant, ShowMe.Named(caption, Bar[n - 1], Bar)?.N);

    [Theory]
    [InlineData("show 12 \"Click Layer\"", 12, "Click Layer", 0, 0)]
    [InlineData("show 12 “Click Layer, then \\\"Mask\\\"”", 12, "Click Layer, then \"Mask\"", 0, 0)]
    [InlineData("show 640 210 \"Click here\"", null, "Click here", 640, 210)]
    [InlineData("show #4 \"Two\\nlines\"", 4, "Two lines", 0, 0)]
    public void It_parses(string line, int? n, string caption, int x, int y) => Assert.Equal(new Step.Show(n, caption, x, y), StepParser.Parse(line));

    [Theory]
    [InlineData("show 12")]
    [InlineData("show 12 \"\"")]
    [InlineData("show \"Click Layer\"")]
    [InlineData("show me the way")]
    [InlineData("show double 640 210 \"here\"")]
    [InlineData("Show 3 examples of it.")]
    public void It_does_not(string line) => Assert.Null(StepParser.Parse(line));

    [Fact]
    public void Only_such_a_request_reads_about_it()
    {
        TurnInput In(string request, bool first = true, Way before = Way.None) => new() { Request = request, Way = ShowMe.Of(request, before), First = first, Screen = ScreenState.None, Now = new(2026, 12, 23) };
        var prompt = new Prompt();
        Assert.DoesNotContain("show 12", prompt.System(new Settings(), []));
        Assert.Contains(ShowMe.Line, prompt.Turn(In("show me how to add a mask")));
        Assert.DoesNotContain("show 12", prompt.Turn(In("show me how to add a mask", first: false)));
        Assert.DoesNotContain("show 12", prompt.Turn(In("add a mask")));
        Assert.Contains(ShowMe.Line, prompt.Turn(In("what's next", true, Way.Theirs)));
        Assert.DoesNotContain("show 12", prompt.Turn(In("what's next")));
        Assert.Contains("show 640 210", prompt.Turn(In("show me how to add a mask", false) with { Picture = new([1], 640, 400, default, false) }));
    }

    private static Control C(int n, string role, string label) => new(n, role, label, new(0, 0, 10, 10));
    private static Control[] Checkout => [C(1, "tab", "Checkout - Shop"), C(2, "field", "Address and search bar"), C(3, "button", "Place order"), C(4, "button", "Place order and subscribe"), C(5, "link", "Back to the shop"), C(6, "button", "")];

    [Theory]
    [InlineData("Press Place order to buy this.", 3)]
    [InlineData("Click the Place order button, the third control.", 3)]
    [InlineData("press place order and subscribe", 4)]
    [InlineData("Click on Back to the shop.", 5)]
    public void Words_that_begin_with_what_to_press_name_the_control(string said, int n) => Assert.Equal(n, ShowMe.Told(said, Checkout)?.N);

    [Theory]
    [InlineData("The button is called Place order.")]
    [InlineData("Press Enter.")]
    [InlineData("Click Pay now.")]
    [InlineData("You can buy this with Place order.")]
    [InlineData("That was it.")]
    public void Other_words_name_none(string said) => Assert.Null(ShowMe.Told(said, Checkout));

    [Theory]
    [InlineData("Press Home.")]
    [InlineData("Click Insert, then Table.")]
    public void A_control_with_the_name_of_a_key_is_left_to_the_words(string said) => Assert.Null(ShowMe.Told(said, [C(1, "tab", "Home"), C(2, "tab", "Insert")]));

    [Fact]
    public void The_longest_name_counts_also_when_it_is_only_drawn()
    {
        Control[] all = [C(1, "button", "Place"), C(2, "tab", "Insert"), C(3, Control.Words, "Place order"), C(4, Control.Words, "Layout")];
        Assert.Equal(3, ShowMe.Told("Press Place order to buy this.", all)?.N);
        Assert.Equal(4, ShowMe.Named("Click Layout", all[1], all)?.N);
    }

    [Theory]
    [InlineData("which key do I press to delete this", true)]
    [InlineData("what's the shortcut for this", true)]
    [InlineData("which button do I press to buy this", false)]
    public void Keys_are_asked_for(string words, bool keys) => Assert.Equal(keys, ShowMe.Keys(words));

    [Theory]
    [InlineData("next", Way.Theirs, false, Way.Theirs)]
    [InlineData("next", Way.None, false, Way.None)]
    [InlineData("what's next", Way.Asked, false, Way.Asked)]
    [InlineData("open my calendar", Way.Theirs, false, Way.None)]
    [InlineData("do it for me", Way.Theirs, false, Way.None)]
    [InlineData("I don't see it", Way.Theirs, true, Way.Theirs)]    // added to the request it is about
    [InlineData("no, you do it", Way.Theirs, true, Way.None)]
    [InlineData("where is the budget review", Way.Theirs, false, Way.Asked)]
    [InlineData("open spotify and then tell me where to search for songs", Way.None, false, Way.Asked)]
    [InlineData("open spotify and show me where the search is", Way.None, false, Way.Asked)]
    [InlineData("show me where the search is", Way.None, false, Way.Theirs)]
    public void Who_does_the_clicking(string words, Way before, bool goesOn, Way way) => Assert.Equal(way, ShowMe.Of(words, before, goesOn));

    [Theory]
    [InlineData("show me how to open Spotify", "Spotify", true)]
    [InlineData("show me how to open the wifi settings", "settings:wifi", true)]
    [InlineData("show me how to add a table in Word", "Word", false)]
    [InlineData("show me how to open word documents from last week", "Word", false)]
    [InlineData("show me where I turn the wifi off", "settings:wifi", false)]
    // An opening that stands before the asking is an order, whatever follows it.
    [InlineData("open spotify and show me where the search is", "Spotify", false)]
    [InlineData("open spotify and then tell me where to search for songs", "Spotify", false)]
    [InlineData("go to settings and show me where the wifi switch is", "settings:wifi", false)]
    [InlineData("open word and show me how to open spotify", "Spotify", true)]
    [InlineData("open word and show me how to open spotify", "Word", false)]
    public void Opening_can_be_what_is_to_be_shown(string words, string what, bool it) => Assert.Equal(it, ShowMe.Opens(words, what));

    [Theory]
    [InlineData("where's the like button", "Like", true)]
    [InlineData("outline the like button", "Like", true)]
    [InlineData("tell me where the like button is", "Like", true)]
    [InlineData("where's the like button", "Share", false)]
    [InlineData("show me how to like this", "Like", false)]     // the first click need not be the whole way
    public void Once_it_was_pointed_out_there_is_nothing_more(string words, string label, bool found) => Assert.Equal(found, ShowMe.Found(words, label));

    [Fact]
    public void Two_controls_of_one_name_are_none() => Assert.Null(ShowMe.Told("Press Save.", [C(1, "button", "Save"), C(2, "button", "Save")]));
}
