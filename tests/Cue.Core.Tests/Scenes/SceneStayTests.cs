using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

/// <summary>A desktop whose sound and colours can be read, and whose windows have numbers.</summary>
internal sealed class MoodHost(FakeStage stage) : FakeHost(stage), ISceneHostExtras, IMoodHost
{
    public int Monitors { get; set; } = 1;
    public List<long> Handles { get; } = [];
    IReadOnlyCollection<long> ISceneHostExtras.Placed => Handles;
    public Task FinishAsync(IReadOnlyList<SceneItem> items, CancellationToken ct) => Task.CompletedTask;

    public string Output { get; set; } = "speakers";
    public Dictionary<string, (int Volume, bool Muted)> Sound { get; } = new() { ["speakers"] = (50, false) };
    public (bool Apps, bool Windows) Dark { get; set; }
    /// <summary>Nothing about the sound can be read just now.</summary>
    public bool Deaf { get; set; }
    public int Changes;
    public Action? OnReadMood { get; set; }

    public Task<MoodNow> ReadMoodAsync(string? output, CancellationToken ct)
    {
        OnReadMood?.Invoke();
        var now = new MoodNow { Output = output ?? Output, AppsDark = Dark.Apps, WindowsDark = Dark.Windows };
        return Task.FromResult(!Deaf && Sound.TryGetValue(output ?? Output, out var s) ? now with { Volume = s.Volume, Muted = s.Muted } : now);
    }

    public Task PutMoodAsync(MoodNow v, CancellationToken ct)
    {
        Interlocked.Increment(ref Changes);
        if (Sound.TryGetValue(v.Output, out var s)) Sound[v.Output] = (v.Volume ?? s.Volume, v.Muted ?? s.Muted);
        Dark = (v.AppsDark ?? Dark.Apps, v.WindowsDark ?? Dark.Windows);
        return Task.CompletedTask;
    }

    public int Volume { get => Sound["speakers"].Volume; set => Sound["speakers"] = (value, Sound["speakers"].Muted); }
}

/// <summary>What ends a scene and what does not, and what a mood leaves behind.</summary>
public sealed class SceneStayTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly Temp temp = new();
    private readonly FakeClock clock = new();
    private readonly FakeStage stage = new();
    private readonly MoodHost host;
    private readonly SceneStore store;
    private readonly SceneDirector d;

    public SceneStayTests() { host = new(stage); store = temp.Empty(); d = Director(); }
    public void Dispose() { d.Dispose(); temp.Dispose(); }

    private SceneDirector Director() => new(store, host, stage, clock, () => new());

    private static readonly SceneItem Chapter = Make.Word(), Sources = Make.Page("https://a.example/", "A");
    private static SceneItem Other(int n) => Make.App("Other " + n, $"other{n}.exe");

    private void Thesis(params SceneItem[] items) =>
        store.Save(new Scene { Name = "Thesis", Items = items.Length > 0 ? items : [Chapter, Sources], LeftOff = "You had Chapter 2.docx open.", Wrapped = clock.Now.AddDays(-1) });

    private async Task Pass(int looks)
    {
        for (int n = 0; n < looks * 5; n++)
        {
            clock.Now = clock.Now.AddMinutes(1);
            d.TickNow();
            if (n % 5 == 4) await d.KeepUpAsync();
        }
    }

    private List<string> Saved() => [.. store.Get("Thesis")!.Items.Select(i => i.What)];
    private Scene? Backup(string name = "Thesis") => File.Exists(Path.Combine(temp.Scenes, name + ".bak")) ? SceneJson.Read(File.ReadAllText(Path.Combine(temp.Scenes, name + ".bak")), name) : null;

    // ---- drift -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ASceneThatHonestlyGrowsIsSavedWithoutAWrap()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Sources, Make.Word(@"C:\t\Notes.docx"), Make.Folder(@"C:\t\Figures")];
        await Pass(2);
        Assert.Equal([Chapter.What, Sources.What, @"C:\t\Notes.docx", @"C:\t\Figures"], Saved());
        await Pass(40);
        Assert.Equal("Thesis", d.Current);
        // The version from when it was opened is still there.
        Assert.Equal(2, Backup()!.Items.Count);
        await d.WrapAsync("", None);
        Assert.Equal((4, 2), (Saved().Count, Backup()!.Items.Count));
    }

    [Fact]
    public async Task AlsoASceneOfOneWindowGrowsByTwo()
    {
        Thesis(Chapter);
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Other(1), Other(2)];
        await Pass(2);
        Assert.Equal(3, Saved().Count);
    }

    [Fact]
    public async Task OtherWorkEndsTheSceneAndLeavesItAsItWas()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter with { Place = Make.RightHalf }, Sources];
        await Pass(4);
        var last = clock.Now;
        host.Desktop = [Other(1), Other(2), Other(3)];
        await Pass(5);
        Assert.Equal("Thesis", d.Current);
        Assert.Equal([Chapter.What, Sources.What], Saved());
        await Pass(1);
        Assert.Null(d.Current);
        var s = store.Get("Thesis")!;
        Assert.Equal((Make.RightHalf, last, TimeSpan.FromMinutes(25)), (s.Items[0].Place!.Value, s.Wrapped!.Value, s.TimeSpent));
        await Pass(5);
        Assert.Equal([Chapter.What, Sources.What], Saved());
        // Neither does the next start of Cue take it for open.
        using var next = Director();
        Assert.Null(next.Current);
    }

    [Fact]
    public async Task ItsWindowsMinimisedBehindOtherWorkAreGivenMoreTime()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Other(1), Other(2), Chapter with { Minimized = true }, Sources with { Minimized = true }];
        await Pass(10);
        Assert.Equal("Thesis", d.Current);
        Assert.False(store.Get("Thesis")!.Items[0].Minimized);
        // The owner comes back, and the count starts again.
        host.Desktop = [Chapter, Sources];
        await Pass(2);
        host.Desktop = [Other(1), Chapter with { Minimized = true }];
        await Pass(23);
        Assert.Equal("Thesis", d.Current);
        await Pass(1);
        Assert.Null(d.Current);
        Assert.Equal(2, Saved().Count);
    }

    [Fact]
    public async Task WhereMostWindowsAreOtherWorkNothingJoinsAndNothingLeaves()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter with { Place = Make.RightHalf }, Other(1), Other(2), Other(3)];
        await Pass(10);
        Assert.Equal("Thesis", d.Current);
        Assert.Equal([Chapter.What, Sources.What], Saved());
        Assert.Equal(Make.RightHalf, store.Get("Thesis")!.Items[0].Place);
        // Said by the owner, it is what they want.
        await d.WrapAsync("", None);
        Assert.Equal(4, Saved().Count);
        Assert.Equal(2, Backup()!.Items.Count);
    }

    [Fact]
    public async Task ASceneDoesNotTurnIntoOtherWorkOneWindowAtATime()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Other(1)];
        await Pass(3);
        host.Desktop = [Other(1), Other(2)];
        await Pass(3);
        Assert.Equal([Chapter.What, "Other 1"], Saved());
        host.Desktop = [Other(2), Other(3), Other(4)];
        await Pass(7);
        Assert.Null(d.Current);
        Assert.Equal([Chapter.What, "Other 1"], Saved());
        Assert.Equal([Chapter.What, Sources.What], Backup()!.Items.Select(i => i.What));
    }

    [Fact]
    public async Task TheScenesOwnBrowserWindowMayShowAnyPage()
    {
        Thesis(Sources);
        host.Handles.Add(7);
        await d.OpenAsync("thesis", None);
        host.Desktop = [Make.Page("https://b.example/", "B") with { Window = 7 }];
        await Pass(12);
        Assert.Equal("Thesis", d.Current);
        Assert.Equal(["https://b.example/"], Saved());
        // The same page in a window that is not the scene's says nothing.
        host.Desktop = [Make.Page("https://c.example/", "C") with { Window = 8 }];
        await Pass(7);
        Assert.Null(d.Current);
        Assert.Equal(["https://b.example/"], Saved());
    }

    [Fact]
    public async Task GoingToAnotherSceneFromOtherWorkDoesNotSaveThatWork()
    {
        Thesis();
        store.Save(new Scene { Name = "Taxes", Items = [Make.App("Excel", "excel.exe")] });
        await d.OpenAsync("thesis", None);
        host.Desktop = [Other(1), Other(2), Other(3)];
        await Pass(2);
        await d.OpenAsync("taxes", None);
        Assert.Equal([Chapter.What, Sources.What], Saved());
    }

    [Fact]
    public async Task AWrapLongAfterTheLastWindowKeepsTheSceneAndSaysSo()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Other(1), Other(2)];
        await Pass(3);
        var r = await d.WrapAsync("", None);
        Assert.Contains(", but kept it as it was, because none of its windows were open", r.Fact);
        Assert.Equal([Chapter.What, Sources.What], Saved());
        Assert.Null(d.Current);
    }

    [Fact]
    public async Task AStarterIsFilledByTheWrapAndNotByWhatLiesAround()
    {
        store.Save(Starters.All[0]);
        store.Save(Starters.All[2]);
        await d.OpenAsync("focus", None);
        host.Desktop = [Chapter, Sources, Other(1)];
        await Pass(30);
        Assert.Equal("Focus", d.Current);
        Assert.Equal("Notepad", store.Get("Focus")!.Items[0].What);
        await d.WrapAsync("", None);
        Assert.Equal(3, store.Get("Focus")!.Items.Count);
        await d.OpenAsync("wind down", None);
        await Pass(3);
        Assert.Empty(store.Get("Wind down")!.Items);
    }

    // ---- the lid, the night, the monitor ----------------------------------------------------------------------------------

    [Fact]
    public async Task TheLidIsClosedAndTheEveningIsSaved()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Sources, Make.Word(@"C:\t\Chapter 3.docx")];
        await Pass(1);
        var evening = clock.Now;
        clock.Now = clock.Now.AddHours(10);
        d.TickNow();
        // In the morning something else is opened first. The scene goes on, but that does not join it.
        host.Desktop = [Chapter, Sources, Make.Word(@"C:\t\Chapter 3.docx"), Other(1)];
        await d.KeepUpAsync();
        Assert.Equal((3, evening), (Saved().Count, store.Get("Thesis")!.Seen));
        await Pass(3);
        Assert.Equal("Thesis", d.Current);
        Assert.Equal([Chapter.What, Sources.What, @"C:\t\Chapter 3.docx"], Saved());
    }

    [Fact]
    public async Task AfterANightWithOtherWindowsItIsSoonOver()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Sources];
        await Pass(2);
        clock.Now = clock.Now.AddHours(9);
        host.Desktop = [Other(1)];
        await Pass(3);
        Assert.Null(d.Current);
        Assert.Equal(2, Saved().Count);
    }

    [Fact]
    public async Task ALunchWithTheLidClosedChangesNothing()
    {
        Thesis();
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Sources];
        await Pass(2);
        clock.Now = clock.Now.AddHours(1);
        host.Desktop = [Chapter, Sources, Other(1)];
        await Pass(2);
        Assert.Equal(3, Saved().Count);
    }

    [Fact]
    public async Task AMonitorUnpluggedLeavesTheSceneAsItIsAtHome()
    {
        host.Monitors = 2;
        Thesis(Chapter, Sources with { Monitor = 1, Place = Make.LeftHalf });
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Sources with { Monitor = 1, Place = Make.LeftHalf }];
        await Pass(2);
        // Windows minimises what was on the monitor that is gone.
        host.Monitors = 1;
        host.Desktop = [Chapter, Sources with { Minimized = true }];
        await Pass(3);
        await d.WrapAsync("", None);
        var page = store.Get("Thesis")!.Items[1];
        Assert.Equal((1, Make.LeftHalf, false), (page.Monitor, page.Place!.Value, page.Minimized));
    }

    // ---- the version before, and names -------------------------------------------------------------------------------------

    [Fact]
    public async Task TheVersionBeforeComesBack()
    {
        Thesis();
        Assert.Contains("no earlier version", (await d.BackAsync("thesis", None)).Fact);
        await d.OpenAsync("thesis", None);
        host.Desktop = [Chapter, Other(1), Other(2)];
        await Pass(2);
        await d.WrapAsync("", None);
        await d.OpenAsync("thesis", None);
        Assert.Equal("brought back the scene \"Thesis\" as it was before, with Chapter 2.docx and A", (await d.BackAsync("", None)).Fact);
        Assert.Null(d.Current);
        Assert.Equal([Chapter.What, Sources.What], Saved());
        Assert.Equal(2, store.Get("Thesis")!.TimesOpened);
        // And once more is the way forward again.
        Assert.True((await d.BackAsync("thesis", None)).Ok);
        Assert.Equal(3, Saved().Count);
    }

    [Fact]
    public async Task SavingAsksOnlyWhereAnotherSceneWouldBeReplaced()
    {
        Thesis();
        Assert.Equal("Thesis", d.Replaces("my thesis"));
        Assert.Null(d.Replaces("taxes"));
        Assert.Null(d.Replaces(""));
        await d.OpenAsync("thesis", None);
        Assert.Null(d.Replaces("thesis"));
        // After a restart it only seems to be open.
        using var next = Director();
        Assert.Equal("Thesis", next.Replaces("thesis"));
    }

    [Theory]
    [InlineData("Thesis", "My thesis")]
    [InlineData("Resume", "Résumé")]
    [InlineData("Thesis", "THESIS")]
    [InlineData("Thesis", "PhD")]
    public void ASceneMayTakeAnyNameThatIsNotTaken(string from, string to)
    {
        store.Save(new Scene { Name = from, Items = [Chapter] });
        store.Save(new Scene { Name = from, Items = [Sources] });
        Assert.Null(store.Rename(from, to));
        Assert.Equal([to], store.Names);
        Assert.Equal([to], temp.Store().Names);
        // With its version before.
        Assert.Equal(Chapter.What, store.Back(to)!.Items[0].What);
    }

    [Fact]
    public void ANameThatIsTakenIsRefusedWithTheSceneThatHasIt()
    {
        Thesis();
        store.Save(new Scene { Name = "Taxes" });
        Assert.Equal("There is a scene called Thesis already.", store.Rename("Taxes", "my thesis"));
        Assert.Equal("A scene needs a name.", store.Rename("Taxes", " "));
        Assert.Equal("That scene is gone.", store.Rename("Cooking", "Baking"));
        Assert.Equal(["Taxes", "Thesis"], store.Names.Order());
    }

    // ---- mood ------------------------------------------------------------------------------------------------------------

    private void Moods()
    {
        foreach (var s in Starters.All) store.Save(s);
        Thesis();
    }

    [Fact]
    public async Task AWrapPutsBackWhatTheMoodChanged()
    {
        Moods();
        await d.OpenAsync("wind down", None);
        Assert.Equal((15, (true, true)), (host.Volume, host.Dark));
        await d.WrapAsync("", None);
        Assert.Equal((50, (false, false)), (host.Volume, host.Dark));
        Assert.False(File.Exists(store.MoodFile));
    }

    [Fact]
    public async Task WhatTheOwnerChangedSinceIsTheirs()
    {
        Moods();
        host.Dark = (false, true);
        await d.OpenAsync("wind down", None);
        host.Volume = 40;
        await d.WrapAsync("", None);
        Assert.Equal((40, (false, true)), (host.Volume, host.Dark));
    }

    [Fact]
    public async Task FromSceneToSceneTheFirstValueIsKept()
    {
        Moods();
        await d.OpenAsync("focus", None);
        await d.OpenAsync("meeting", None);
        Assert.Equal(60, host.Volume);
        Assert.Equal(2, host.Changes);
        await d.OpenAsync("thesis", None);
        Assert.Equal(50, host.Volume);
        // The same when a new scene is built.
        await d.OpenAsync("wind down", None);
        d.Put(new Step.Put(Slot.Left, PutKind.App, "Notion"));
        await d.CurtainAsync("", None);
        Assert.Equal((50, (false, false)), (host.Volume, host.Dark));
    }

    [Fact]
    public async Task ItSurvivesARestartOfCue()
    {
        Moods();
        await d.OpenAsync("wind down", None);
        using var next = Director();
        Assert.Equal("Wind down", next.Current);
        await next.WrapAsync("", None);
        Assert.Equal((50, (false, false)), (host.Volume, host.Dark));
        // Cue comes back only the next day: the scene is over, and so is its mood.
        await d.OpenAsync("wind down", None);
        clock.Now = clock.Now.AddHours(12);
        using var later = Director();
        Assert.Null(later.Current);
        await later.MoodWork;
        Assert.Equal((50, (false, false)), (host.Volume, host.Dark));
    }

    /// <summary>A virus scanner or a sync program has the file open just then.</summary>
    [Fact]
    public async Task WhatWasThereBeforeIsNotForgottenWhenItsFileIsHeld()
    {
        Moods();
        await d.OpenAsync("wind down", None);
        using (var held = new FileStream(store.MoodFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            host.OnReadMood = held.Dispose;
            await d.OpenAsync("meeting", None);
        }
        host.OnReadMood = null;
        await d.WrapAsync("", None);
        Assert.Equal((50, (false, false)), (host.Volume, host.Dark));
    }

    [Fact]
    public async Task TheMorningAfterWindDownIsLightAgain()
    {
        Moods();
        await d.OpenAsync("wind down", None);
        await Pass(6);
        Assert.Equal("Wind down", d.Current);
        clock.Now = clock.Now.AddHours(8);
        await Pass(1);
        Assert.Null(d.Current);
        Assert.Equal((50, (false, false)), (host.Volume, host.Dark));
    }

    [Fact]
    public async Task ASceneThatEndsByItselfOrIsDeletedPutsItBackToo()
    {
        store.Save(new Scene { Name = "Thesis", Items = [Chapter], Wrapped = clock.Now.AddDays(-1), Mood = new() { Volume = 0 } });
        await d.OpenAsync("thesis", None);
        Assert.Equal((0, true), host.Sound["speakers"]);
        host.Desktop = [Other(1)];
        await Pass(6);
        Assert.Equal((50, false), host.Sound["speakers"]);
        await d.OpenAsync("thesis", None);
        store.Delete("Thesis");
        Assert.Null(d.Current);
        await d.MoodWork;
        Assert.Equal((50, false), host.Sound["speakers"]);
    }

    [Fact]
    public async Task HeadphonesHaveAVolumeOfTheirOwn()
    {
        Moods();
        host.Sound["headphones"] = (80, false);
        await d.OpenAsync("focus", None);
        host.Output = "headphones";
        await d.WrapAsync("", None);
        Assert.Equal((50, 80), (host.Volume, host.Sound["headphones"].Volume));
        await d.OpenAsync("focus", None);
        host.Output = "speakers";
        await d.OpenAsync("meeting", None);
        Assert.Equal((60, 80), (host.Volume, host.Sound["headphones"].Volume));
    }

    [Theory]
    [InlineData("")]
    [InlineData("headphones")]
    public async Task SpeakersThatAreOutOfReachGetTheirVolumeBackLater(string instead)
    {
        Moods();
        host.Sound["headphones"] = (80, false);
        await d.OpenAsync("focus", None);
        var speakers = host.Sound["speakers"];
        host.Sound.Remove("speakers");
        host.Output = instead;
        await d.WrapAsync("", None);
        await d.OpenAsync("thesis", None);
        host.Sound["speakers"] = speakers;
        host.Output = "speakers";
        await d.WrapAsync("", None);
        Assert.Equal((50, 80), (host.Volume, host.Sound["headphones"].Volume));
        Assert.False(File.Exists(store.MoodFile));
    }

    [Fact]
    public async Task WhatCannotBeReadIsNotTouchedAndComesBackLater()
    {
        Moods();
        await d.OpenAsync("focus", None);
        host.Deaf = true;
        await d.WrapAsync("", None);
        Assert.Equal(25, host.Volume);
        host.Deaf = false;
        await d.OpenAsync("thesis", None);
        Assert.Equal(50, host.Volume);
        host.Deaf = true;
        await d.OpenAsync("focus", None);
        Assert.Equal(50, host.Volume);
    }

    [Fact]
    public async Task AMoodCanBeAskedForAndChanged()
    {
        Moods();
        Assert.Equal("Wind down sets the volume to 15% and turns on dark mode. Both go back when you leave the scene.", d.MoodOf("wind down"));
        Assert.Equal("Thesis only opens its windows. It changes neither the volume nor dark mode.", d.MoodOf("thesis"));
        Assert.Equal("", d.MoodOf(""));
        await d.OpenAsync("wind down", None);
        Assert.StartsWith("Wind down", d.MoodOf(""));
        // It shows at once in the scene that is open.
        Assert.Equal("changed the scene \"Wind down\". Wind down turns on dark mode. That goes back when you leave the scene", (await d.MoodAsync("", "volume off", None)).Fact);
        Assert.Equal((50, (true, true)), (host.Volume, host.Dark));
        Assert.True((await d.MoodAsync("wind down", "off", None)).Ok);
        Assert.Equal((false, false), host.Dark);
        Assert.True(temp.Store().Get("Wind down")!.Mood is { Off: true, Dark: true, Volume: null });
        Assert.Equal("Switched off: turn on dark mode.", MoodWords.Line(store.Get("Wind down")!.Mood));
        await d.MoodAsync("wind down", "on", None);
        Assert.Equal((true, true), host.Dark);
        await d.WrapAsync("", None);
        Assert.Equal((50, (false, false)), (host.Volume, host.Dark));
        Assert.False((await d.MoodAsync("", "off", None)).Ok);
        Assert.False((await d.MoodAsync("wind down", "volume 200", None)).Ok);
    }

    [Fact]
    public async Task WhoeverShowsTheOpenSceneIsTold()
    {
        Thesis();
        var told = new SemaphoreSlim(0);
        d.Changed += () => told.Release();
        await d.OpenAsync("thesis", None);
        Assert.True(await told.WaitAsync(Speed.Enough));
        await d.WrapAsync("", None);
        Assert.True(await told.WaitAsync(Speed.Enough));
    }

    // ---- files with the same name ------------------------------------------------------------------------------------------

    [Fact]
    public void AMissingFileIsReplacedOnlyByTheOneFileWithItsName()
    {
        const string gone = @"C:\Thesis\Chapter 2.docx";
        Assert.Equal(new(@"D:\Drafts\chapter 2.docx", "Chapter 2.docx was not where it was, so the one from the folder \"Drafts\" was opened"),
            Namesakes.Choose(gone, [@"D:\Drafts\chapter 2.docx", @"d:\drafts\Chapter 2.docx", @"D:\Drafts\Chapter 2.pdf", @"D:\Drafts\Old Chapter 2.docx"]));
        Assert.Equal(new(null, "Chapter 2.docx is not where it was any more, and 2 other folders have a file with that name"), Namesakes.Choose(gone, [@"D:\a\Chapter 2.docx", @"D:\b\Chapter 2.docx"]));
        Assert.Equal(new(null, "Chapter 2.docx is not where it was any more"), Namesakes.Choose(gone, []));
        Assert.EndsWith("so the one from E: was opened", Namesakes.Choose(gone, [@"E:\Chapter 2.docx"]).Said);
    }

    [Fact]
    public async Task TheOwnerHearsThatAFileIsFromAnotherFolder()
    {
        Thesis();
        host.OnPlace = (i, _) => Task.FromResult(i.Kind == PutKind.File ? StepResult.Did("opened Chapter 2.docx", "Chapter 2.docx was not where it was, so the one from the folder \"Drafts\" was opened") : StepResult.Miss("A could not be opened"));
        var r = await d.OpenAsync("thesis", None);
        Assert.True(r.Ok);
        Assert.Equal("opened the scene \"Thesis\", but Chapter 2.docx was not where it was, so the one from the folder \"Drafts\" was opened and A could not be opened", r.Fact);
    }
}
