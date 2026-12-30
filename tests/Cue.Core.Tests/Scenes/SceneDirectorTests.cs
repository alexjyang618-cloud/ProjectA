using System.Diagnostics;
using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public sealed class SceneDirectorTests : IDisposable
{
    private readonly Temp temp = new();
    private readonly FakeClock clock = new();
    private readonly FakeStage stage = new();
    private readonly FullHost host;
    private readonly SceneStore store;
    private Settings settings = new();
    private Func<SceneBrief, CancellationToken, Task<string>>? brief;

    public SceneDirectorTests() { host = new FullHost(stage); store = temp.Empty(); }
    public void Dispose() => temp.Dispose();

    private SceneDirector Director(SceneDirector.Limits? limits = null) => new(store, host, stage, clock, () => settings, brief) { Within = limits ?? new() };

    private static readonly CancellationToken None = CancellationToken.None;

    private Scene Thesis(params SceneItem[] items)
    {
        var s = new Scene { Name = "Thesis", Items = items.Length > 0 ? items : [Make.Word(), Make.Page("https://a.example/", "A")], LeftOff = "You had Chapter 2.docx open.", Wrapped = clock.Now.AddDays(-1), Mood = new() { Volume = 30 } };
        store.Save(s);
        return s;
    }

    /// <summary>When it runs out, that is a TimeoutException and not the cancellation that a test looks for.</summary>
    private static readonly TimeSpan Enough = Speed.Enough;

    [Fact]
    public async Task OpenShowsTheCardFirstThenEverythingAtOnce()
    {
        Thesis();
        host.OnPlace = async (i, ct) => { await Task.Delay(120, ct); return StepResult.Did("opened"); };
        using var d = Director();
        var r = await d.OpenAsync("my thesis", None);
        Assert.Equal(StepResult.Did("opened the scene \"Thesis\""), r);
        var card = Assert.IsType<TitleCard>(stage.Log.First());
        Assert.Equal("Thesis", card.Name);
        Assert.Equal("You had Chapter 2.docx open. Last here yesterday.", card.LeftOff);
        Assert.Equal(2, host.MostAtOnce);
        Assert.Equal(30, Assert.Single(host.Moods).Volume);
        var log = stage.Log.OfType<string>().ToList();
        Assert.Equal("clear", log[0]);
        Assert.False(Assert.Single(host.Cleared).Close);
        Assert.Equal(1, stage.Shows[^1].Progress);
        Assert.Equal(["A", "Chapter 2.docx"], stage.Shows[^1].Trail.Order());
        Assert.Equal(2, Assert.Single(host.Finished).Count);
        Assert.Equal("Thesis", d.Current);
        Assert.Equal((clock.Now, 1), (store.Get("Thesis")!.Opened!.Value, store.Get("Thesis")!.TimesOpened));
    }

    [Fact]
    public async Task TheCardIsThereBeforeTheOldSceneIsRead()
    {
        Thesis();
        store.Save(new Scene { Name = "Taxes" });
        // What has to come first is held back until the test has seen it. A clock would say more about the test machine than about Cue.
        var looked = new TaskCompletionSource();
        host.OnCapture = ct => looked.Task.WaitAsync(ct);
        using var d = Director();
        await d.OpenAsync("taxes", None);
        stage.Log.Clear();
        var open = d.OpenAsync("thesis", None);
        Assert.Single(stage.Titles);
        looked.SetResult();
        await open;
    }

    [Fact]
    public async Task WhatFailsIsSaidPlainlyAndTheRestStillOpens()
    {
        Thesis(Make.Word(), Make.Page("https://a.example/", "A"), Make.App("Notion"));
        host.OnPlace = (i, _) => i.What == "Notion" ? Task.FromResult(StepResult.Miss("Notion is not installed.")) : i.Kind == PutKind.File ? throw new InvalidOperationException("boom") : Task.FromResult(StepResult.Did("ok"));
        using var d = Director();
        var r = await d.OpenAsync("thesis", None);
        Assert.True(r.Ok);
        Assert.Equal("opened the scene \"Thesis\", but Chapter 2.docx could not be opened and Notion is not installed", r.Fact);
        Assert.Equal("https://a.example/", Assert.Single(host.Placed).What);
    }

    [Fact]
    public async Task WhenNothingOpensThatIsAMiss()
    {
        Thesis(Make.App("Notion"));
        host.OnPlace = (_, _) => Task.FromResult(StepResult.Miss("Notion is not installed"));
        using var d = Director();
        Assert.Equal(StepResult.Miss("Notion is not installed."), await d.OpenAsync("thesis", None));
    }

    [Fact]
    public async Task AHungPartCostsOnlyItself()
    {
        Thesis();
        host.OnPlace = async (i, _) => { if (i.Kind == PutKind.File) await Task.Delay(Timeout.Infinite, None); return StepResult.Did("ok"); };
        using var d = Director(new() { Place = TimeSpan.FromMilliseconds(150) });
        Assert.Equal("opened the scene \"Thesis\", but Chapter 2.docx did not open in time", (await d.OpenAsync("thesis", None)).Fact);
    }

    [Fact]
    public async Task ACancelledOpenStopsAtOnce()
    {
        Thesis();
        // Even a host that does not listen.
        var never = new TaskCompletionSource<StepResult>();
        host.OnPlace = (_, _) => never.Task;
        using var d = Director();
        using var cts = new CancellationTokenSource();
        var open = d.OpenAsync("thesis", cts.Token);
        await Task.Delay(80);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.WaitAsync(Enough));
        // And the next request works.
        host.OnPlace = (_, _) => Task.FromResult(StepResult.Did("ok"));
        Assert.True((await d.OpenAsync("thesis", None)).Ok);
    }

    [Fact]
    public async Task UnknownNamesAreAnsweredWithTheOnesThereAre()
    {
        Thesis();
        store.Save(new Scene { Name = "Laptop shopping" });
        store.Save(new Scene { Name = "Gift shopping" });
        using var d = Director();
        Assert.Equal("There is no scene called \"cooking\". You have Thesis, Gift shopping and Laptop shopping.", (await d.OpenAsync("cooking", None)).Fact);
        Assert.StartsWith("Did you mean ", (await d.OpenAsync("shopping", None)).Fact);
        Assert.Empty(stage.Titles);
    }

    [Fact]
    public async Task GoingToAnotherSceneRemembersTheOldOne()
    {
        Thesis();
        store.Save(new Scene { Name = "Taxes" });
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddMinutes(2);
        host.Desktop = [Make.Word(@"C:\t\Chapter 3.docx")];
        await d.OpenAsync("taxes", None);
        var old = store.Get("Thesis")!;
        Assert.Equal(@"C:\t\Chapter 3.docx", Assert.Single(old.Items).What);
        Assert.Equal("You had Chapter 3.docx open.", old.LeftOff);
        Assert.Equal((clock.Now, TimeSpan.FromMinutes(2)), (old.Wrapped, old.TimeSpent));
        Assert.Equal("Taxes", d.Current);
    }

    [Fact]
    public async Task OpeningTheOpenSceneOnlyPutsThingsBack()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        await d.OpenAsync("thesis", None);
        Assert.Equal("Everything back in its place.", stage.Titles[^1].LeftOff);
        Assert.Equal(1, store.Get("Thesis")!.TimesOpened);
        Assert.Null(host.OnCapture);
        Assert.Equal(4, host.Placed.Count);
        clock.Now = clock.Now.AddHours(20);
        await d.OpenAsync("thesis", None);
        Assert.Equal("You had Chapter 2.docx open. Last here yesterday.", stage.Titles[^1].LeftOff);
    }

    [Fact]
    public async Task WrapBringsTheSceneUpToDateAndPutsItAway()
    {
        Thesis(Make.Word(), Make.Page("https://a.example/", "A", "https://b.example/"), Make.App("Slack", "slack.exe"));
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddMinutes(2);
        host.Desktop =
        [
            Make.Word(place: Make.RightHalf),
            // The other tabs could not be read this time; they are known from before.
            Make.Page("https://a.example/", "A") with { MoreTabs = 1 },
            Make.Folder(@"C:\Users\me\Thesis\Figures"),
            Make.App("Settings", "systemsettings.exe"),
            Make.App("Slack", "slack.exe", min: true),
            Make.App("Steam", "steam.exe", min: true),
        ];
        var r = await d.WrapAsync("", None);
        Assert.Equal(StepResult.Did("put away the scene \"Thesis\" after 2 min"), r);
        var s = store.Get("Thesis")!;
        Assert.Equal([@"C:\Users\me\Thesis\Chapter 2.docx", "https://a.example/", @"C:\Users\me\Thesis\Figures", "Slack"], s.Items.Select(i => i.What));
        Assert.Equal(Make.RightHalf, s.Items[0].Place);
        Assert.Equal(["https://b.example/"], s.Items[1].Tabs);
        Assert.True(s.Items[3].Minimized);
        Assert.Equal("You had Chapter 2.docx, the Figures folder and 2 tabs open.", s.LeftOff);
        Assert.Equal((clock.Now, TimeSpan.FromMinutes(2)), (s.Wrapped, s.TimeSpent));
        Assert.Null(d.Current);
        var clear = host.Cleared.Last();
        Assert.Empty(clear.Keep);
        Assert.False(clear.Close);
    }

    [Fact]
    public async Task WrapNamesTheFileThatWasSaved()
    {
        var file = Path.Combine(temp.Root, "essay.docx");
        File.WriteAllText(file, "x");
        File.SetLastWriteTime(file, clock.Now.AddMinutes(1));
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddMinutes(2);
        host.Desktop = [Make.Word(), Make.Word(file)];
        await d.WrapAsync("", None);
        Assert.Equal("You were working on essay.docx, with Chapter 2.docx open.", store.Get("Thesis")!.LeftOff);
    }

    [Fact]
    public async Task ClosingOnWrapOnlyAsksTheScenesOwnWindows()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        var other = Make.App("Steam", "steam.exe", min: true);
        host.Desktop = [Make.Word(), other];
        Assert.Equal("closed the scene \"Thesis\"", (await d.WrapAsync("", true, None)).Fact);
        var clear = host.Cleared.Last();
        Assert.True(clear.Close);
        Assert.Equal([other], clear.Keep);
        // When the desktop could not be read, nothing is closed.
        await d.OpenAsync("thesis", None);
        host.OnCapture = _ => throw new InvalidOperationException();
        await d.WrapAsync("", true, None);
        Assert.False(host.Cleared.Last().Close);
        Assert.Single(store.Get("Thesis")!.Items);
    }

    [Fact]
    public async Task APartThatDidNotOpenStaysInTheScene()
    {
        Thesis();
        host.OnPlace = (i, _) => Task.FromResult(i.Kind == PutKind.File ? StepResult.Miss("Chapter 2.docx is on a drive that is not connected") : StepResult.Did("ok"));
        using var d = Director();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Page("https://a.example/", "A")];
        await d.WrapAsync("", None);
        Assert.Equal(["https://a.example/", @"C:\Users\me\Thesis\Chapter 2.docx"], store.Get("Thesis")!.Items.Select(i => i.What));
    }

    /// <summary>One part had failed to open. When the desktop then cannot be read, or nothing is open any more, that part alone was saved as the whole scene.</summary>
    [Theory]
    [InlineData("wrap, cannot be read")]
    [InlineData("wrap, nothing is open")]
    [InlineData("another scene, cannot be read")]
    public async Task APartThatDidNotOpenIsNeverAllThatIsLeftOfTheScene(string how)
    {
        Thesis(Make.Word(), Make.Page("https://a.example/", "A"), Make.App("Notion"));
        store.Save(new Scene { Name = "Taxes", Items = [Make.App("Calculator")] });
        host.OnPlace = (i, _) => Task.FromResult(i.What == "Notion" ? StepResult.Miss("Notion is not installed") : StepResult.Did("ok"));
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddMinutes(3);
        if (how.EndsWith("read", StringComparison.Ordinal)) host.OnCapture = _ => throw new InvalidOperationException("the desktop does not answer");
        if (how.StartsWith("wrap", StringComparison.Ordinal)) await d.WrapAsync("", None); else await d.OpenAsync("taxes", None);
        Assert.Equal(3, store.Get("Thesis")!.Items.Count);
    }

    [Fact]
    public async Task AnEmptyOrMinimisedDesktopDoesNotRuinTheScene()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        await d.WrapAsync("", None);
        Assert.Equal(2, store.Get("Thesis")!.Items.Count);
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Word(min: true)];
        await d.WrapAsync("", None);
        Assert.False(Assert.Single(store.Get("Thesis")!.Items).Minimized);
    }

    [Fact]
    public async Task AFileKeepsItsPathWhenOnlyItsTitleCouldBeRead()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        host.Desktop = [new() { Kind = PutKind.App, What = "Word", Exe = "winword.exe", Title = "Chapter 2.docx - Word", Place = Make.RightHalf }];
        await d.WrapAsync("", None);
        var item = Assert.Single(store.Get("Thesis")!.Items);
        Assert.Equal((PutKind.File, @"C:\Users\me\Thesis\Chapter 2.docx", Make.RightHalf), (item.Kind, item.What, item.Place!.Value));
    }

    [Fact]
    public async Task ASceneSurvivesARestartOfCue()
    {
        Thesis();
        using (var d = Director()) await d.OpenAsync("thesis", None);
        using var next = Director();
        clock.Now = clock.Now.AddHours(1);
        Assert.Equal("Thesis", next.Current);
        // After a restart of the PC other things are open: they must not replace the scene.
        host.Desktop = [Make.App("Steam", "steam.exe")];
        await next.WrapAsync("", None);
        Assert.Equal(2, store.Get("Thesis")!.Items.Count);
        using var later = Director();
        Assert.Null(later.Current);
    }

    [Fact]
    public async Task ASceneFromYesterdayIsNotOpenAnyMore()
    {
        Thesis();
        using (var d = Director()) await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddDays(1);
        using var next = Director();
        Assert.Null(next.Current);
        Assert.Equal("No scene is open. To keep this desktop as one, say \"save this as\" and a name.", (await next.WrapAsync("", None)).Fact);
    }

    [Fact]
    public async Task ClaudesNoteReplacesCuesOwn()
    {
        SceneBrief? asked = null;
        brief = (b, _) => { asked = b; return Task.FromResult("\"You were rewriting the introduction in Chapter 2.docx.\""); };
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddMinutes(2);
        host.Desktop = [Make.Word(), Make.Page("https://a.example/x?token=1", "A")];
        await d.WrapAsync("", None);
        await d.Background;
        Assert.Equal("You were rewriting the introduction in Chapter 2.docx.", store.Get("Thesis")!.LeftOff);
        Assert.Equal(("Thesis", TimeSpan.FromMinutes(2), "You had Chapter 2.docx open."), (asked!.Scene, asked.ThisTime, asked.LastNote));
        Assert.DoesNotContain(asked.Items, i => i.Name.Contains("token"));
    }

    [Theory, InlineData("throw"), InlineData("empty"), InlineData("slow"), InlineData("saver")]
    public async Task WithoutClaudesNoteCueWritesItsOwn(string how)
    {
        var asked = false;
        brief = async (_, ct) =>
        {
            asked = true;
            if (how == "throw") throw new BrainException(BrainState.LimitReached, "x");
            if (how == "slow") await Task.Delay(Timeout.Infinite, None);
            return how == "saver" ? "You were asked to save usage." : "";
        };
        if (how == "saver") settings = new() { Power = "saver" };
        Thesis();
        using var d = Director(new() { Brief = TimeSpan.FromMilliseconds(100) });
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Word()];
        Assert.True((await d.WrapAsync("", None)).Ok);
        await d.Background;
        Assert.Equal("You had Chapter 2.docx open.", store.Get("Thesis")!.LeftOff);
        Assert.Equal(how != "saver", asked);
    }

    [Fact]
    public async Task ALateNoteNeverOverwritesANewVisit()
    {
        var answer = new TaskCompletionSource<string>();
        brief = (_, _) => answer.Task;
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddMinutes(1);
        host.Desktop = [Make.Word()];
        await d.WrapAsync("", None);
        clock.Now = clock.Now.AddMinutes(1);
        await d.OpenAsync("thesis", None);
        answer.SetResult("You were somewhere else entirely.");
        await d.Background;
        Assert.Equal("You had Chapter 2.docx open.", store.Get("Thesis")!.LeftOff);
    }

    [Fact]
    public async Task SaveRemembersTheDesktop()
    {
        host.Desktop = [Make.Word(), Make.Page("https://a.example/", "1040 instructions"), Make.App("Cue", "cue.exe"), Make.App("Steam", "steam.exe", min: true)];
        using var d = Director();
        var r = await d.SaveAsync("my taxes scene", None);
        Assert.Equal(StepResult.Did("saved the scene \"Taxes\" with Chapter 2.docx and 1040 instructions"), r);
        Assert.Equal("Taxes", d.Current);
        Assert.Equal(["Chapter 2.docx", "1040 instructions"], store.Get("Taxes")!.Items.Select(i => i.Title));
        // Again, inside the scene: the same scene, not a second one.
        host.Desktop = [Make.Word()];
        Assert.StartsWith("updated the scene \"Taxes\"", (await d.SaveAsync("", None)).Fact);
        Assert.Equal(["Taxes"], store.Names);
        Assert.Single(store.Get("Taxes")!.Items);
    }

    [Fact]
    public async Task SaveWithoutANameTakesOneFromTheDocument()
    {
        host.Desktop = [Make.Page("https://a.example/", "A"), Make.Word()];
        using var d = Director();
        await d.SaveAsync("", None);
        Assert.Equal("Chapter 2", d.Current);
    }

    [Fact]
    public async Task SaveOverAnOldSceneKeepsItsMoodButNotTheNoteAboutOtherWindows()
    {
        Thesis();
        host.Desktop = [Make.App("Slack", "slack.exe")];
        using var d = Director();
        await d.SaveAsync("thesis", None);
        var s = store.Get("Thesis")!;
        Assert.Equal((30, "", "Slack"), (s.Mood.Volume, s.LeftOff, Assert.Single(s.Items).What));
        clock.Now = clock.Now.AddDays(1);
        Assert.Equal("You had Slack open. Last here yesterday.", LeftOff.OnCard(s, clock.Now));
    }

    [Fact]
    public async Task SaveSaysWhenThereIsNothing()
    {
        using var d = Director();
        Assert.Equal("Nothing is open that a scene could remember.", (await d.SaveAsync("x", None)).Fact);
        host.OnCapture = ct => Task.Delay(Timeout.Infinite, None);
        using var slow = Director(new() { Capture = TimeSpan.FromMilliseconds(50) });
        Assert.False((await slow.SaveAsync("x", None)).Ok);
        Assert.Empty(store.Names);
    }

    [Fact]
    public async Task DeleteWantsTheRightName()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        Assert.Equal("There is no scene called \"theses\". Say \"delete Thesis\" if you mean that one.", (await d.DeleteAsync("theses", None)).Fact);
        Assert.Equal("deleted the scene \"Thesis\"", (await d.DeleteAsync("the thesis scene", None)).Fact);
        Assert.Empty(d.Names);
        Assert.Null(d.Current);
    }

    // ---- stopped, restarted, unplugged -----------------------------------------------------------------------------------

    [Fact]
    public async Task StoppedHalfWayTheSceneKeepsAllItsParts()
    {
        Thesis(Make.Word(), Make.Page("https://a.example/", "A"), Make.App("Slack", "slack.exe"));
        host.OnPlace = async (i, ct) => { if (i.Kind != PutKind.File) await Task.Delay(Timeout.Infinite, ct); return StepResult.Did("ok"); };
        using var d = Director();
        using (var cts = new CancellationTokenSource(80)) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => d.OpenAsync("thesis", cts.Token));
        // The owner works on with the one window that came, and wraps an hour later.
        host.Desktop = [Make.Word(place: Make.RightHalf)];
        for (int n = 0; n < 30; n++) { clock.Now = clock.Now.AddMinutes(2); await d.KeepUpAsync(); d.TickNow(); }
        Assert.True((await d.WrapAsync("", None)).Ok);
        var items = store.Get("Thesis")!.Items;
        Assert.Equal([@"C:\Users\me\Thesis\Chapter 2.docx", "https://a.example/", "Slack"], items.Select(i => i.What));
        Assert.Equal(Make.RightHalf, items[0].Place);
    }

    [Fact]
    public async Task TheWrongSceneStoppedAtOnceDoesNotTakeTheOldOnesWindows()
    {
        Thesis();
        store.Save(new Scene { Name = "Taxes", Items = [Make.App("Excel", "excel.exe")], LeftOff = "You were adding up May." });
        using var d = Director();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Word(), Make.Page("https://a.example/", "A")];
        host.OnPlace = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return StepResult.Did("never"); };
        using (var cts = new CancellationTokenSource(80)) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => d.OpenAsync("taxes", cts.Token));
        host.OnPlace = (_, _) => Task.FromResult(StepResult.Did("ok"));
        await d.OpenAsync("thesis", None);
        var taxes = store.Get("Taxes")!;
        Assert.Equal(("Excel", "You were adding up May."), (Assert.Single(taxes.Items).What, taxes.LeftOff));
        Assert.Equal(2, store.Get("Thesis")!.Items.Count);
        Assert.Equal("Thesis", d.Current);
    }

    [Fact]
    public async Task APartForTheMonitorAtHomeGoesBackThere()
    {
        Thesis(Make.Word(), Make.Page("https://a.example/", "A") with { Monitor = 1, Place = Make.LeftHalf });
        using var d = Director();
        await d.OpenAsync("thesis", None);
        // On the laptop alone both windows are on its screen.
        host.Desktop = [Make.Word(place: Make.RightHalf), Make.Page("https://a.example/", "A")];
        await d.WrapAsync("", None);
        var items = store.Get("Thesis")!.Items;
        Assert.Equal((0, Make.RightHalf), (items[0].Monitor, items[0].Place!.Value));
        Assert.Equal((1, Make.LeftHalf), (items[1].Monitor, items[1].Place!.Value));
        // At home, moving it over counts.
        host.Monitors = 2;
        await d.OpenAsync("thesis", None);
        await d.WrapAsync("", None);
        Assert.All(store.Get("Thesis")!.Items, i => Assert.Equal(0, i.Monitor));
    }

    [Fact]
    public async Task ARenamedSceneStaysOpenAndADeletedOneStaysGone()
    {
        Thesis();
        store.Save(new Scene { Name = "Taxes" });
        using var d = Director();
        await d.OpenAsync("thesis", None);
        // As the settings do it.
        store.Save(store.Get("Thesis")! with { Name = "PhD" });
        store.Delete("Thesis");
        Assert.Equal("PhD", d.Current);
        host.Desktop = [Make.Word(place: Make.RightHalf)];
        await d.WrapAsync("", None);
        Assert.Equal(["PhD", "Taxes"], store.Names.Order());
        Assert.Equal(Make.RightHalf, store.Get("PhD")!.Items[0].Place);
        await d.OpenAsync("phd", None);
        store.Delete("PhD");
        Assert.Null(d.Current);
        await d.KeepUpAsync();
        await d.KeepUpAsync();
        await d.OpenAsync("taxes", None);
        Assert.Equal(["Taxes"], store.Names);
    }

    [Fact]
    public async Task ABrowserThatCouldNotBeReadDoesNotEmptyTheScene()
    {
        Thesis(Make.Word(), Make.Page("https://a.example/", "A", "https://b.example/"));
        using var d = Director();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Word(), new() { Kind = PutKind.App, What = "Google Chrome", Exe = "chrome.exe", Title = "Some other page - Google Chrome", Place = Make.LeftHalf }];
        await d.WrapAsync("", None);
        var page = store.Get("Thesis")!.Items[1];
        Assert.Equal(("https://a.example/", Make.LeftHalf, 1), (page.What, page.Place!.Value, page.Tabs.Count));
        // An empty window is no page of the scene, and closing the browser is the owner's word.
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Word(), new() { Kind = PutKind.App, What = "Google Chrome", Exe = "chrome.exe", Title = "New Tab - Google Chrome", Place = Make.LeftHalf }];
        await d.WrapAsync("", None);
        Assert.Single(store.Get("Thesis")!.Items);
    }

    [Fact]
    public async Task TabsThatTheOwnerClosedStayClosed()
    {
        Thesis(Make.Page("https://a.example/", "A", "https://b.example/", "https://c.example/"));
        using var d = Director();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Page("https://a.example/", "A", "https://b.example/")];
        await d.WrapAsync("", None);
        Assert.Equal(["https://b.example/"], Assert.Single(store.Get("Thesis")!.Items).Tabs);
    }

    [Fact]
    public async Task WithoutAWrapTheSceneIsUpToDateAllTheSame()
    {
        Thesis();
        using (var d = Director())
        {
            await d.OpenAsync("thesis", None);
            host.Desktop = [Make.Word(@"C:\t\Chapter 3.docx"), Make.Page("https://a.example/", "A")];
            clock.Now = clock.Now.AddMinutes(2);
            d.TickNow();
            await d.KeepUpAsync();
            Assert.Equal(@"C:\Users\me\Thesis\Chapter 2.docx", store.Get("Thesis")!.Items[0].What);
            // The PC shuts down and windows go one by one: this look is never written.
            host.Desktop = [Make.Page("https://a.example/", "A")];
            clock.Now = clock.Now.AddMinutes(2);
            d.TickNow();
            await d.KeepUpAsync();
        }
        var s = store.Get("Thesis")!;
        Assert.Equal([@"C:\t\Chapter 3.docx", "https://a.example/"], s.Items.Select(i => i.What));
        Assert.Equal((clock.Now, TimeSpan.FromMinutes(4)), (s.Seen, s.TimeSpent));
        Assert.True(s.Wrapped < s.Opened);
        // The next morning Cue knows where that was, and that it is a new visit.
        clock.Now = clock.Now.AddHours(12);
        using var next = Director();
        await next.OpenAsync("thesis", None);
        Assert.Equal("You had Chapter 3.docx and \"A\" open. Last here yesterday.", stage.Titles[^1].LeftOff);
        Assert.Equal((2, clock.Now), (store.Get("Thesis")!.TimesOpened, store.Get("Thesis")!.Opened));
    }

    [Fact]
    public async Task TimeInTheSceneIsCountedOnce()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Word()];
        for (int n = 0; n < 5; n++) { clock.Now = clock.Now.AddMinutes(2); d.TickNow(); await d.KeepUpAsync(); }
        var r = await d.WrapAsync("", None);
        Assert.Equal("put away the scene \"Thesis\" after 10 min", r.Fact);
        Assert.Equal(TimeSpan.FromMinutes(10), store.Get("Thesis")!.TimeSpent);
    }

    [Fact]
    public async Task AfterARestartOtherWindowsAreNotTheScene()
    {
        Thesis();
        using (var d = Director()) await d.OpenAsync("thesis", None);
        var saved = store.Get("Thesis")!;
        host.Desktop = [Make.App("Steam", "steam.exe")];
        using var next = Director();
        clock.Now = clock.Now.AddMinutes(2);
        await next.KeepUpAsync();
        await next.KeepUpAsync();
        Assert.Equal(SceneJson.Write(saved), SceneJson.Write(store.Get("Thesis")!));
        // "Save this scene" is a new one then, not Thesis with other windows.
        await next.SaveAsync("", None);
        Assert.Equal("Steam", next.Current);
        Assert.Equal(2, store.Get("Thesis")!.Items.Count);
    }

    // ---- telling ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ItTellsWhereTheOwnerWas()
    {
        Thesis();
        store.Save(new Scene { Name = "Taxes", Items = [Make.App("Excel", "excel.exe"), Make.Folder(@"C:\t\2026")] });
        store.Save(new Scene { Name = "Empty" });
        using var d = Director();
        Assert.Equal("You had Chapter 2.docx open. Last here yesterday.", d.Recall("my thesis"));
        Assert.Equal("Thesis: You had Chapter 2.docx open. Last here yesterday.", d.Recall(""));
        Assert.Equal("You had the 2026 folder open.", d.Recall("taxes"));
        Assert.Equal("", d.Recall("cooking"));
        await d.OpenAsync("thesis", None);
        Assert.Equal("**Thesis**: You had Chapter 2.docx open. It is open now.\n**Empty**: Nothing is saved in it yet.\n**Taxes**: You had the 2026 folder open.", d.RecallAll());
        clock.Now = clock.Now.AddMinutes(2);
        host.Desktop = [Make.Word()];
        await d.WrapAsync("", None);
        clock.Now = clock.Now.AddHours(3);
        Assert.Equal("You had Chapter 2.docx open. Last here 3 hours ago, 2 min in all.", d.Recall("thesis"));
    }

    [Fact]
    public async Task HoursWithTheLidClosedDoNotCount()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddHours(9);
        host.Desktop = [Make.Word()];
        await d.WrapAsync("", None);
        Assert.Equal(TimeSpan.FromMinutes(1), store.Get("Thesis")!.TimeSpent);
    }

    [Fact]
    public async Task AHostWithoutExtrasWorksToo()
    {
        Thesis();
        var plain = new FakeHost(stage);
        using var d = new SceneDirector(store, plain, stage, clock, () => settings);
        Assert.True((await d.OpenAsync("thesis", None)).Ok);
        Assert.Equal(2, plain.Placed.Count);
    }

    [Fact]
    public async Task AStageThatThrowsDoesNotStopTheScene()
    {
        Thesis();
        using var d = new SceneDirector(store, host, new BrokenStage(), clock, () => settings);
        Assert.True((await d.OpenAsync("thesis", None)).Ok);
    }

    private sealed class BrokenStage : IStage
    {
        public void Render(Show show) => throw new InvalidOperationException();
        public void Level(double level) { }
        public void Title(TitleCard card) => throw new InvalidOperationException();
        public void Toast(string title, string text) { }
    }

    // ---- building a scene live ------------------------------------------------------------------------------------------

    [Fact]
    public async Task ANewSceneOpensWhileClaudeIsStillWriting()
    {
        using var d = Director();
        d.Stage("laptop shopping");
        Assert.Equal(new TitleCard("Laptop shopping", "New scene", Accents.For("Laptop shopping")), stage.Titles[^1]);
        d.Put(new Step.Put(Slot.Left, PutKind.Url, "https://a.example/"));
        await Until(() => host.Placed.Count == 1);
        d.Put(new Step.Put(Slot.Right, PutKind.Web, "youtube", "best laptops"));
        d.Put(new Step.Put(Slot.Right, PutKind.App, "Notepad"));
        var r = await d.CurtainAsync("Everything is up.", None);
        Assert.Equal("set up the new scene \"Laptop shopping\" with a.example, best laptops and Notepad", r.Fact);
        Assert.Equal(SlotMath.Of(Slot.Left), host.Last["https://a.example/"].Place);
        // Both wanted the right side; the first of them glides up to make room.
        Assert.Equal(1.0, host.Last.Values.Sum(i => i.Place!.Value.W * i.Place.Value.H), 6);
        Assert.Equal(["Laptop shopping"], store.Names);
        var s = store.Get("Laptop shopping")!;
        Assert.True(SceneStore.IsNew(s));
        Assert.Equal(host.Last.Values.Select(i => i.Place).Order(BoxOrder), s.Items.Select(i => i.Place).Order(BoxOrder));
        Assert.Equal("Laptop shopping", d.Current);
        Assert.Equal(("Everything is up.", 1.0), (stage.Shows[^1].Line, stage.Shows[^1].Progress));
        Assert.Single(host.Cleared);
    }

    private static readonly Comparer<Box?> BoxOrder = Comparer<Box?>.Create((a, b) => (a!.Value.X, a.Value.Y).CompareTo((b!.Value.X, b.Value.Y)));

    [Fact]
    public async Task ASecondSceneWithTheSameNameGetsANumber()
    {
        using var d = Director();
        for (int n = 0; n < 2; n++)
        {
            d.Stage("Laptop shopping");
            d.Put(new Step.Put(Slot.Full, PutKind.App, "Notepad"));
            await d.CurtainAsync("", None);
        }
        Assert.Equal(["Laptop shopping", "Laptop shopping 2"], store.Names.Order());
    }

    [Fact]
    public async Task ABadPutIsSaidAndTheRestOpens()
    {
        using var d = Director();
        d.Stage("Work");
        d.Put(new Step.Put(Slot.Left, PutKind.File, @"C:\x\setup.exe"));
        d.Put(new Step.Put(Slot.Left, PutKind.App, "Notion"));
        d.Put(new Step.Put(Slot.Right, PutKind.App, "Notepad"));
        d.Put(new Step.Put(Slot.Right, PutKind.App, "notepad"));
        host.OnPlace = (i, _) => Task.FromResult(i.What == "Notion" ? StepResult.Miss("Notion is not installed") : StepResult.Did("ok"));
        var r = await d.CurtainAsync("Done.", None);
        Assert.True(r.Ok);
        Assert.Equal("set up the new scene \"Work\" with Notepad, but Notion is not installed and 'setup.exe' is a program, and a scene only opens documents, folders and installed apps", r.Fact.Replace("\"setup.exe\"", "'setup.exe'"));
        Assert.Equal("Notepad", Assert.Single(store.Get("Work")!.Items).What);
    }

    [Fact]
    public async Task WhatFailsLeavesNoHole()
    {
        host.OnPlace = async (i, ct) => { await Task.Delay(i.What == "Notion" ? 60 : 5, ct); return i.What == "Notion" ? StepResult.Miss("Notion is not installed") : StepResult.Did("ok"); };
        using var d = Director();
        d.Stage("Work");
        foreach (var app in new[] { "Notepad", "Notion", "Word", "Excel" }) d.Put(new Step.Put(Slot.Left, PutKind.App, app));
        Assert.True((await d.CurtainAsync("", None)).Ok);
        Assert.Equal(1, host.Last.Values.Sum(i => i.Place!.Value.W * i.Place.Value.H), 6);
        Assert.Equal(host.Last.Values.Select(i => i.Place).Order(BoxOrder), store.Get("Work")!.Items.Select(i => i.Place).Order(BoxOrder));
    }

    [Fact]
    public async Task ProgressNeverGoesBack()
    {
        Thesis([.. Enumerable.Range(0, 8).Select(n => Make.App("App " + n))]);
        host.OnPlace = async (_, _) => { await Task.Yield(); return StepResult.Did("ok"); };
        using var d = Director();
        for (int n = 0; n < 20; n++)
        {
            stage.Log.Clear();
            await d.OpenAsync("thesis", None);
            var steps = stage.Shows.Select(s => s.Progress!.Value).ToList();
            Assert.Equal(steps.Order(), steps);
            Assert.Equal(1, steps[^1]);
        }
    }

    [Fact]
    public async Task WhenNothingOpensNoSceneIsSaved()
    {
        using var d = Director();
        host.OnPlace = (_, _) => Task.FromResult(StepResult.Miss("Notion is not installed"));
        d.Stage("Work");
        d.Put(new Step.Put(Slot.Left, PutKind.App, "Notion"));
        Assert.Equal(StepResult.Miss("Notion is not installed."), await d.CurtainAsync("Done.", None));
        Assert.Empty(store.Names);
        Assert.False((await d.CurtainAsync("Done.", None)).Ok);
        Assert.Null(d.Current);
    }

    [Fact]
    public async Task PutsWithoutAStageStillMakeAScene()
    {
        using var d = Director();
        d.Put(new Step.Put(Slot.Full, PutKind.App, "Notepad"));
        Assert.True((await d.CurtainAsync("", None)).Ok);
        Assert.Equal("Untitled", d.Current);
    }

    [Fact]
    public async Task AbandonStopsAndSavesNothing()
    {
        var stopped = new TaskCompletionSource();
        host.OnPlace = async (_, ct) => { try { await Task.Delay(Timeout.Infinite, ct); } catch (OperationCanceledException) { stopped.TrySetResult(); throw; } return StepResult.Did("never"); };
        using var d = Director();
        d.Stage("Work");
        d.Put(new Step.Put(Slot.Left, PutKind.App, "Notepad"));
        await Until(() => stage.Log.OfType<string>().Contains("place Notepad"));
        d.Abandon();
        await stopped.Task.WaitAsync(Speed.Enough);
        Assert.False((await d.CurtainAsync("", None)).Ok);
        Assert.Empty(store.Names);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)]
    public async Task ASlowAppStillBelongsToTheNewScene(int parts)
    {
        var asked = 0;
        host.OnPlace = (i, _) => { if (i.What == "Notion") Interlocked.Increment(ref asked); return Task.FromResult(i.What == "Notion" ? StepResult.Miss("Notion is still starting") : StepResult.Did("ok")); };
        using var d = Director();
        d.Stage("Work");
        d.Put(new Step.Put(Slot.Left, PutKind.App, "Notion"));
        if (parts == 2) d.Put(new Step.Put(Slot.Right, PutKind.App, "Notepad"));
        var r = await d.CurtainAsync("", None);
        Assert.True(r.Ok);
        Assert.EndsWith("but Notion is still starting", r.Fact);
        Assert.Contains("Notion", store.Get("Work")!.Items.Select(i => i.What));
        Assert.Equal(parts, store.Get("Work")!.Items.Count);
        // Starting it a second time would open it twice.
        Assert.InRange(asked, 1, parts);
    }

    [Fact]
    public async Task ACancelledCurtainStopsAtOnce()
    {
        var late = new TaskCompletionSource<StepResult>();
        host.OnPlace = (_, _) => late.Task;
        using var d = Director();
        d.Stage("Work");
        d.Put(new Step.Put(Slot.Left, PutKind.App, "Notepad"));
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => d.CurtainAsync("", cts.Token).WaitAsync(Enough));
        late.SetResult(StepResult.Did("late"));
        Assert.Empty(store.Names);
    }

    [Fact]
    public async Task ANewSceneRemembersTheOneBefore()
    {
        Thesis();
        using var d = Director();
        await d.OpenAsync("thesis", None);
        clock.Now = clock.Now.AddMinutes(2);
        host.Desktop = [Make.App("Slack", "slack.exe")];
        d.Stage("Work");
        d.Put(new Step.Put(Slot.Left, PutKind.App, "Notepad"));
        await d.CurtainAsync("", None);
        Assert.Equal("Slack", Assert.Single(store.Get("Thesis")!.Items).What);
        Assert.Equal("Work", d.Current);
    }

    [Fact]
    public async Task TheFifthWindowGoesToTheSecondScreen()
    {
        host.Monitors = 2;
        using var d = Director();
        d.Stage("Work");
        for (int n = 0; n < 6; n++) d.Put(new Step.Put(Slot.Left, PutKind.Url, $"https://{n}.example/"));
        await d.CurtainAsync("", None);
        Assert.Equal([4, 2], store.Get("Work")!.Items.GroupBy(i => i.Monitor).OrderBy(g => g.Key).Select(g => g.Count()));
        foreach (var screen in host.Last.Values.GroupBy(i => i.Monitor)) Assert.Equal(1, screen.Sum(i => i.Place!.Value.W * i.Place.Value.H), 6);
    }

    [Fact]
    public async Task PutsComeBackAtOnceEvenWhenTheHostIsSlow()
    {
        var slow = new TaskCompletionSource<StepResult>();
        host.OnPlace = (_, ct) => slow.Task.WaitAsync(ct);
        using var d = Director();
        d.Stage("Work");
        await Task.Run(() => { for (int n = 0; n < 4; n++) d.Put(new Step.Put(Slot.Full, PutKind.App, "App " + n)); }).WaitAsync(Enough);
        slow.SetResult(StepResult.Did("ok"));
        Assert.True((await d.CurtainAsync("", None)).Ok);
        Assert.Equal(4, host.Last.Values.Select(i => i.Place).Distinct().Count());
    }

    private static async Task Until(Func<bool> what)
    {
        for (int n = 0; n < 400 && !what(); n++) await Task.Delay(5);
        Assert.True(what());
    }
}
