using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

public class HandHintsTests
{
    private static readonly ScreenState Mail = new() { App = "Outlook", Exe = "outlook.exe" }, Folder = new() { App = "File Explorer", Exe = "explorer.exe" };

    public static TheoryData<string> Several =>
    [
        "select the first three files", "select the last 12 rows", "highlight rows 4 through 9", "select both files", "select a.pdf and the other two files", "Select these, please", "highlight cells B2 to B9",
        "select everything except the invoice", "mark those", "select the photos from Lisbon", "select all the photos from Lisbon", "select several mails", "select line two to line eight",
    ];
    public static TheoryData<string> InFolders => ["delete the first three files", "move the two newest pdfs to documents", "copy the last 4 screenshots", "zip these three documents", "open the last two", "delete both of them", "print the first five pages of the two pdfs"];
    public static TheoryData<string> Neither =>
    [
        "select Canada", "select the first paragraph", "select all", "select everything", "select all the files here", "select all files", "mark this as done", "mark all mails as read", "mark the last two as read", "open the file", "delete this file",
        "make a folder called photos", "delete the old draft of my thesis", "what is in this folder", "volume three", "timer for ten minutes", "how many files are there", "set the quantity to two", "sum up the last three mails", "choose the blue one",
    ];
    public static TheoryData<string> Tips =>
    [
        "what does this icon do", "what does the third button from the left do", "What's this button for?", "what is that symbol", "what do these icons mean", "hover over Insert", "hover the Arrange menu", "put the mouse over the price", "what does the tooltip say",
        "move my cursor over the first photo", "what would this button do", "what are those little icons for",
    ];
    public static TheoryData<string> NoTips =>
    [
        "what does this say", "what does she want from me", "what does the button say", "click the button", "where is the like button", "what is the capital of Peru", "what does this word mean", "open the icon folder", "put the cursor there", "move the window over", "what's the weather",
        "press the red button", "what is on my screen",
    ];

    [Theory, MemberData(nameof(Several))] public void Said_that_several_are_to_be_selected(string words) { Assert.True(HandHints.Many(words, Mail)); Assert.True(HandHints.Many(words, Folder)); }
    [Theory, MemberData(nameof(InFolders))] public void A_number_of_files_counts_where_files_are(string words) { Assert.True(HandHints.Many(words, Folder)); Assert.False(HandHints.Many(words, Mail)); }
    [Theory, MemberData(nameof(Neither))] public void One_thing_or_all_or_something_else(string words) { Assert.False(HandHints.Many(words, Folder)); Assert.False(HandHints.Many(words, Mail)); }
    [Theory, MemberData(nameof(Tips))] public void Asked_what_something_is_for(string words) => Assert.True(HandHints.Rests(words));
    [Theory, MemberData(nameof(NoTips))] public void Not_a_word_of_pointing(string words) => Assert.False(HandHints.Rests(words));

    [Fact]
    public void Only_the_first_turn_of_such_a_request_reads_more()
    {
        string Turn(string request, bool first = true) => new Prompt().Turn(new TurnInput { Request = request, Screen = Folder, First = first });
        Assert.Contains(HandHints.Several + "\nREQUEST: select the first three files", Turn("select the first three files"));
        Assert.Contains(HandHints.Hover + "\nREQUEST: what does this icon do", Turn("what does this icon do"));
        Assert.DoesNotContain("hover", Turn("what does this icon do", first: false));
        // Everybody else reads the words they always read, in the rules too.
        Assert.EndsWith("\nREQUEST: open the file", Turn("open the file"));
        Assert.Equal(Turn("open the file"), Turn("select the first three files").Replace(HandHints.Several + "\n", "").Replace("select the first three files", "open the file"));
        Assert.DoesNotContain("hover", new Prompt().System(new Settings(), []));
        Assert.DoesNotContain("shift takes", new Prompt().System(new Settings(), []));
    }

    [Fact]
    public void What_the_hints_teach_is_what_the_parser_knows()
    {
        Assert.Equal(new Step.Click(9, "Last one", Held: HeldKey.Shift), StepParser.Parse("click 9 \"Last one\" shift"));
        Assert.Equal(new Step.Click(6, "Another", Held: HeldKey.Ctrl), StepParser.Parse("click 6 \"Another\" ctrl"));
        Assert.Equal(new Step.Hover(4, "Insert"), StepParser.Parse("hover 4 \"Insert\""));
    }
}

public class HeldClickTests
{
    public static TheoryData<string, Step> Forms => new()
    {
        { "click 4 \"Report.pdf\" ctrl", new Step.Click(4, "Report.pdf", Held: HeldKey.Ctrl) }, { "click 9 \"Last row\" shift", new Step.Click(9, "Last row", Held: HeldKey.Shift) },
        { "Click 9 “Last row” Shift", new Step.Click(9, "Last row", Held: HeldKey.Shift) }, { "click 9 shift", new Step.Click(9, Held: HeldKey.Shift) }, { "click 4 \"a\" control", new Step.Click(4, "a", Held: HeldKey.Ctrl) },
        { "click 4 \"a\" with ctrl", new Step.Click(4, "a", Held: HeldKey.Ctrl) }, { "click 4 \"a\" +shift", new Step.Click(4, "a", Held: HeldKey.Shift) }, { "ctrl+click 4 \"a\"", new Step.Click(4, "a", Held: HeldKey.Ctrl) },
        { "shift-click 4 \"a\"", new Step.Click(4, "a", Held: HeldKey.Shift) }, { "point 640 210 \"third photo\" ctrl", new Step.Point(640, 210, "third photo", Held: HeldKey.Ctrl) },
        { "click 640 210 \"third photo\" shift", new Step.Point(640, 210, "third photo", Held: HeldKey.Shift) },
        // Names that only sound like it.
        { "click 4 \"Shift\"", new Step.Click(4, "Shift") }, { "click 4 \"Ctrl\"", new Step.Click(4, "Ctrl") }, { "click 4 \"Night shift\"", new Step.Click(4, "Night shift") }, { "click 4 Night shift", new Step.Click(4, "Night shift") },
        { "click 4 \"Say \"hi\" ctrl\"", new Step.Click(4, "Say \"hi\" ctrl") }, { "right 4 \"a\"", new Step.Click(4, "a", ClickKind.Right) },
        { "hover 4 \"Insert\"", new Step.Hover(4, "Insert") }, { "hover 4", new Step.Hover(4) }, { "Hover 4 “Insert”", new Step.Hover(4, "Insert") }, { "hover 12 \"Hover me\"", new Step.Hover(12, "Hover me") },
    };

    [Theory, MemberData(nameof(Forms))] public void Read(string line, Step step) => Assert.Equal(step, StepParser.Parse(line));

    [Theory]
    [InlineData("double 4 \"a\" ctrl")] [InlineData("right 4 \"a\" shift")] [InlineData("ctrl+click")] [InlineData("ctrl+click \"a\"")] [InlineData("ctrl+click 4 Save as")] [InlineData("hover")] [InlineData("hover \"Insert\"")]
    [InlineData("hover 4 \"Insert\" ctrl")] [InlineData("hover 640 210 \"Insert\"")] [InlineData("Hover over 4 and wait.")] [InlineData("putback")] [InlineData("put it back")]
    public void No_step(string line) => Assert.Null(StepParser.Parse(line));

    [Fact]
    public void A_hover_ends_the_turn_and_a_click_does_not()
    {
        Assert.True(new Step.Hover(4).NeedsTurn);
        Assert.False(new Step.Click(4, Held: HeldKey.Ctrl).NeedsTurn);
        Assert.Equal([new Step.Click(1, "a"), new Step.Click(3, "c", Held: HeldKey.Shift)], StepParser.ParseLine("click 1 \"a\" | click 3 \"c\" shift"));
    }

    [Theory]
    [InlineData("a\r\nb", "a\nb", true)] [InlineData("a b", "a\u00a0b", true)] [InlineData("a\n", "a", true)] [InlineData("a\rb\v", "a\nb", true)] [InlineData("a", "A", false)] [InlineData("a b", "ab", false)] [InlineData("", "a", false)] [InlineData(" a", "a", false)]
    public void Texts_that_are_the_same(string a, string b, bool same) => Assert.Equal(same, FieldText.Same(a, b));

    [Fact]
    public void A_field_may_write_it_in_its_own_way()
    {
        Assert.True(FieldText.Holds("555-0100", "5550100", after: "555-0100"));
        Assert.False(FieldText.Holds("555-0101", "5550100", after: "555-0100"));
        Assert.False(FieldText.Holds("", "x"));
        Assert.Equal(("Dear Ann,", "Leo"), FieldText.Ends("\nDear Ann,\r\nsee you.\r\n Leo \n\n"));
        Assert.Equal(("ab", "yz"), FieldText.Ends("abcxyz", 2));
        Assert.Equal(("a", "b"), FieldText.Ends("a😀😀b", 2));
        Assert.Equal(("", ""), FieldText.Ends(" \n "));
    }
}

public class SeveralChosenTests
{
    private static ScreenState Files(int handle = 7, params string[] on) => new()
    {
        App = "File Explorer", Exe = "explorer.exe", Title = "Documents - File Explorer", Handle = handle,
        Controls = [.. new[] { "a.pdf", "b.pdf", "c.pdf", "d.pdf", "e.pdf" }.Select((f, i) => new Control(i + 1, "listitem", f, new Box(0, 20 * i, 100, 20), on.Contains(f))), new Control(6, "button", "Delete", new Box(300, 0, 60, 20))],
    };
    private static Step.Click C(int n, HeldKey held = HeldKey.None) => new(n, null, ClickKind.Single, held);
    private static string Question(params (Step Step, ScreenState On)[] steps)
    {
        var safety = new Safety();
        foreach (var (step, on) in steps) Assert.Equal(Ruling.Allow, safety.Check(step, on, null, "tidy up", new Settings()).Ruling);
        var v = safety.Check(C(6), steps[^1].On, null, "tidy up", new Settings());
        Assert.Equal(Ruling.Ask, v.Ruling);
        return v.What;
    }
    private static void Names(string question, string all) { foreach (var f in (string[])["a", "b", "c", "d", "e"]) Assert.Equal(all.Contains(f[0]), question.Contains(f + ".pdf")); }

    [Fact] public void Ctrl_adds_and_takes_away() { var s = Files(); Names(Question((C(1), s), (C(3, HeldKey.Ctrl), s), (C(5, HeldKey.Ctrl), s)), "ace"); Names(Question((C(1), s), (C(3, HeldKey.Ctrl), s), (C(1, HeldKey.Ctrl), s)), "c"); }
    [Fact] public void Shift_takes_all_between() { var s = Files(); Names(Question((C(2), s), (C(4, HeldKey.Shift), s)), "bcd"); Names(Question((C(4), s), (C(2, HeldKey.Shift), s)), "bcd"); }
    [Fact] public void The_next_shift_counts_from_the_same_one() { var s = Files(); Names(Question((C(3), s), (C(5, HeldKey.Shift), s), (C(2, HeldKey.Shift), s)), "bc"); }
    [Fact] public void A_plain_click_begins_anew() { var s = Files(); Names(Question((C(1), s), (C(3, HeldKey.Ctrl), s), (C(4), s)), "d"); }
    [Fact] public void What_was_chosen_before_counts() { var s = Files(7, "b.pdf"); Names(Question((C(4, HeldKey.Ctrl), s)), "bd"); }
    [Fact] public void A_new_read_of_the_window_forgets_nothing() { Names(Question((C(1), Files()), (C(3, HeldKey.Ctrl), Files())), "ac"); Names(Question((C(1), Files()), (C(3, HeldKey.Shift), Files())), "abc"); }
    [Fact] public void Another_window_does() => Names(Question((C(1), Files()), (C(3, HeldKey.Ctrl), Files(8))), "c");
    private static string Pressed(params Step[] steps)
    {
        var (safety, s) = (new Safety(), Files());
        foreach (var step in steps) safety.Check(step, s, new Picture([], 800, 600, new Box(0, 0, 800, 600), true), "tidy up", new Settings());
        return safety.Check(new Step.Key(["delete"]), s, null, "tidy up", new Settings()).What;
    }
    /// <summary>Nobody can say which files these choose before the window is read again. The question must not name just the first.</summary>
    [Fact]
    public void After_a_key_or_a_place_in_the_picture_no_single_name_stands_for_all()
    {
        Assert.Equal("Delete “a.pdf”?", Pressed(C(1)));
        Assert.Equal("Delete what is selected?", Pressed(C(1), new Step.Key(["ctrl", "a"])));
        Assert.Equal("Delete what is selected?", Pressed(C(1), new Step.Key(["shift", "end"])));
        Assert.Equal("Delete what is selected?", Pressed(C(1), new Step.Type(null, "d")));
        Assert.Equal("Delete what is selected?", Pressed(C(1), new Step.Point(10, 90, "e.pdf", Held: HeldKey.Shift)));
        Assert.Equal("Delete “b.pdf”?", Pressed(C(1), new Step.Key(["ctrl", "a"]), C(2)));
    }
    [Fact]
    public void Many_files_are_counted_all()
    {
        var s = Files() with { Controls = [.. Enumerable.Range(1, 35).Select(i => new Control(i, "listitem", $"{i}.pdf", new Box(0, 20 * i, 100, 20))), new Control(36, "button", "Delete", new Box(300, 0, 60, 20))] };
        foreach (var last in new Step[] { new Step.Key(["delete"]), new Step.Click(36, "Delete") })
        {
            var safety = new Safety();
            foreach (var step in new[] { C(1), C(35, HeldKey.Shift) }) safety.Check(step, s, null, "tidy up", new Settings());
            var v = safety.Check(last, s, null, "tidy up", new Settings());
            Assert.Equal("Delete these 35 things?", v.What);
            Assert.Contains("and 15 more", v.Detail);
        }
    }
    /// <summary>The first file scrolled away before the Shift+click: what lies between has no name here.</summary>
    [Fact]
    public void A_range_that_begins_out_of_sight_says_at_least()
    {
        var after = Files() with { Controls = [.. Files().Controls.Skip(2)] };
        var safety = new Safety();
        safety.Check(C(1), Files(), null, "tidy up", new Settings());
        safety.Check(C(4, HeldKey.Shift), after, null, "tidy up", new Settings());
        Assert.StartsWith("Delete at least these ", safety.Check(new Step.Key(["delete"]), after, null, "tidy up", new Settings()).What);
    }
    [Fact] public void Without_a_known_start_it_counts_from_the_top() { var s = Files(); Names(Question((C(3, HeldKey.Shift), s)), "abc"); }
}
