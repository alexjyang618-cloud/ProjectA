using System.Globalization;
using Cue.Core.Claude;
using Cue.Core.Notes;
using Cue.Core.Session;
using Cue.Core.Tests.Session;

namespace Cue.Core.Tests.Notes;

/// <summary>Notes through the whole conductor, with pretend vaults.</summary>
public sealed class NoteFlowTests : IDisposable
{
    private readonly NoteDesk desk = new();
    private readonly Rig rig = new();

    public NoteFlowTests() => rig.Conductor.Notes = new NoteBook(() => rig.Settings, f => rig.Settings = rig.Settings with { NotesFolder = f }, desk.Places, rig.Folders, rig.Time, rig.Time);
    public void Dispose() { rig.Dispose(); desk.Dispose(); }

    private string Day(string vault) => Path.Combine(vault, "2026-12-23.md");
    private string Line => rig.Stage.Now.Line;

    private void Ends(string file, params string[] texts)
    {
        var lines = File.ReadAllLines(file);
        Assert.Equal(texts.Length, lines.Length);
        foreach (var (line, text) in lines.Zip(texts)) { Assert.StartsWith("- ", line); Assert.EndsWith(" " + text, line); }
    }

    [Fact]
    public async Task The_only_vault_is_used_and_named_once()
    {
        var vault = desk.Vault("Brain");
        await rig.Ask("Note: call the bank about the card", 1);
        Assert.Equal("Noted in today's daily note, in your Obsidian vault Brain.", Line);
        Assert.Equal(vault, rig.Settings.NotesFolder);
        await rig.Ask("take a note that the milk is off", 1);
        Assert.Equal("Noted.", Line);
        Ends(Day(vault), "Call the bank about the card", "The milk is off");
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Conductor.Facts.All);
        Assert.Empty(rig.Stage.Questions);
    }

    [Fact]
    public async Task With_two_vaults_the_owner_is_asked_once()
    {
        desk.Vault("Work"); var vault = desk.Vault("Brain");
        rig.Stage.Answer.SetResult("brain");
        await rig.Ask("jot down buy milk", 1);
        Assert.Equal("Which vault are your notes for: Brain or Work?", Assert.Single(rig.Stage.Questions));
        await rig.Ask("jot down buy eggs", 1);
        Assert.Single(rig.Stage.Questions);
        Ends(Day(vault), "Buy milk", "Buy eggs");
    }

    [Fact]
    public async Task Without_an_answer_the_note_is_kept_until_a_folder_is_chosen()
    {
        desk.Vault("Work"); var vault = desk.Vault("Brain");
        rig.Stage.Answer.SetResult("neither of them");
        await rig.Ask("jot down buy milk", 1);
        Assert.Equal("I kept the note. Choose a folder in Settings, Memory, and it goes there.", Line);
        await rig.Ask("jot down buy eggs", 1);
        Assert.Single(rig.Stage.Questions);
        rig.Settings = rig.Settings with { NotesFolder = vault };
        await rig.Conductor.Notes!.PourAsync();
        Ends(Day(vault), "Buy milk", "Buy eggs");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_obsidian_a_folder_in_the_documents_is_offered(bool yes)
    {
        rig.Stage.Yes.SetResult(yes);
        await rig.Ask("note: buy milk", 1);
        var folder = Path.Combine(desk.Places.Documents, "Notes");
        Assert.Equal(yes, Directory.Exists(folder));
        Assert.Equal(yes ? "Noted in today's file in your folder Notes." : "I kept the note. Choose a folder in Settings, Memory, and it goes there.", Line);
        Assert.Equal(yes ? folder : "", rig.Settings.NotesFolder);
        Assert.Equal(yes ? 0 : 1, rig.Conductor.Notes!.Waiting);
    }

    [Fact]
    public async Task Take_a_note_asks_what_it_should_say()
    {
        var vault = desk.Vault("Brain");
        rig.Stage.Answer.SetResult("um, call the bank please.");
        await rig.Ask("take a note", 1);
        Assert.Equal("What should the note say?", Assert.Single(rig.Stage.Questions));
        Ends(Day(vault), "Call the bank");
    }

    [Theory]
    [InlineData("undo that note")]
    [InlineData("delete the last note")]
    [InlineData("undo that")]
    public async Task The_last_note_is_taken_back(string words)
    {
        var vault = desk.Vault("Brain");
        await rig.Ask("note: one", 1);
        await rig.Ask("note: two", 1);
        await rig.Ask(words, 1);
        Assert.Equal("The note is gone.", Line);
        Ends(Day(vault), "One");
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task What_did_I_note_is_read_and_shown_and_claude_does_not_get_the_lines()
    {
        desk.Vault("Brain");
        await rig.Ask("what did I note today?", 1);
        Assert.Equal("You have not noted anything with me today.", Line);
        await rig.Ask("note: one", 1);
        await rig.Ask("note: is it two?", 1);
        await rig.Ask("what did I note today?", 1);
        Assert.Equal("You have 2 notes from today.", Line);
        Assert.Contains("Is it two?", rig.Stage.Now.Card);
        await rig.Until(() => rig.Stage.Said.LastOrDefault() == "You have 2 notes from today. One. Is it two?", "the notes to be read");
        Assert.DoesNotContain("two", rig.Conductor.Recent.All[^1].Outcome);
    }

    [Fact]
    public void The_router_keeps_notes_facts_and_the_rest_apart()
    {
        var recent = new RecentTalk(rig.Time);
        var router = new Router(() => ["Obsidian", "OneNote"], null, recent, rig.Time) { Notes = rig.Conductor.Notes };
        Assert.Equal(InstantAct.Note, router.Match("note: volume forty", null)?.Act);
        Assert.Equal(InstantAct.Note, router.Match("take a note: " + string.Join(' ', Enumerable.Repeat("long", 100)), null)?.Act);
        Assert.Equal(InstantAct.ReadNotes, router.Match("what did I note today", null)?.Act);
        Assert.Null(router.Match("remember that my sister is Anna", null));
        Assert.Null(router.Match("undo that note", null));
        Assert.Null(router.Match("write down that the code is on the door", null));
        Assert.Equal(new Step.Volume(40), router.Match("volume forty", null)?.Steps.Single());
        Assert.Equal(InstantAct.ForgetJobs, router.Match("forget what you did", null)?.Act);
        // The commands about scenes, timers and typing do not change.
        Assert.IsType<Step.Key>(router.Match("undo that", Screens.Editor())?.Steps.Single());

        rig.Settings = rig.Settings with { NotesFolder = "off" };
        foreach (var words in new[] { "note: buy milk", "take a note", "what did I note today", "undo that note" }) Assert.Null(router.Match(words, null));
        Assert.Null(new Router(() => [], null, recent, rig.Time).Match("note: buy milk", null));
    }

    [Fact]
    public void What_claude_gets_of_it_goes_to_the_same_model_as_before() =>
        Assert.Equal(Tier.Quick, TierPolicy.Judge("take a note of the address on the screen", ScreenState.None));

    [Fact]
    public async Task A_note_beside_a_running_request_does_not_stop_it()
    {
        var vault = desk.Vault("Brain");
        var hold = new TaskCompletionSource();
        rig.Brain.Then(hold.Task, new Step.Done());
        rig.Speak("sort out these files for me");
        await rig.Until(() => rig.Prompt.Turns.Count > 0, "Claude to start");
        rig.Speak("note: buy milk");
        await rig.Until(() => rig.Stage.Toasts.Any(t => t.Text.StartsWith("Noted")), "the note", 1);
        Assert.True(rig.Conductor.Busy);
        Ends(Day(vault), "Buy milk");
        hold.SetResult();
        await rig.Until(() => !rig.Conductor.Busy, "the first request to end");
    }
}
