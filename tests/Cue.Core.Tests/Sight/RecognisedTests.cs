using Cue.Core.Sight;

namespace Cue.Core.Tests.Sight;

public class RecognisedTests
{
    private static readonly Box Window = new(0, 0, 1600, 1000);

    /// <summary>Words as recognition gives them: ten pixels a letter, eight between two words. A bar is a gap of sixty.</summary>
    private static IReadOnlyList<Word> Line(string text, double x = 100, double y = 100, double h = 20)
    {
        List<Word> words = [];
        foreach (var w in text.Split(' '))
        {
            if (w == "/") { x += 60; continue; }
            words.Add(new(w, new(x, y, w.Length * 10, h)));
            x += w.Length * 10 + 8;
        }
        return words;
    }

    private static string[] Shown(IReadOnlyList<Word>[] lines, Told[]? told = null, Box[]? secret = null) => [.. Recognised.Keep(lines, told ?? [], secret ?? [], Window).Lines.Select(l => l.Text)];

    [Fact]
    public void A_line_has_its_words_and_their_place()
    {
        var kept = Recognised.Keep([Line("Launch on Friday", 40, 300)], [], [], Window);
        Assert.Equal([("Launch on Friday", new Box(40, 300, 156, 20))], kept.Lines);
        Assert.False(kept.Cut);
    }

    [Fact]
    public void Buttons_side_by_side_are_two() => Assert.Equal(["Cancel", "Pay now"], Shown([Line("Cancel / Pay now")]));

    [Fact]
    public void Reading_order() => Assert.Equal(["Name", "Price", "Desk", "120"], Shown([Line("120", 500, 141), Line("Desk", 100, 140), Line("Price", 500, 99), Line("Name", 100, 100)]));

    [Fact]
    public void What_the_app_told_is_not_said_twice()
    {
        Told[] told = [new(new(90, 95, 100, 30), 6, false), new(new(0, 0, 1600, 1000), 4, false)];
        Assert.Equal(["Slide two"], Shown([Line("Insert"), Line("Slide two", 400, 500)], told));
        // A window that describes itself is left as it is, also when it was looked at.
        Assert.Empty(Shown([Line("Insert")], told));
    }

    [Fact]
    public void Icons_and_hidden_letters_are_nothing() => Assert.Equal(["7", "OK"], Shown([Line("Q", 10, 10), Line("...", 10, 50), Line("oooooooo", 10, 90), Line("• • • •", 10, 130), Line("7", 10, 170), Line("OK", 10, 210)]));

    [Fact]
    public void A_private_place_is_left_out() => Assert.Equal(["Name"], Shown([Line("Name", 100, 100), Line("hunter2", 100, 200)], secret: [new(90, 190, 300, 40)]));

    [Theory]
    [InlineData("Password", 100, 100, "hunter2", 100, 135)]
    [InlineData("Password", 100, 100, "hunter2", 300, 102)]
    [InlineData("PIN", 100, 100, "4711", 100, 140)]
    [InlineData("Card number", 100, 100, "4111 1111 1111 1111", 100, 130)]
    [InlineData("Passwort", 100, 100, "geheim9", 260, 100)]
    public void Nothing_beside_the_word_password(string name, double x, double y, string value, double vx, double vy) =>
        Assert.Equal([name, "Remember me"], Shown([Line(name, x, y), Line(value, vx, vy), Line("Remember me", 100, 260)]));

    [Fact]
    public void Nor_behind_it() => Assert.Equal(["Password:", "Forgot your password? Reset it here today"], Shown([Line("Password: hunter2"), Line("Forgot your password? Reset it here today", 100, 300)]));

    [Theory]
    [InlineData("PIN 4711", "PIN")]
    [InlineData("Password hunter2", "Password")]
    [InlineData("Card number: 4111 1111 1111 1111", "Card number:")]
    [InlineData("Pin to taskbar", "Pin to taskbar")]
    [InlineData("Password manager", "Password manager")]
    [InlineData("Forgot password?", "Forgot password?")]
    public void A_name_and_its_content_on_one_line(string line, string shown) => Assert.Equal([shown], Shown([Line(line)]));

    [Theory]
    [InlineData("Password", true)]
    [InlineData("Enter your new password", true)]
    [InlineData("Password *", true)]
    [InlineData("Password (required)", true)]
    [InlineData("Security code", true)]
    [InlineData("Pin to taskbar", false)]
    [InlineData("Forgot password?", false)]
    [InlineData("How to choose a good password", false)]
    [InlineData("Insert", false)]
    public void Names_of_private_fields(string text, bool secret) => Assert.Equal(secret, Recognised.NamesSecret(text));

    [Fact]
    public void There_is_a_most_and_it_says_so()
    {
        var many = Recognised.Keep([.. Enumerable.Range(0, 300).Select(i => Line($"Row {i}", 100, i * 30))], [], [], Window with { H = 9000 });
        Assert.Equal(Recognised.MostLines, many.Lines.Count);
        Assert.True(many.Cut);
        var long_ = Recognised.Keep([.. Enumerable.Range(0, 60).Select(i => Line(string.Join(' ', Enumerable.Repeat("lorem", 30)), 100, i * 30))], [], [], Window with { H = 9000, W = 3000 });
        Assert.True(long_.Cut);
        Assert.True(long_.Lines.Sum(l => l.Text.Length) <= Recognised.MostLetters);
    }

    // ---- still there ----

    [Fact]
    public void Found_again_where_it_stands_now()
    {
        var was = new Box(400, 500, 60, 20);
        Assert.Equal(new Box(406, 508, 60, 20), Recognised.Still("Insert", was, [Line("Insert", 406, 508)]));
        // Cut at other gaps this time.
        Assert.Equal(new Box(400, 500, 60, 20), Recognised.Still("Insert", was, [Line("Edit View Insert Format", 304, 500)]));
        Assert.Equal(new Box(400, 500, 60, 20), Recognised.Still("Insert", was, [Line("lnsert", 400, 500)]));
    }

    [Fact]
    public void Not_when_the_page_has_moved_on()
    {
        var was = new Box(400, 500, 60, 20);
        Assert.Null(Recognised.Still("Insert", was, []));
        Assert.Null(Recognised.Still("Insert", was, [Line("Delete", 400, 500)]));
        // The same word, but two lines further down.
        Assert.Null(Recognised.Still("Insert", was, [Line("Insert", 400, 540)]));
        Assert.Null(Recognised.Still("Insert", was, [Line("Insert", 600, 500)]));
    }

    [Fact]
    public void The_nearest_of_two() => Assert.Equal(400, Recognised.Still("Open", new(402, 500, 40, 20), [Line("Open", 450, 500), Line("Open", 400, 500)])!.Value.X);

    [Theory]
    [InlineData("Insert", "lnsert", true)]
    [InlineData("Modern", "Modem", true)]
    [InlineData("Launch the new store on Friday", "Launch the new stcre on Friday", true)]
    // A letter of difference in a short word is another word, and another number is another row.
    [InlineData("Save", "Safe", false)]
    [InlineData("Pay the invoice 4712 by Friday", "Pay the invoice 4713 by Friday", false)]
    [InlineData("Undo", "Redo", false)]
    [InlineData("Approve invoice 1001", "Approve invoice 1011", false)]
    [InlineData("Open invoice 10234", "Open invoice 11234", false)]
    [InlineData("Approve vendor A", "Approve vendor B", false)]
    [InlineData("Message to Joe Smith", "Message to Jon Smith", false)]
    [InlineData("Sync is now active", "Sync is not active", false)]
    [InlineData("You can edit this page", "You can't edit this page", false)]
    [InlineData("Mail", "Mall", false)]
    [InlineData("Pay lnvoice 1001", "Pay Invoice 1001", true)]
    [InlineData("De1ete account", "Delete account", true)]
    [InlineData("", "", false)]
    public void The_same_words(string a, string b, bool same) => Assert.Equal(same, Recognised.Same(a, b));
}
