using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public class OneWindowTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(200), Later = OneWindow.Settled;
    private static SceneItem Dia(string url, params string[] tabs) => Make.Page(url, "", tabs) with { Exe = "dia.exe", Title = "Page" };

    [Fact]
    public void OnlyPagesForDiaJoin()
    {
        Assert.True(OneWindow.Joins(Dia("https://a.example/"), "dia.exe"));
        Assert.False(OneWindow.Joins(Make.Page("https://a.example/"), "dia.exe"));
        Assert.False(OneWindow.Joins(Make.Page("https://a.example/"), "chrome.exe"));
        Assert.False(OneWindow.Joins(Make.App("Dia", "dia.exe"), "dia.exe"));
    }

    [Fact]
    public void PagesThatAreOpenAreNotOpenedAgain()
    {
        string[] args = ["--profile-directory=Default", "--new-window", "https://www.a.example/x", "https://b.example/", "file:///C:/p.html"];
        var left = OneWindow.Without(args, ["https://a.example/x/", "https://c.example/"]);
        Assert.Equal(["--profile-directory=Default", "--new-window", "https://b.example/", "file:///C:/p.html"], left);
        Assert.True(OneWindow.HasPages(left));
        Assert.False(OneWindow.HasPages(OneWindow.Without(left, ["https://b.example/", "file:///c:/p.html"])));
    }

    [Fact]
    public void AWindowOfItsOwnIsTakenAtOnce() => Assert.Equal(2, OneWindow.Choose([new(1, false, true), new(2, true, false)], true, TimeSpan.Zero));

    [Fact]
    public void ThePagesAreInTheWindowThatCameToTheFront()
    {
        OneWindow.Candidate[] two = [new(1, false, false, 3), new(2, false, true)];
        Assert.Null(OneWindow.Choose(two, true, Soon));
        Assert.Equal(2, OneWindow.Choose(two, true, Later));
    }

    [Fact]
    public void WithoutAnySignItIsTheOneWithMostPagesAndThenTheTopmost()
    {
        Assert.Equal(2, OneWindow.Choose([new(1, false, false, 1), new(2, false, false, 2)], true, Later));
        Assert.Equal(1, OneWindow.Choose([new(1, false, false), new(2, false, false)], true, Later));
    }

    [Fact]
    public void WhenEverythingWasOpenTheWindowWithThePagesIsTaken() => Assert.Equal(2, OneWindow.Choose([new(1, false, true), new(2, false, false, 2)], false, TimeSpan.Zero));

    [Fact]
    public void WithNoFreeWindowThereIsNone() => Assert.Null(OneWindow.Choose([], true, Later));

    [Fact]
    public void TabsFromBeforeAreSetApart()
    {
        var seen = OneWindow.Apart(Dia("https://a.example/", "https://b.example/", "https://mine.example/?utm_source=x") with { MoreTabs = 3 }, ["https://mine.example/"], 2);
        Assert.Equal(["https://b.example/"], seen.Tabs);
        Assert.Equal(["https://mine.example/?utm_source=x"], seen.NotOurs);
        Assert.Equal(1, seen.MoreTabs);
        Assert.Equal(["https://b.example/", "https://mine.example/?utm_source=x"], OneWindow.Whole(seen).Tabs);
    }

    [Fact]
    public void ThePageInFrontAlwaysCounts() => Assert.Equal("https://mine.example/", OneWindow.Apart(Dia("https://mine.example/", "https://a.example/"), ["https://mine.example/"], 0).What);

    [Fact]
    public void HowManyTabsAreNotKnownStaysNotKnown() => Assert.Equal(SceneItems.SomeTabs, OneWindow.Apart(Dia("https://a.example/") with { MoreTabs = SceneItems.SomeTabs }, ["https://b.example/"], 2).MoreTabs);

    [Fact]
    public void ATabTheSceneHasKeptBeforeStaysInIt()
    {
        var seen = Dia("https://a.example/") with { NotOurs = ["https://b.example/", "https://c.example/"], MoreTabs = 1 };
        var kept = SceneItems.Enrich(seen, Dia("https://a.example/", "https://b.example/", "https://d.example/"));
        Assert.Equal(["https://b.example/", "https://d.example/"], kept.Tabs);
        Assert.Equal((1, 0), (kept.NotOurs.Count, kept.MoreTabs));
    }

    // ---- what the owner hears ----------------------------------------------------------------------------------------------

    [Fact]
    public void LostTabsAreCounted()
    {
        Assert.Equal("", SceneItems.LostTabs([], [Dia("https://a.example/", "https://b.example/")]));
        Assert.Equal("", SceneItems.LostTabs([], [Dia("https://a.example/") with { MoreTabs = SceneItems.SomeTabs }]));
        Assert.Equal(", but only 3 of 5 browser tabs could be saved", SceneItems.LostTabs([], [Dia("https://a.example/", "https://b.example/", "https://c.example/") with { MoreTabs = 2 }]));
        Assert.Equal(", but none of its 4 browser tabs could be saved", SceneItems.LostTabs([Make.App("Dia", "dia.exe") with { MoreTabs = 4 }], []));
        Assert.Equal(", but its browser tab could not be saved", SceneItems.LostTabs([Make.App("Dia", "dia.exe") with { MoreTabs = 1 }], []));
    }

    [Fact]
    public async Task SavingSaysHowManyTabsAreMissingAndKeepsEveryTabTheOwnerSees()
    {
        using var temp = new Temp();
        var store = temp.Empty();
        var host = new FakeHost(new FakeStage()) { Desktop = [Dia("https://a.example/", "https://b.example/") with { NotOurs = ["https://mine.example/"], MoreTabs = 2 }] };
        using var d = new SceneDirector(store, host, new FakeStage(), new FakeClock(), () => new Settings());
        var r = await d.SaveAsync("Trip", None);
        Assert.Equal(StepResult.Did("saved the scene \"Trip\" with Page, but only 3 of 5 browser tabs could be saved"), r);
        Assert.Equal(["https://b.example/", "https://mine.example/"], store.Get("Trip")!.Items[0].Tabs);
    }

    [Fact]
    public async Task AWrapLeavesOutTheTabsFromBefore()
    {
        using var temp = new Temp();
        var store = temp.Empty();
        store.Save(new Scene { Name = "Trip", Items = [Dia("https://a.example/", "https://b.example/")] });
        var host = new FakeHost(new FakeStage()) { Desktop = [Dia("https://a.example/", "https://b.example/", "https://new.example/") with { NotOurs = ["https://mine.example/"], MoreTabs = 1 }] };
        using var d = new SceneDirector(store, host, new FakeStage(), new FakeClock(), () => new Settings());
        await d.OpenAsync("trip", None);
        var r = await d.WrapAsync("", None);
        Assert.Equal(StepResult.Did("put away the scene \"Trip\", but only 3 of 4 browser tabs could be saved"), r);
        Assert.Equal(["https://b.example/", "https://new.example/"], store.Get("Trip")!.Items[0].Tabs);
    }
}
