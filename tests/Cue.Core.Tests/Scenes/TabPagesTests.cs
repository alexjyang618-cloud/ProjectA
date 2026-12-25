using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public class TabPagesTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
    private static Visit V(string title, string url, double daysAgo = 0) => new(title, url, Now.AddDays(-daysAgo));

    private static TabStrip Bar(string? address, params string[] tabs) => new() { WindowTitle = tabs[0] + " - Google Chrome", HasBar = true, Bar = address, Tabs = [.. tabs.Select((t, n) => (t, n == 0))] };

    private static TabStrip Dia(InFront? page, params string[] tabs) => new() { WindowTitle = "short", Pages = page is null ? [] : [page], ShortNames = true, MustAgree = true, Tabs = [.. tabs.Select(t => (t, false))] };

    private static string[] Urls(OpenPages open) => [.. open.Behind.Select(b => b.Url)];

    // ---- browsers whose tabs carry the title of the page -------------------------------------------------------------------

    [Fact]
    public void TabsAreFoundByTheirWholeTitle()
    {
        var open = TabPages.Read(Bar("a.example/x", "A", "B", "Gone"), [V("A", "https://www.a.example/x"), V("B", "https://b.example/"), V("B and more", "https://c.example/")], Now);
        Assert.Equal(("https://www.a.example/x", "A", 1), (open.Address, open.Title, open.Unknown));
        Assert.Equal(["https://b.example/"], Urls(open));
    }

    [Fact]
    public void ATitleThatFitsTwoPagesIsNoPage()
    {
        var open = TabPages.Read(Bar("https://a.example/", "A", "Inbox"), [V("Inbox", "https://mail.google.com/mail/u/0/"), V("Inbox", "https://mail.google.com/mail/u/1/", 2)], Now);
        Assert.Empty(open.Behind);
        Assert.Equal(1, open.Unknown);
    }

    [Fact]
    public void WhatWasThereLongAgoIsNotInTheWay()
    {
        var open = TabPages.Read(Bar("https://a.example/", "A", "Inbox"), [V("Inbox", "https://new.example/", 40), V("Inbox", "https://old.example/", 75)], Now);
        Assert.Equal(["https://new.example/"], Urls(open));
    }

    [Fact]
    public void TwoTabsWithOneNameAreTwoPagesWhenTheListKnowsTwo()
    {
        Visit[] visits = [V("Untitled document", "https://docs.example/1"), V("Untitled document", "https://docs.example/2", 1)];
        var both = TabPages.Read(Bar("https://a.example/", "A", "Untitled document", "Untitled document"), visits, Now);
        Assert.Equal((2, 0), (both.Behind.Count, both.Unknown));
        // One of them is in front: the other one is the other page.
        Assert.Equal(["https://docs.example/2"], Urls(TabPages.Read(Bar("https://docs.example/1", "Untitled document", "Untitled document"), visits, Now)));
        var three = TabPages.Read(Bar("https://a.example/", "A", "Untitled document", "Untitled document"), [.. visits, V("Untitled document", "https://docs.example/3")], Now);
        Assert.Equal((0, 2), (three.Behind.Count, three.Unknown));
    }

    [Fact]
    public void ThePageInFrontOpenTwiceIsNotUnknown()
    {
        var open = TabPages.Read(Bar("https://a.example/", "A", "A"), [V("A", "https://a.example/")], Now);
        Assert.Equal((0, 0), (open.Behind.Count, open.Unknown));
    }

    [Fact]
    public void EmptyTabsAreNotMissing() => Assert.Equal(0, TabPages.Read(Bar("https://a.example/", "A", "New Tab"), [], Now).Unknown);

    [Theory]
    [InlineData("https://www.google.com/search?q=cats&ei=1&ved=2", "https://google.com/search?q=cats&sca_esv=9", true)]
    [InlineData("https://www.google.com/search?q=cats", "https://google.com/search?q=dogs", false)]
    [InlineData("https://www.google.com/search?q=cats", "https://google.com/search?q=cats&udm=2", false)]
    [InlineData("https://a.example/x?utm_source=mail&id=4", "https://a.example/x?id=4", true)]
    [InlineData("https://a.example/x?gclid=3", "https://a.example/x/#part", true)]
    [InlineData("https://a.example/x?id=4", "https://a.example/x?id=5", false)]
    [InlineData("https://www.youtube.com/watch?v=abc&t=30s", "https://www.youtube.com/watch?v=abc&list=1", true)]
    [InlineData("https://www.youtube.com/watch?v=abc", "https://www.youtube.com/watch?v=abd", false)]
    public void OnePageCanHaveSeveralAddresses(string a, string b, bool same) => Assert.Equal(same, TabPages.SamePage(a, b));

    [Fact]
    public void TheNewestAddressOfOnePageCounts() =>
        Assert.Equal(["https://google.com/search?q=cats&ei=2"], Urls(TabPages.Read(Bar("https://a.example/", "A", "cats"), [V("cats", "https://google.com/search?q=cats&ei=1", 1), V("cats", "https://google.com/search?q=cats&ei=2")], Now)));

    [Fact]
    public void AnAddressThatIsBeingTypedLeavesThePagesBehindIt()
    {
        var open = TabPages.Read(Bar(null, "A", "B"), [V("A", "https://a.example/"), V("B", "https://b.example/")], Now);
        Assert.Null(open.Address);
        Assert.Equal(["https://b.example/"], Urls(open));
    }

    [Fact]
    public void WithoutABarThePagesOwnWordCountsWhenTheListAgrees()
    {
        var strip = new TabStrip { WindowTitle = "Something else", Pages = [new("Chat", "https://chat.example/"), new("Page name", "https://www.p.example/x#there")], Tabs = [] };
        var open = TabPages.Read(strip, [V("Another name", "https://www.p.example/x")], Now);
        Assert.Equal(("https://www.p.example/x", "Page name"), (open.Address, open.Title));
        Assert.Null(TabPages.Read(strip, [V("Page name", "https://q.example/")], Now).Address);
    }

    [Fact]
    public void AWindowTitleAloneNeedsExactlyOnePage()
    {
        Assert.Equal("https://a.example/", TabPages.Only("A", [V("A", "https://a.example/"), V("B", "https://b.example/")]));
        Assert.Null(TabPages.Only("A", [V("A", "https://a.example/"), V("A", "https://b.example/")]));
        Assert.Null(TabPages.Only("A", []));
    }

    // ---- Dia: tabs with short names of the browser's own -------------------------------------------------------------------

    [Fact]
    public void DiasTabsAreFoundByShortNames()
    {
        Visit[] visits =
        [
            V("Alan Turing - Wikipedia", "https://en.wikipedia.org/wiki/Alan_Turing"), V("Cue: how it is built | GitHub", "https://github.com/a/cue"), V("Best laptops of 2026 for students", "https://shop.example/best"),
            V("Trello", "https://trello.com/b/1"), V("(4) Kitchen ideas - Pinterest", "https://www.pinterest.com/kitchen"),
        ];
        var open = TabPages.Read(Dia(new("Alan Turing - Wikipedia", "https://en.wikipedia.org/wiki/Alan_Turing"), "GitHub", "Alan Turing", "Best laptops of 2026", "Kitchen ideas", "Nowhere"), visits, Now);
        Assert.Equal(("https://en.wikipedia.org/wiki/Alan_Turing", "Alan Turing - Wikipedia", 1), (open.Address, open.Title, open.Unknown));
        Assert.Equal(["https://github.com/a/cue", "https://shop.example/best", "https://www.pinterest.com/kitchen"], Urls(open));
    }

    [Theory]
    [InlineData("Quarterly report", true)]
    [InlineData("QUARTERLY REPORT", true)]
    [InlineData("Quarterly rep…", true)]
    [InlineData("Quarterly rep...", true)]
    [InlineData("Quarterly", true)]
    [InlineData("Quarterly re", false)]
    [InlineData("Finance team", true)]
    [InlineData("Google Docs", true)]
    [InlineData("docs.google.com", true)]
    [InlineData("Docs", false)]
    [InlineData("Sheets", false)]
    [InlineData("…", false)]
    [InlineData("", false)]
    public void HowAShortNameFits(string name, bool fits) =>
        Assert.Equal(fits ? 1 : 0, TabPages.Fitting(name, [V("Quarterly report draft - Finance team - Google Docs", "https://docs.google.com/document/d/1")], Now));

    [Theory]
    [InlineData("BBC", "https://www.bbc.co.uk/x", 1)]
    [InlineData("Co", "https://www.bbc.co.uk/x", 0)]
    [InlineData("X", "https://x.com/home", 1)]
    [InlineData("10", "http://10.0.0.1/", 0)]
    public void TheNameOfASite(string name, string url, int fits) => Assert.Equal(fits, TabPages.Fitting(name, [V("Something", url)], Now));

    [Fact]
    public void DiaNeverGuessesBetweenTwoPages()
    {
        Visit[] visits = [V("One - GitHub", "https://github.com/one"), V("Two - GitHub", "https://github.com/two", 9), V("A", "https://a.example/")];
        var open = TabPages.Read(Dia(new("A", "https://a.example/"), "A", "GitHub"), visits, Now);
        Assert.Empty(open.Behind);
        Assert.Equal(1, open.Unknown);
    }

    [Fact]
    public void OldPagesAreNotLookedAtForAShortName()
    {
        Visit[] visits = [V("One - GitHub", "https://github.com/one"), V("Two - GitHub", "https://github.com/two", 31), V("Lost - Old", "https://old.example/", 31), V("A", "https://a.example/")];
        var open = TabPages.Read(Dia(new("A", "https://a.example/"), "A", "GitHub", "Lost"), visits, Now);
        Assert.Equal(["https://github.com/one"], Urls(open));
        Assert.Equal(1, open.Unknown);
    }

    [Fact]
    public void ADiaWindowWhosePageIsNotInTheListTellsNothing()
    {
        // It may be private, and how Dia shows that is not known.
        var open = TabPages.Read(Dia(new("Secret", "https://secret.example/"), "Secret", "B"), [V("B", "https://b.example/")], Now);
        Assert.Null(open.Address);
        Assert.Empty(open.Behind);
        Assert.Equal(2, open.Unknown);
        // A page beside it that the list does have changes nothing.
        var beside = Dia(new("Secret", "https://secret.example/"), "Secret", "B") with { Pages = [new("Secret", "https://secret.example/"), new("B", "https://b.example/")] };
        Assert.Null(TabPages.Read(beside, [V("B", "https://b.example/")], Now).Address);
    }

    [Fact]
    public void ADiaWindowWithoutAPageInFrontStillHasItsTabs()
    {
        // Dia's own start page or a chat is in front: that is no web page.
        var open = TabPages.Read(Dia(null, "New Tab", "B"), [V("B", "https://b.example/")], Now);
        Assert.Null(open.Address);
        Assert.Equal(["https://b.example/"], Urls(open));
        Assert.Equal(0, open.Unknown);
    }

    [Fact]
    public void TheFrontTabIsNotCountedAsMissingWhateverItIsCalled()
    {
        Visit[] visits = [V("A long page name", "https://a.example/"), V("B", "https://b.example/")];
        var open = TabPages.Read(Dia(new("A long page name", "https://a.example/"), "Something made up", "B"), visits, Now);
        Assert.Equal((1, 0), (open.Behind.Count, open.Unknown));
        Assert.Equal(0, TabPages.Read(Dia(new("A long page name", "https://a.example/"), "Something made up"), visits, Now).Unknown);
        // The same page is open twice, once under a name that says nothing.
        Assert.Equal(0, TabPages.Read(Dia(new("A long page name", "https://a.example/"), "A long page name", "A long page name"), visits, Now).Unknown);
    }

    [Fact]
    public void ADiaThatSaysWhichTabIsInFrontIsBelieved()
    {
        var strip = Dia(new("A", "https://a.example/"), "x") with { Tabs = [("B", false), ("Odd", true)] };
        var open = TabPages.Read(strip, [V("A", "https://a.example/"), V("B", "https://b.example/")], Now);
        Assert.Equal(("A", 0), (open.Title, open.Unknown));
        Assert.Equal(["https://b.example/"], Urls(open));
    }

    [Theory, InlineData("dia.exe", true), InlineData("chrome.exe", false), InlineData("arc.exe", false)]
    public void OnlyDiaHasToAgree(string exe, bool must) => Assert.Equal(must, TabPages.MustAgree(exe));
}
