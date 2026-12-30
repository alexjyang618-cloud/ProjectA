using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public class SceneStoreTests
{
    [Fact]
    public void ANewOwnerFindsStarterScenes()
    {
        using var t = new Temp();
        Assert.Equal(["Focus", "Meeting", "Wind down"], t.Store().Names);
        // Deleted ones do not come back.
        Assert.True(t.Store().Delete("Meeting"));
        Assert.Equal(["Focus", "Wind down"], t.Store().Names);
        foreach (var s in t.Store().All) Assert.DoesNotContain(s.Items, i => SceneItems.IsNoise(i));
    }

    [Fact]
    public void ASceneComesBackAsItWas()
    {
        using var t = new Temp();
        var scene = new Scene
        {
            Name = "Thesis", LeftOff = "You had \"Chapter 2\" open – naïve.", Opened = new DateTime(2026, 12, 23, 9, 0, 0), Wrapped = new DateTime(2026, 12, 23, 11, 30, 5), Seen = new DateTime(2026, 12, 23, 10, 0, 0), TimesOpened = 4, TimeSpent = new TimeSpan(1, 3, 20, 0),
            Mood = new() { Volume = 20, Dark = false, Music = "spotify:playlist:abc", Accent = "#112233" },
            Items = [Make.Word(), Make.Page("https://a.example/?q=ä", "A", "https://b.example/") with { Monitor = 1, Profile = "Profile 1" }, new() { Kind = PutKind.App, What = "Clock", Slot = Slot.RightThird }, Make.App("Slack", "slack.exe", min: true)],
        };
        Assert.True(t.Empty().Save(scene));
        var back = t.Store().Get("thesis")!;
        Assert.Equal(scene.Items.Select(i => i with { Tabs = [] }), back.Items.Select(i => i with { Tabs = [] }));
        Assert.Equal(scene.Items[1].Tabs, back.Items[1].Tabs);
        Assert.Equal(scene with { Items = back.Items }, back);
        var text = File.ReadAllText(Path.Combine(t.Scenes, "Thesis.json"));
        Assert.Contains("naïve", text);
        Assert.Contains("\"slot\": \"rightThird\"", text);
        Assert.DoesNotContain("midX", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AHandEditedFileIsForgiven()
    {
        using var t = new Temp();
        var store = t.Empty();
        File.WriteAllText(Path.Combine(t.Scenes, "My own.json"), """
            {
              // by hand
              "Items": [
                { "kind": "banana", "what": "https://a.example" },
                { "kind": "App", "what": "Notepad", "slot": "top left", "monitor": "2" },
                { "what": "C:\\x\\a.docx", "place": [0, 0, 0.5, 1], "tabs": "no" },
                { "kind": "app" }, 7, null,
                { "what": "Slack", "place": { "x": 0, "y": 0, "w": 0, "h": 1 }, "slot": "nowhere", },
              ],
              "mood": { "volume": "140%", "dark": "true", "accent": "red" }, "timesOpened": -3, "opened": "yesterday",
            }
            """);
        var s = store.Get("my own")!;
        Assert.Equal("My own", s.Name);
        Assert.Equal([PutKind.Url, PutKind.App, PutKind.File, PutKind.App], s.Items.Select(i => i.Kind));
        Assert.Equal(Slot.TopLeft, s.Items[1].Slot);
        Assert.Equal(2, s.Items[1].Monitor);
        Assert.Equal(Make.LeftHalf, s.Items[2].Place);
        Assert.Null(s.Items[3].Place);
        Assert.Null(s.Items[3].Slot);
        Assert.Equal((100, true, "", 0), (s.Mood.Volume, s.Mood.Dark, s.Mood.Accent, s.TimesOpened));
        Assert.Null(s.Opened);
    }

    /// <summary>Half an emoji in one title made every scene unreadable, and with it the start of Cue.</summary>
    [Fact]
    public void HalfAnEmojiInATitleCostsOnlyItself()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Thesis" });
        File.WriteAllText(Path.Combine(t.Scenes, "Cats.json"), """{ "name": "Cats", "leftOff": "a \\ud83d b \ud83d\ude00 c \ud83d", "items": [{ "what": "Slack", "title": "\ude00 Slack" }] }""");
        var s = store.Get("Cats")!;
        Assert.Equal((@"a \ud83d b 😀 c " + '\ufffd', "\ufffd Slack"), (s.LeftOff, Assert.Single(s.Items).Title));
        Assert.Equal(["Cats", "Thesis"], store.Names);
    }

    /// <summary>It read as a scene without any windows, and the next opening of the scene wrote that over the file.</summary>
    [Fact]
    public void AFileWithAKeyTwiceIsBrokenAndNotEmpty()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Taxes", Items = [Make.App("Slack")] });
        store.Save(new Scene { Name = "Taxes", Items = [Make.App("Slack"), Make.App("Clock")] });
        File.WriteAllText(Path.Combine(t.Scenes, "Taxes.json"), """{ "name": "Taxes", "items": [], "items": [{ "what": "Slack" }] }""");
        Assert.Single(t.Store().Get("Taxes")!.Items);
    }

    [Fact]
    public void ABrokenFileFallsBackToTheVersionBefore()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Taxes", LeftOff = "one" });
        store.Save(new Scene { Name = "Taxes", LeftOff = "two" });
        var path = Path.Combine(t.Scenes, "Taxes.json");
        Assert.True(File.Exists(Path.Combine(t.Scenes, "Taxes.bak")));
        File.WriteAllText(path, "{ \"name\": \"Tax");
        store = t.Store();
        Assert.Equal("one", store.Get("Taxes")?.LeftOff);
        // Saving repairs the file, and the good backup is not replaced by the broken text.
        store.Save(store.Get("Taxes")! with { LeftOff = "three" });
        Assert.Equal("three", t.Store().Get("Taxes")?.LeftOff);
        Assert.Contains("one", File.ReadAllText(Path.Combine(t.Scenes, "Taxes.bak")));
    }

    /// <summary>The version before was taken for good, although the file was only held for a moment, and the next save wrote it over the newer one.</summary>
    [Fact]
    public void AFileThatIsHeldForAMomentIsReadAgain()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Taxes", LeftOff = "one" });
        store.Save(new Scene { Name = "Taxes", LeftOff = "two" });
        FileStream Hold() => new(Path.Combine(t.Scenes, "Taxes.json"), FileMode.Open, FileAccess.Read, FileShare.None);

        var next = t.Store();
        using (Hold()) Assert.Equal("one", next.Get("Taxes")?.LeftOff);
        Assert.Equal("two", next.Get("Taxes")?.LeftOff);

        // Changed by another program that still holds it: what is known does not go back to the version before.
        File.WriteAllText(Path.Combine(t.Scenes, "Taxes.json"), SceneJson.Write(new Scene { Name = "Taxes", LeftOff = "three" }));
        using (Hold()) Assert.Equal("two", next.Get("Taxes")?.LeftOff);
        Assert.Equal("three", next.Get("Taxes")?.LeftOff);
    }

    [Fact]
    public void ANoteDoesNotPushOutTheBackup()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Taxes", LeftOff = "one" });
        store.Save(new Scene { Name = "Taxes", LeftOff = "two" });
        store.Save(new Scene { Name = "Taxes", LeftOff = "three" }, keepBackup: true);
        Assert.Contains("one", File.ReadAllText(Path.Combine(t.Scenes, "Taxes.bak")));
    }

    [Fact]
    public void ADeletedSceneCanBeRescuedByHand()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Taxes" });
        Assert.True(store.Delete("taxes"));
        Assert.Empty(store.Names);
        Assert.Null(t.Store().Get("Taxes"));
        File.Move(Path.Combine(t.Scenes, "Taxes.bak"), Path.Combine(t.Scenes, "Taxes.json"));
        Assert.NotNull(store.Get("Taxes"));
        Assert.False(store.Delete("Thesis"));
    }

    [Fact]
    public void ChangesOnDiskAreSeen()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Taxes" });
        t.Store().Save(new Scene { Name = "Thesis" });
        Assert.NotNull(store.Get("Thesis"));
        File.Delete(Path.Combine(t.Scenes, "Taxes.json"));
        Assert.Null(store.Get("Taxes"));
        Assert.Equal(["Thesis"], store.Names);
    }

    [Theory]
    [InlineData("A/B: \"C\"?", "A_B_ _C__")]
    [InlineData("con", "_con")]
    [InlineData("COM1.x", "_COM1.x")]
    [InlineData("Common", "Common")]
    [InlineData("...", "Scene")]
    [InlineData(@"..\..\Startup\x", "_.._Startup_x")]
    public void FileNamesAreSafe(string name, string file) => Assert.Equal(file, SceneStore.FileName(name));

    [Fact]
    public void NamesThatShareAFileNameStayApart()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "???", LeftOff = "a" });
        store.Save(new Scene { Name = "***", LeftOff = "b" });
        Assert.Equal(("a", "b"), (store.Get("???")!.LeftOff, store.Get("***")!.LeftOff));
        Assert.Equal(2, Directory.GetFiles(t.Scenes, "*.json").Length);
    }

    [Fact]
    public void ANewNameGetsANumberWhenItIsTaken()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Laptop shopping" });
        store.Save(new Scene { Name = "laptop shopping 2" });
        Assert.Equal("Laptop shopping 3", store.FreeName("Laptop shopping"));
        Assert.Equal("Gifts", store.FreeName("Gifts"));
    }

    [Fact]
    public void TheLastUsedSceneComesFirst()
    {
        using var t = new Temp();
        var store = t.Empty();
        store.Save(new Scene { Name = "Old", Opened = new DateTime(2026, 1, 1) });
        store.Save(new Scene { Name = "New", Opened = new DateTime(2026, 5, 1), Wrapped = new DateTime(2026, 5, 2) });
        store.Save(new Scene { Name = "Never" });
        Assert.Equal(["New", "Old", "Never"], store.Names);
    }

    [Fact]
    public async Task ManyThreadsAtOnceAreFine()
    {
        using var t = new Temp();
        var store = t.Empty();
        await Task.WhenAll(Enumerable.Range(0, 40).Select(n => Task.Run(() => { store.Save(new Scene { Name = "Scene no " + n % 8, TimesOpened = n }); _ = store.Names; store.Find("scene no 3"); })));
        Assert.Equal(8, t.Store().Names.Count);
        Assert.Empty(Directory.GetFiles(t.Scenes, "*.tmp"));
    }

    [Fact]
    public void AFolderThatCannotBeWrittenIsAFalseNotACrash()
    {
        using var t = new Temp();
        Directory.CreateDirectory(Path.Combine(t.Root, "roaming"));
        File.WriteAllText(t.Scenes, "a file where the folder should be");
        var store = t.Store();
        Assert.Empty(store.Names);
        Assert.False(store.Save(new Scene { Name = "Taxes" }));
    }

    [Fact]
    public void AccentsAreColoursAndStayTheSame()
    {
        Assert.True(Accents.IsColor(Accents.For("Taxes")));
        Assert.Equal(Accents.For("Taxes"), Accents.For("my taxes scene"));
        Assert.Equal("#123456", Accents.For(new Scene { Name = "x", Mood = new() { Accent = "#123456" } }));
    }
}
