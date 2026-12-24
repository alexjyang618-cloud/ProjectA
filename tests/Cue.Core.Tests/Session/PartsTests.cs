using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>The parts of a list that was scrolled, put together again. A line too few would give everybody after it the value of somebody else.</summary>
public class PartsTests
{
    private static string L(string s) => s.Replace(" / ", "\n");
    private static string Join(string a, string b, bool top = false, bool up = false) => Parts.Join(L(a).Replace("?", Parts.Gap), L(b), top, up).Replace("\n", " / ").Replace(Parts.Gap, "?");

    [Theory]
    // Values that repeat stay where they are.
    [InlineData("Ann / 5 / Bob / 5 / Cara / 7", "Cara / 7 / Dan / 5 / Eve / 9", "Ann / 5 / Bob / 5 / Cara / 7 / Dan / 5 / Eve / 9")]
    // A heading that stays on top, and a line that stays at the bottom.
    [InlineData("Name / Points / Ann 5 / Bob 5 / Cara 7", "Name / Points / Bob 5 / Cara 7 / Dan 5", "Name / Points / Ann 5 / Bob 5 / Cara 7 / Dan 5")]
    [InlineData("Ann 5 / Bob 5 / Cara 7 / Ready", "Bob 5 / Cara 7 / Dan 5 / Ready", "Ann 5 / Bob 5 / Cara 7 / Dan 5 / Ready")]
    [InlineData("Name / Ann 5 / Bob 5 / Cara 7 / Ready", "Name / Bob 5 / Cara 7 / Dan 5 / Ready", "Name / Ann 5 / Bob 5 / Cara 7 / Dan 5 / Ready")]
    // Back up again: nothing new.
    [InlineData("a1 / a2 / a3 / a4", "a2 / a3", "a1 / a2 / a3 / a4")]
    [InlineData("a2 / a3", "a1 / a2 / a3 / a4", "a1 / a2 / a3 / a4")]
    // They do not touch, and one line that is the same may be chance.
    [InlineData("a1 / a2", "a5 / a6", "a1 / a2 / ? / a5 / a6")]
    [InlineData("Ann / 5", "5 / Zoe", "Ann / 5 / ? / 5 / Zoe")]
    [InlineData("Ann / here / Bob / here", "here / Zoe / here", "Ann / here / Bob / here / ? / here / Zoe / here")]
    [InlineData("Bob / Mia", "Mia / Sam", "Bob / Mia / Sam")]
    [InlineData("A14: Samuel Mensah / A15: Clara Jensen", "A15: Clara Jensen / A16: Ivan Petrov", "A14: Samuel Mensah / A15: Clara Jensen / A16: Ivan Petrov")]
    // The part between two long jumps comes last.
    [InlineData("a1 / a2 / ? / a7 / a8", "a3 / a4", "a1 / a2 / ? / a7 / a8 / ? / a3 / a4")]
    [InlineData("a1 / a2 / ? / a7 / a8", "a1 / a2 / a3 / a4", "a1 / a2 / a3 / a4 / ? / a7 / a8")]
    [InlineData("a1 / a2 / a3 / ? / a7 / a8 / a9", "a2 / a3 / a4 / a5 / a6 / a7 / a8", "a1 / a2 / a3 / a4 / a5 / a6 / a7 / a8 / a9")]
    public void Only_what_both_show_is_left_out(string known, string part, string whole) =>
        Assert.Equal(whole, Join(known, part));

    [Fact]
    public void From_the_end_up_to_the_top()
    {
        Assert.Equal("a1 / a2 / a3 / a4 / a5", Join("a3 / a4 / a5", "a1 / a2 / a3 / a4"));
        Assert.Equal("a1 / a2 / ? / a8 / a9", Join("a8 / a9", "a1 / a2", top: true));
        Assert.Equal("a1 / a2 / ? / a5 / a6 / ? / a8 / a9", Join("a1 / a2 / ? / a8 / a9", "a5 / a6", up: true));
        Assert.Equal("a4 / a5 / ? / a8 / a9", Join("a8 / a9", "a4 / a5", up: true));
    }

    [Fact]
    public void Pages_of_a_list_are_pages_and_the_same_form_for_the_next_item_is_not()
    {
        static ScreenState On(string url, string text, double? at = null, bool form = false) =>
            new() { App = "Chrome", Exe = "chrome.exe", Handle = 1, Url = url, ScrolledTo = at, Text = text, Controls = form ? [new(1, "field", "Name", default)] : [] };
        var run = new Run(1, "x", false);
        run.Read(On("https://a.b/list?page=1", "first")); run.Read(On("https://a.b/list?page=2", "second"));
        run.Read(On("https://a.b/person?id=1", "Ann", 0)); run.Read(On("https://a.b/person?id=2", "Bob", 30));
        for (var i = 0; i < 9; i++) run.Read(On("https://a.b/new?n=" + i, "form " + i, form: true));
        Assert.Equal(["first", "second", "Ann", "Bob", "form 8"], run.Pages.Select(Run.TextOf));
    }

    [Fact]
    public void A_page_that_is_too_long_says_that_it_is_cut_and_all_together_have_a_limit()
    {
        static ScreenState Part(int k, int window = 1) => new()
        {
            App = "Excel", Handle = window, ScrolledTo = k * 5, MoreAbove = k > 0, MoreBelow = k < 9,
            Text = string.Join('\n', Enumerable.Range(k * 65, 70).Select(j => $"Person {j}, person{j}@example.org, Department {j % 7}, Berlin office")),
        };
        var run = new Run(1, "x", false);
        for (var k = 0; k < 6; k++) run.Read(Part(k));
        Assert.Contains("Person 394,", Run.TextOf(run.Pages[0]));
        for (var k = 6; k < 10; k++) run.Read(Part(k));
        Assert.True(run.Pages[0].MoreBelow);
        Assert.InRange(Run.TextOf(run.Pages[0]).Length, 1, Run.MostPage);
        for (var w = 2; w < 9; w++) run.Read(Part(0, w));
        Assert.InRange(run.Pages.Sum(p => Run.TextOf(p).Length), 1, Run.MostPages);
        Assert.InRange(run.Pages.Count, 2, 7);
    }
}
