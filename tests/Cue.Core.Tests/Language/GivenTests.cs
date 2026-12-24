using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

/// <summary>What a request was given stays known, however many screens come after it.</summary>
public class GivenTests
{
    private const string Secret = "the merger closes on friday at nine";
    private static readonly Settings Default = new();

    private static ScreenState Mail(string? text = Secret, int row = 0) => new() { App = "Outlook", Exe = "outlook.exe", Handle = 1, Text = text, Controls = [new(1, "button", "Reply " + row, default)] };
    private static ScreenState Form(int i, string host = "crm.example-app.io") => new() { App = "Google Chrome", Exe = "chrome.exe", Url = $"https://{host}/new", Handle = 2, Controls = [new(1, "field", "Name", default, null, "v" + i)] };
    private static Ruling Typed(Safety s, string text, ScreenState? into = null) => s.Check(new Step.Type(1, text), into ?? Form(9_999), null, "fill in the form", Default).Ruling;

    [Fact]
    public void A_text_from_another_window_is_asked_about_after_two_hundred_screens_of_the_form()
    {
        foreach (var screens in new[] { 0, 23, 24, 25, 200 })
        {
            var s = new Safety();
            s.Begin();
            s.Showing(Mail());
            for (var i = 0; i < screens; i++) s.Showing(Form(i));
            Assert.Equal(Ruling.Ask, Typed(s, Secret));
        }
    }

    [Fact]
    public void Also_when_the_window_with_the_text_is_seen_again_and_again_without_it()
    {
        var s = new Safety();
        s.Begin();
        s.Showing(Mail());
        for (var i = 0; i < 200; i++) { s.Showing(Mail(null, i + 1)); s.Showing(Form(i)); }
        Assert.Equal(Ruling.Ask, Typed(s, Secret));
    }

    [Fact]
    public void Also_when_the_form_is_read_every_time_and_when_there_are_many_pages()
    {
        var s = new Safety();
        s.Begin();
        s.Showing(Mail());
        for (var i = 0; i < 100; i++) s.Showing(Form(i) with { Text = "Name " + i });
        for (var i = 0; i < 60; i++) s.Showing(Form(i, $"site{i}.example"));
        Assert.Equal(Ruling.Ask, Typed(s, Secret));
    }

    [Fact]
    public void Many_facts_about_the_owner_do_not_push_it_out()
    {
        var s = new Safety();
        s.Begin();
        s.Showing(Mail());
        for (var i = 0; i < 60; i++) s.Gave($"the owner likes the number {i} very much", facts: true);
        Assert.Equal(Ruling.Ask, Typed(s, Secret));
    }

    [Fact]
    public void What_was_pushed_out_can_come_back()
    {
        var s = new Safety();
        s.Begin();
        var first = Form(0, "one.example") with { Text = Secret };
        s.Showing(first);
        for (var i = 1; i < 80; i++) s.Showing(Form(i, "one.example") with { Text = "page " + i });
        s.Showing(first);
        Assert.Equal(Ruling.Ask, Typed(s, Secret));
    }

    [Fact]
    public void The_words_of_the_form_itself_are_no_news_to_it()
    {
        var s = new Safety();
        s.Begin();
        s.Showing(Mail());
        s.Showing(Form(0) with { Text = "please write your full legal name here" });
        for (var i = 1; i < 200; i++) s.Showing(Form(i));
        Assert.Equal(Ruling.Allow, Typed(s, "please write your full legal name here"));
    }
}
