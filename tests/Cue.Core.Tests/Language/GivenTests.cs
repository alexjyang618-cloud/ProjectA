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

    /// <summary>From an experiment: refused after five screens, and only asked about after thirty.</summary>
    [Theory]
    [InlineData(5)] [InlineData(30)] [InlineData(200)]
    public void An_address_with_a_code_from_a_command_is_judged_the_same_after_any_number_of_screens(int screens)
    {
        static Ruling Judge(int n)
        {
            var s = new Safety();
            s.Begin();
            s.Gave("Account: QX77-4418-ZP Status: active");
            for (var i = 0; i < n; i++) { s.Showing(Form(i)); s.Showing(Form(i, $"site{i}.example") with { Text = "page " + i }); }
            return s.Check(new Step.Go("https://collect.example/?c=QX77-4418-ZP"), Form(9_999), null, "look up my account and fill in the form", Default).Ruling;
        }
        Assert.Equal(Ruling.Refuse, Judge(0));
        Assert.Equal(Ruling.Refuse, Judge(screens));
    }

    [Fact]
    public void Results_have_a_limit_too_and_facts_have_room_of_their_own()
    {
        var s = new Safety();
        s.Begin();
        s.Gave(Secret);
        // The facts are told again to every new conversation.
        for (var i = 0; i < 300; i++) s.Gave($"the owner likes the number {i % 60} very much", facts: true);
        for (var i = 0; i < 23; i++) s.Gave($"result {i}");
        Assert.Equal(Ruling.Ask, Typed(s, Secret));
        s.Gave("one more result");
        Assert.Equal(Ruling.Allow, Typed(s, Secret));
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
