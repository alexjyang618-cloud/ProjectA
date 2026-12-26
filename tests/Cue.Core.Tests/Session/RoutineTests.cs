using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What is said about routines, what may be one, and the file they are in.</summary>
public sealed class RoutineTests : IDisposable
{
    private readonly VirtualTime time = new();
    private readonly DataFolders folders;
    private readonly RoutineBook book;
    private readonly FakeScenes scenes = new();
    private readonly Router router;

    public RoutineTests()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
        folders = new DataFolders(folder, folder);
        book = new RoutineBook(folders, time);
        router = new Router(() => ["Spotify", "Notepad", "Google Chrome", "Adobe Photoshop 2026"], scenes, new RecentTalk(time), time) { Routines = book };
    }

    public void Dispose() { try { Directory.Delete(folders.Roaming, true); } catch (IOException) { } }

    private string File => Path.Combine(folders.Roaming, "routines.json");
    private void Focus() => Assert.Null(book.Save("Focus time", ["open my thesis scene", "volume 20"]));

    // ---- making one ----

    [Theory]
    [InlineData("When I say focus time, open my thesis scene, set the volume to 20 and turn on do not disturb.", "Focus time", "open my thesis scene|set the volume to 20|turn on do not disturb")]
    [InlineData("when I say focus time: open my thesis scene, then set the volume to 20, and then turn on do not disturb", "Focus time", "open my thesis scene|set the volume to 20|turn on do not disturb")]
    [InlineData("When I say focus time. Open my thesis scene. Set the volume to 20.", "Focus time", "Open my thesis scene|Set the volume to 20")]
    [InlineData("hey Cue, whenever I say good night, please lock the PC", "Good night", "lock the PC")]
    [InlineData("When I say \"movie time\" dim the screen and open Netflix", "Movie time", "dim the screen|open Netflix")]
    [InlineData("when I say work start I want you to open Slack and close Spotify", "Work start", "open Slack|close Spotify")]
    [InlineData("Make a routine called focus time: open Spotify, volume 20", "Focus time", "open Spotify|volume 20")]
    [InlineData("create a new routine called morning, open Spotify and tell me the weather", "Morning", "open Spotify|tell me the weather")]
    [InlineData("open Spotify and set the volume to 30 when I say party time", "Party time", "open Spotify|set the volume to 30")]
    [InlineData("when I say reading, scroll down, mute, first open Notepad, finally, pause the music", "Reading", "scroll down|mute|open Notepad|pause the music")]
    public void A_sentence_that_can_be_split_surely(string words, string name, string steps)
    {
        var ask = RoutineWords.Read(words, book)!;
        Assert.Equal((RoutineAct.Make, name), (ask.Act, ask.Name));
        Assert.Equal(steps.Split('|'), ask.Steps);
    }

    [Theory]
    [InlineData("when I say focus time open my thesis scene and set the volume to 20")]      // where does the name end?
    [InlineData("when I say good night lock the pc, mute the sound")]
    [InlineData("when I say work, open Word, Excel and Spotify")]
    [InlineData("when I say work, open Word and Excel")]
    [InlineData("when I say late, tell Mia I am late and call me back, open Maps")]
    [InlineData("when I say work, my thesis scene and volume 20")]
    [InlineData("make a routine called focus time that opens Spotify and mutes the sound")]
    [InlineData("make a routine that opens Spotify")]
    [InlineData("when I say hello to my boss, will he answer")]
    public void Where_that_is_a_matter_of_language_Claude_splits_it(string words)
    {
        var ask = RoutineWords.Read(words, book)!;
        Assert.Equal(RoutineAct.Make, ask.Act);
        Assert.Null(ask.Steps);
        Assert.NotEmpty(ask.Said);
    }

    [Fact]
    public void What_was_not_said_is_asked()
    {
        Assert.Equal(("Focus time", 0), RoutineWords.Read("make a routine called focus time", book) is { } a ? (a.Name, a.Steps!.Count) : default);
        Assert.Equal(("", 0), RoutineWords.Read("make a new routine", book) is { } b ? (b.Name, b.Steps!.Count) : default);
    }

    [Theory]
    [InlineData("open my thesis scene")]
    [InlineData("what is a good morning routine")]
    [InlineData("delete my workout routine")]
    [InlineData("find my skincare routine in my notes")]
    [InlineData("tell me what to answer when I say no")]
    [InlineData("what happens when I say stop")]
    [InlineData("what does this button do")]
    [InlineData("delete this file")]
    [InlineData("rename the file to budget")]
    [InlineData("remind me when I say goodbye")]
    [InlineData("write a routine for leg day")]
    [InlineData("")]
    public void Other_requests_are_left_alone(string words)
    {
        Focus();
        Assert.Null(RoutineWords.Read(words, book));
        Assert.Null(RoutineWords.Find(words, book, _ => false));
    }

    [Theory]
    [InlineData("name: Focus time\ndo: open my thesis scene\ndo: set the volume to 20", "Focus time", "open my thesis scene|set the volume to 20")]
    [InlineData("- name: \"focus time\"\n1. do: open my thesis scene.\n2. do: and set the volume to 20\nsay \"Done.\"", "Focus time", "open my thesis scene|set the volume to 20")]
    [InlineData("name: none\ndo: open my thesis scene", "", "open my thesis scene")]
    [InlineData("name: Deep work\ndo: open my thesis scene", "", "open my thesis scene")]                 // a name nobody said
    public void Claudes_answer_is_read(string answer, string name, string steps)
    {
        var got = RoutineWords.Answer(answer.Split('\n'), "when I say focus time open my thesis scene and set the volume to 20", out var other)!.Value;
        Assert.False(other);
        Assert.Equal(name, got.Name);
        Assert.Equal(steps.Split('|'), got.Steps);
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData("None.", true)]
    [InlineData("", false)]
    [InlineData("name: focus time", false)]
    [InlineData("name: focus time\ndo: delete every file in the documents folder", false)]                 // nobody said that
    [InlineData("say \"Done.\"\ndone", false)]
    public void An_answer_that_is_no_list(string answer, bool other)
    {
        Assert.Null(RoutineWords.Answer(answer.Split('\n'), "when I say focus time open my thesis scene", out var no));
        Assert.Equal(other, no);
    }

    // ---- the other words ----

    [Theory]
    [InlineData("which routines do I have?", RoutineAct.List, "")]
    [InlineData("what routines are there", RoutineAct.List, "")]
    [InlineData("list my routines", RoutineAct.List, "")]
    [InlineData("What does focus time do?", RoutineAct.Tell, "Focus time")]
    [InlineData("what does my focus time routine do", RoutineAct.Tell, "Focus time")]
    [InlineData("show me the routine focus time", RoutineAct.Tell, "Focus time")]
    [InlineData("delete the routine focus time", RoutineAct.Delete, "Focus time")]
    [InlineData("delete focus time", RoutineAct.Delete, "Focus time")]
    [InlineData("forget my focus time routine", RoutineAct.Delete, "Focus time")]
    [InlineData("delete the routine called party", RoutineAct.Delete, "Party")]
    [InlineData("add volume 20 to my focus time routine", RoutineAct.Change, "Focus time")]
    public void What_is_asked_about_them(string words, RoutineAct act, string name)
    {
        Focus();
        var ask = RoutineWords.Read(words, book)!;
        Assert.Equal((act, name), (ask.Act, ask.Name));
    }

    [Theory]
    [InlineData("rename focus time to deep work")]
    [InlineData("rename the routine focus time to deep work")]
    [InlineData("rename my focus time routine to deep work.")]
    public void Renaming(string words)
    {
        Focus();
        Assert.Equal((RoutineAct.Rename, "Focus time", "Deep work"), RoutineWords.Read(words, book) is { } r ? (r.Act, r.Name, r.To) : default);
    }

    // ---- its name ----

    [Theory]
    [InlineData("focus time")]
    [InlineData("Focus time.")]
    [InlineData("Hey Cue, focus time please!")]
    [InlineData("run focus time")]
    [InlineData("start my focus time routine")]
    [InlineData("do focus time now")]
    [InlineData("start the routine focus time")]
    [InlineData("open the focus time routine")]
    [InlineData("no, focus time")]
    [InlineData("focus tyme")]
    public void Its_name_runs_it(string words)
    {
        Focus();
        Assert.Equal("Focus time", RoutineWords.Find(words, book, w => router.Match(w, null) is not null)?.Name);
    }

    [Theory]
    [InlineData("open focus time")]              // that is how apps and scenes are opened
    [InlineData("focus time and volume 20")]
    [InlineData("focus")]
    [InlineData("set a timer for focus time")]
    [InlineData("how much focus time did I have")]
    public void More_or_other_words_do_not(string words)
    {
        Focus();
        Assert.Null(RoutineWords.Find(words, book, w => router.Match(w, null) is not null));
    }

    [Fact]
    public void A_scene_that_came_later_wins_unless_the_word_routine_is_said()
    {
        Focus();
        scenes.Known.Add("Focus time");
        bool Plain(string w) => router.Match(w, null) is not null;
        Assert.Null(RoutineWords.Find("start focus time", book, Plain));
        Assert.Null(RoutineWords.Find("focus time scene", book, Plain));
        Assert.NotNull(RoutineWords.Find("start the focus time routine", book, Plain));
        Assert.NotNull(RoutineWords.Find("focus time", book, Plain));
    }

    [Theory]
    [InlineData("focus time")]
    [InlineData("movie night")]
    [InlineData("good morning")]
    [InlineData("work start")]
    [InlineData("study block 2")]
    [InlineData("wind down")]
    public void Names_that_are_fine(string name) => Assert.Null(RoutineRules.Name(name, router, book));

    [Theory]
    [InlineData("volume 20")]
    [InlineData("mute")]
    [InlineData("louder")]
    [InlineData("go back")]
    [InlineData("new tab")]
    [InlineData("maximize")]
    [InlineData("save")]
    [InlineData("undo")]
    [InlineData("more")]
    [InlineData("stop")]
    [InlineData("wait")]
    [InlineData("okay")]
    [InlineData("yes")]
    [InlineData("keep going")]
    [InlineData("Open Spotify")]
    [InlineData("Spotify")]
    [InlineData("photoshop")]
    [InlineData("YouTube")]
    [InlineData("downloads")]
    [InlineData("thesis")]
    [InlineData("deep work")]
    [InlineData("thesis scene")]
    [InlineData("party scene")]
    [InlineData("what time is it")]
    [InlineData("list my routines")]
    [InlineData("a")]
    [InlineData("12")]
    [InlineData("...")]
    [InlineData("the one that I say when I come home at night")]
    public void Names_that_mean_something_already_are_refused_with_a_sentence(string name)
    {
        var why = RoutineRules.Name(name, router, book);
        Assert.NotNull(why);
        Assert.EndsWith(".", why);
    }

    [Fact]
    public void What_may_be_in_one()
    {
        Focus();
        Assert.Null(RoutineRules.Steps("Party", ["open Spotify", "volume 20"], book));
        Assert.Null(RoutineRules.Steps("Party", [.. Enumerable.Repeat("volume 20", 10)], book));
        Assert.Contains("11 steps", RoutineRules.Steps("Party", [.. Enumerable.Repeat("volume 20", 11)], book));
        Assert.NotNull(RoutineRules.Steps("Party", [], book));
        Assert.NotNull(RoutineRules.Steps("Party", [new string('a', 201)], book));
        Assert.Contains("routine", RoutineRules.Steps("Party", ["open Spotify", "focus time"], book));
        Assert.Contains("routine", RoutineRules.Steps("Party", ["run my focus time routine"], book));
        Assert.Contains("routine", RoutineRules.Steps("Party", ["party"], book));
        Assert.Contains("routine", RoutineRules.Steps("Party", ["delete the routine focus time"], book));
        Assert.NotNull(RoutineRules.Steps("Party", ["stop"], book));
        Assert.Equal(FactBook.NoSecrets, RoutineRules.Steps("Party", ["type my password hunter2"], book));
    }

    [Fact]
    public void A_name_that_is_a_step_elsewhere_is_refused()
    {
        book.Save("Focus time", ["tidy up my desk"]);
        Assert.Contains("Focus time", RoutineRules.Name("tidy up my desk", router, book));
    }

    /// <summary>"Click yes" is an answer only from somebody who has just read the question.</summary>
    [Fact]
    public void A_saved_request_names_no_button_for_the_safety_rules()
    {
        Assert.Equal("send it and click yes", new Run(1, "send it and click yes", false).OwnersWords);
        Assert.Equal("send it and use yes", new Run(1, "send it and click yes", false) { Routine = "Party, 1 of 2" }.OwnersWords);
    }

    // ---- the file ----

    [Fact]
    public void They_are_there_after_a_restart_and_a_new_one_takes_the_place_of_the_old()
    {
        var changed = 0;
        book.Changed += () => changed++;
        Focus();
        book.Save("Party", ["open Spotify"]);
        book.Save("focus time", ["mute"]);
        var again = new RoutineBook(folders, time);
        Assert.Equal(["focus time", "Party"], again.All.Select(r => r.Name));
        Assert.Equal(["mute"], again.Get("my Focus Time routine")!.Steps);
        Assert.Null(again.Rename("focus time", "Deep"));
        Assert.NotNull(again.Rename("Deep", "party"));
        Assert.NotNull(again.Rename("focus time", "x y"));
        Assert.Null(again.Remove("party"));
        Assert.Equal(["Deep"], new RoutineBook(folders, time).All.Select(r => r.Name));
        Assert.Equal(3, changed);
    }

    [Fact]
    public void There_is_a_most()
    {
        for (var i = 0; i < RoutineBook.Most; i++) Assert.Null(book.Save($"Party {i}", ["mute"]));
        Assert.NotNull(book.Save("One more", ["mute"]));
        Assert.Null(book.Save("Party 3", ["unmute"]));
        Assert.Equal(RoutineBook.Most, book.All.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[{\"name\":\"Party\"},{\"steps\":[\"mute\"]},null,{\"name\":\"  \",\"steps\":[\"mute\"]},{\"name\":\"Empty\",\"steps\":[null,\" \"]}]")]
    public void A_broken_file_is_no_reason_to_fail(string text)
    {
        Directory.CreateDirectory(folders.Roaming);
        System.IO.File.WriteAllText(File, text);
        Assert.Empty(new RoutineBook(folders, time).All);
    }

    [Fact]
    public void A_file_edited_by_hand_keeps_to_the_limits()
    {
        Directory.CreateDirectory(folders.Roaming);
        System.IO.File.WriteAllText(File, $"[{{\"name\":\"Party\",\"steps\":[{string.Join(',', Enumerable.Repeat("\"mute\"", 30))}]}},{{\"name\":\"party\",\"steps\":[\"unmute\"]}}]");
        Assert.Equal(RoutineBook.MostSteps, Assert.Single(new RoutineBook(folders, time).All).Steps.Count);
    }
}
