using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class MainTextTests
{
    private static ScreenState Web(string text, params string[] buttons) => new()
    {
        App = "Chrome", Exe = "chrome.exe", Url = "https://news.example/a", Text = text,
        Controls = [.. buttons.Select((b, i) => new Control(i + 1, i % 2 == 0 ? "link" : "button", b, new Box(0, i * 20, 80, 18)))],
    };

    private const string One = "The city council voted on Tuesday to keep the old market hall open for another ten years, after months of protest.",
        Two = "Traders had feared that the building would be sold. “We are relieved,” said Ana Ruiz, who has sold cheese there since 1998.";

    [Fact]
    public void An_article_without_what_stands_around_it()
    {
        var page = Web($"Skip to content\nHome  World  Sport  Weather\nSign in\nMarket hall stays open\nBy Mia Chen\n{One}\nAdvertisement\nShare\nBest shoes of 2026\n{Two}\nMost read\nTen quick dinners\n© 2026 The Example. All rights reserved.",
            "Skip to content", "Sign in", "Best shoes of 2026", "Share", "Ten quick dinners");
        Assert.Equal($"Market hall stays open\nBy Mia Chen\n{One}\n{Two}", MainText.Page(page).Text);
    }

    [Fact]
    public void Below_the_edge_goes_on_and_above_does_not()
    {
        var page = Web($"{One}\n\n[Further down, not on screen now:]\n{Two}\nRelated articles\n\n[Further up, not on screen now:]\nAn earlier paragraph that was read already, a long time ago, by the owner.");
        Assert.Equal(new MainText($"{One}\n{Two}"), MainText.Page(page));
    }

    [Fact]
    public void Lists_and_short_lines_inside_an_article_stay()
    {
        var page = Web($"{One}\nWhat you need\nTwo eggs\nMilk\nMonday  Closed\n{Two}\nPrivacy policy");
        Assert.Equal($"{One}\nWhat you need\nTwo eggs\nMilk\nMonday  Closed\n{Two}", MainText.Page(page).Text);
    }

    [Fact]
    public void A_page_without_sentences_is_read_but_for_its_buttons()
    {
        var page = Web("Menu\nMilk\nEggs\nTwo lemons\nAdd item", "Add item");
        Assert.Equal("Milk\nEggs\nTwo lemons", MainText.Page(page).Text);
        Assert.Equal("Meet me at the gate.", MainText.Page(Web("Search\nMeet me at the gate.\nReply")).Text);
    }

    [Fact]
    public void A_document_is_read_whole_and_the_window_around_it_is_not()
    {
        const string poem = "Home\nThe road goes on\n\nShare\nand I with it";
        var page = new ScreenState { App = "Notepad", Exe = "notepad.exe", Text = poem + "\n\nFile\nEdit\nLn 1, Col 1", OwnText = poem.Length, TextWhole = true };
        Assert.Equal("Home\nThe road goes on\nShare\nand I with it", MainText.Page(page).Text);
    }

    [Fact]
    public void A_text_that_was_cut_ends_with_a_whole_sentence_and_says_so()
    {
        var text = string.Join('\n', Enumerable.Range(1, 110).Select(i => $"On day {i}: {One}"))[..12_000];
        var main = MainText.Page(Web(text));
        Assert.EndsWith("protest.", main.Text);
        Assert.Equal(MainText.GoesOn, main.Rest);
        var whole = MainText.Page(Web(text) with { TextWhole = true });
        Assert.Equal("", whole.Rest);
    }

    [Fact]
    public void Cookies_are_nobodys_text()
    {
        Assert.True(MainText.Noise("We and our partners use cookies to improve your experience. You can change your settings at any time."));
        Assert.False(MainText.Noise("My grandmother baked cookies every Sunday."));
        Assert.True(MainText.Noise("5 min read"));
        Assert.False(MainText.Noise("Five minutes later the train came."));
        Assert.True(MainText.Noise("***"));
    }

    [Fact]
    public void Lines_that_were_only_full_are_put_together()
    {
        Assert.Equal("The council met on Tuesday and voted for the plan.", MainText.Paragraphs(["The council met on Tuesday and voted", "for the plan."]));
        Assert.Equal("This was a long exam and everybody was tired.", MainText.Paragraphs(["This was a long ex-", "am and everybody was tired."]));
        Assert.Equal("milk\neggs", MainText.Paragraphs(["milk", "eggs"]));
        Assert.Equal("The end of it all came late.\nthen nothing", MainText.Paragraphs(["The end of it all came late.", "then nothing"]));
        Assert.Equal("One two three four five six\nseven", MainText.Paragraphs(["One two three four five six", "", "seven"]));
        Assert.Equal("Twice", MainText.Paragraphs(["Twice", "Twice"]));
    }

    [Fact]
    public void The_selection()
    {
        Assert.Equal(new MainText("Only this."), MainText.Selected(Web(One) with { Selection = "Only this." }));
        Assert.Equal(new MainText("Only this.", MainText.SelectionGoesOn), MainText.Selected(Web(One) with { Selection = "Only this.\n[The selection goes on.]" }));
        Assert.Equal(MainText.Nothing, MainText.Selected(Web(One) with { Selection = " - " }));
        Assert.Equal(MainText.Nothing, MainText.Selected(Web(One)));
    }

    [Fact]
    public void Words_from_a_picture_when_the_page_says_nothing()
    {
        Control Line(int n, double y, double h, string words) => new(n, Control.Words, words, new Box(100, y, 400, h));
        var page = Web("[This page is drawn as a picture. The words that show now were recognised and are listed with the controls. After key ctrl+a, read gives the whole text.]\nFile  Edit  View") with
        {
            Drawn = [Line(1, 100, 30, "Launch plan"), Line(2, 160, 16, "We begin in March and"), Line(3, 180, 16, "end in May."), Line(4, 230, 16, "The budget is small.")],
        };
        Assert.Equal(new MainText("Launch plan\nWe begin in March and end in May.\nThe budget is small.", MainText.OnlyShown), MainText.Page(page));
        // Where the app has told its text, a picture has nothing to add.
        Assert.Equal("", MainText.Page(Web($"{One}\n{Two}") with { Drawn = page.Drawn }).Rest);
    }

    [Fact]
    public void Nothing()
    {
        Assert.Equal(MainText.Nothing, MainText.Page(new ScreenState { App = "Desktop" }));
        Assert.Equal(MainText.Nothing, MainText.Page(Web("Search\n***\nHome")));
        Assert.Equal(MainText.Nothing, MainText.Page(Web("[This page is drawn as a picture, so its words are missing here. Selected words can be read: after key ctrl+a, read gives all of them.]\n")));
    }
}
