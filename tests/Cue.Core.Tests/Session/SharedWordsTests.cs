using Cue.Core.Notes;
using Cue.Core.Session;
using Cue.Core.Tests.Notes;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Session;

/// <summary>Short words that several parts of Cue would take: "stop", "go on", "undo that". What happened last is what they mean.</summary>
public sealed class SharedWordsTests : IDisposable
{
    private const string Text = "Alpha one is the first sentence here. Alpha two is the second sentence here.\nBeta one is the first sentence here. Beta two is the second sentence here.\nGamma one is the only sentence here.";
    private readonly NoteDesk desk = new();
    private readonly Rig rig = new(r => r.Pc.Screen = Screens.Editor() with { Text = Text, OwnText = Text.Length });

    public SharedWordsTests()
    {
        rig.Settings = rig.Settings with { Speak = "never" };
        rig.Conductor.Notes = new NoteBook(() => rig.Settings, f => rig.Settings = rig.Settings with { NotesFolder = f }, desk.Places, rig.Folders, rig.Time, rig.Time);
        desk.Vault("Brain");
    }

    public void Dispose() { rig.Dispose(); desk.Dispose(); }

    private string Line => rig.Stage.Now.Line;
    private bool Paused => rig.Conductor.Timers.All.Single().Paused;
    private async Task Say(string words) { rig.Speak(words); await Rig.Calm(); await rig.Conductor.SettledAsync(); }
    private async Task Pass(double seconds)
    {
        for (var s = 0.0; s < seconds; s += 5) { rig.Time.Advance(TimeSpan.FromSeconds(Math.Min(5, seconds - s))); await rig.Conductor.SettledAsync(); }
        await Rig.Calm();
    }

    private async Task Reading()
    {
        await rig.Ask("read this page to me", 1);
        await rig.Until(() => rig.Stage.Readings.Count == 1 && rig.Stage.Now.Line == Conductor.ReadingLine, "the voice", 1);
        rig.Stage.Readings.Last().Began(1);
        await rig.Conductor.SettledAsync();
    }

    private async Task Rings()
    {
        rig.Conductor.Timers.Add(default, "Pasta", false, TimeSpan.FromSeconds(1), after: TimeSpan.FromSeconds(1));
        rig.Time.Advance(TimeSpan.FromSeconds(1.1));
        await rig.Until(() => rig.Stage.Ring is not null, stepMs: 0);
    }

    /// <summary>It rang, nobody came, and now it only stands there.</summary>
    private async Task RangLongAgo() { await Rings(); await Pass(700); Assert.False(rig.Conductor.Timers.Rings.Loud); Assert.NotNull(rig.Stage.Ring); }

    // ---- stop ----

    [Theory]
    [InlineData("stop", true)] [InlineData("stop", false)] [InlineData("cancel that", false)] [InlineData("wait", false)] [InlineData("no, don't", false)]
    public async Task A_shutdown_that_counts_down_hears_it_first(string words, bool rings)
    {
        await rig.Ask("set a timer for ten minutes");
        if (rings) await Rings();
        rig.Pc.Counting = true;
        await Say(words);
        Assert.False(rig.Pc.Counting);
        Assert.Equal("Called off.", Line);
        Assert.Contains(rig.Conductor.Timers.All, t => t.Length == TimeSpan.FromMinutes(10));
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task Stop_ends_a_reading_beside_a_timer_that_fell_silent()
    {
        await RangLongAgo();
        await Reading();
        await Say("stop");
        await Pass(20);
        Assert.Null(rig.Stage.Ring);
        Assert.Single(rig.Stage.Readings);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task Stop_to_a_ringing_timer_lets_the_text_go_on()
    {
        await Reading();
        await Rings();
        await Say("stop");
        Assert.Null(rig.Stage.Ring);
        await rig.Until(() => rig.Stage.Readings.Count == 2, "the text", 20);
        await Say("stop");
        await Pass(20);
        Assert.Equal(2, rig.Stage.Readings.Count);
    }

    [Fact]
    public async Task What_is_said_long_after_it_rang_is_not_for_the_timer()
    {
        await RangLongAgo();
        await rig.Ask("volume 20");
        rig.Brain.Then(new Step.Say("It is off."));
        await rig.Ask("turn it off");
        Assert.Single(rig.Prompt.Turns);
        Assert.NotNull(rig.Stage.Ring);
        await Say("thanks");
        Assert.Null(rig.Stage.Ring);
    }

    [Fact]
    public async Task Stop_ends_a_routine_between_two_steps_also_while_a_timer_rings()
    {
        rig.Settings = rig.Settings with { Speak = "always" };
        Assert.Null(rig.Conductor.Routines.Save("Focus time", ["what time is it", "volume 20"]));
        rig.Speak("focus time");
        await rig.Until(() => rig.Conductor.Recent.All.Count == 1, stepMs: 0);
        await rig.Conductor.SettledAsync();
        await Rings();
        await Say("stop");
        await Pass(30);
        Assert.Null(rig.Stage.Ring);
        Assert.False(rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task Stop_between_two_steps_ends_what_a_step_reads_aloud()
    {
        rig.Settings = rig.Settings with { Speak = "always" };
        Assert.Null(rig.Conductor.Routines.Save("Morning paper", ["read this page to me", "what time is it", "volume 20"]));
        rig.Speak("morning paper");
        await rig.Until(() => rig.Conductor.Recent.All.Count == 2, stepMs: 1);
        await Say("stop");
        await Pass(30);
        Assert.False(rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Stage.Readings);
    }

    [Fact]
    public async Task A_dictation_between_two_steps_does_not_leave_the_routine_hanging()
    {
        rig.Settings = rig.Settings with { Speak = "always" };
        Assert.Null(rig.Conductor.Routines.Save("Focus time", ["what time is it", "volume 20"]));
        rig.Speak("focus time");
        await rig.Until(() => rig.Conductor.Recent.All.Count == 1, stepMs: 0);
        await rig.Conductor.SettledAsync();
        rig.Keys.DownToDictate();
        await Pass(30);
        rig.Ears.Words = "hello there"; rig.Keys.UpFromDictate();
        await rig.Until(() => !rig.Conductor.Listening, stepMs: 0);
        await rig.Until(() => rig.Pc.Steps.Contains(new Step.Volume(20)), "the second step", 50);
    }

    // ---- okay and yes ----

    [Fact]
    public async Task An_okay_that_began_while_it_rang_is_never_a_yes()
    {
        rig.Brain.Then(new Step.Click(1, "Send"), new Step.Done());
        rig.Safety.Rule = (step, _, _) => step is Step.Click ? new Verdict(Ruling.Ask, "Send the mail?") : Verdict.Allow;
        rig.Speak("send the mail to all of them");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        await Rings();
        rig.Ears.Words = "okay";
        rig.Keys.Down();
        await rig.Conductor.SettledAsync();
        rig.Conductor.AnswerRing(snooze: false);              // the button was faster than the word
        await rig.Conductor.SettledAsync();
        rig.Keys.Up();
        await Rig.Calm(); await rig.Conductor.SettledAsync();
        Assert.Equal(Mode.Asking, rig.Stage.Now.Mode);
        Assert.Empty(rig.Pc.Steps);
        await Rings();
        await Say("yes");                                     // and a yes is no answer to a timer
        await rig.Until(() => rig.Pc.Steps.Count == 1, "the click");
        Assert.NotNull(rig.Stage.Ring);
    }

    // ---- go on, again, restart ----

    [Theory]
    [InlineData("resume")] [InlineData("go on")] [InlineData("continue")] [InlineData("unpause")] [InlineData("start it again")]
    public async Task A_timer_that_was_just_paused_goes_on(string words)
    {
        await Reading();
        await Say("pause");
        await rig.Ask("set a timer for ten minutes");
        await rig.Ask("pause it");
        Assert.True(Paused);
        await rig.Ask(words);
        Assert.False(Paused);
        Assert.Single(rig.Stage.Readings);
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task The_text_that_was_paused_after_the_timer_goes_on_first()
    {
        await rig.Ask("set a timer for ten minutes");
        await rig.Ask("pause the timer");
        await Reading();
        await Say("pause");
        await Say("go on");
        await rig.Until(() => rig.Stage.Readings.Count == 2, "the text", 5);
        Assert.True(Paused);
    }

    [Fact]
    public async Task A_job_that_stopped_after_the_text_began_goes_on_first()
    {
        await Reading();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak("put all of these names into the form");
        await rig.Until(() => rig.Pc.Steps.Count == 1);
        rig.Keys.Touch();
        await rig.Until(() => !rig.Conductor.Busy);
        var turns = rig.Prompt.Turns.Count;
        rig.Brain.Then(new Step.Done());
        rig.Speak("keep going");
        await rig.Until(() => rig.Prompt.Turns.Count > turns, "the job");
    }

    [Fact]
    public async Task A_noise_in_the_open_microphone_is_no_request_while_it_rings()
    {
        rig.Settings = rig.Settings with { OpenMic = true };
        rig.Brain.Then(new Step.Say("Sunny."));
        await rig.Ask("how is the weather", 1);
        await Pass(1);
        await rig.Until(() => rig.Ears.Calls.Contains("open"), stepMs: 5);
        rig.Ears.Voice();
        await rig.Conductor.SettledAsync();
        await Rings();
        rig.Ears.Finish("Yeah.");
        await Rig.Calm(); await rig.Conductor.SettledAsync();
        Assert.False(rig.Conductor.Busy);
        Assert.Single(rig.Prompt.Turns);
        Assert.NotNull(rig.Stage.Ring);
    }

    [Theory]
    [InlineData("again")] [InlineData("keep going")]
    public async Task After_scrolling_it_is_the_page(string words)
    {
        await Reading();
        await rig.Ask("scroll down", 1);
        await rig.Ask(words, 1);
        Assert.Equal(2, rig.Pc.Steps.OfType<Step.Scroll>().Count());
    }

    [Theory]
    [InlineData("play")] [InlineData("resume")]
    public async Task Music_that_was_paused_last_plays_again(string words)
    {
        await Reading();
        await Say("pause");
        await Pass(61);
        await rig.Ask("pause");
        await rig.Ask(words);
        Assert.Equal([new Step.Media(MediaKey.Pause), new Step.Media(MediaKey.Play)], rig.Pc.Steps);
        Assert.Single(rig.Stage.Readings);
    }

    [Fact]
    public async Task Restart_is_the_text_while_it_is_read_the_timer_when_it_is_named_and_else_the_pc()
    {
        await rig.Ask("set a timer for ten minutes");
        await rig.Ask("restart it");
        Assert.StartsWith("The timer starts again", Line);
        await Reading();
        await Say("restart");
        await rig.Until(() => rig.Stage.Readings.Count == 2, "the text", 5);
        Assert.Equal(0, rig.Stage.Readings.Last().From);
        Assert.Empty(rig.Pc.Steps);
    }

    // ---- undo ----

    [Fact]
    public async Task Cancel_that_right_after_a_note_takes_the_note_back()
    {
        await rig.Ask("note: call the bank", 1);
        await rig.Ask("note: buy milk", 1);
        rig.Speak("cancel that");
        await rig.Until(() => Line == "The note is gone.");
        await Say("never mind");
        await rig.Ask("what did I note today", 1);
        Assert.Equal("You have one note from today.", Line);
        await Say("cancel that");                             // now it only puts the answer away
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task Undo_goes_back_one_thing_at_a_time()
    {
        await rig.Ask("note: buy milk", 1);
        await rig.Ask("set a timer for ten minutes", 1);
        rig.Speak("undo that");
        await rig.Until(() => Line == "The timer is off.");
        Assert.Empty(rig.Conductor.Timers.All);
    }

    [Fact]
    public async Task While_a_request_runs_short_words_are_about_that_request()
    {
        await rig.Ask("set a timer for ten minutes");
        rig.Brain.Then(new TaskCompletionSource().Task, new Step.Done());
        rig.Speak("order twelve chairs for the office");
        await rig.Until(() => rig.Prompt.Turns.Count == 1);
        rig.Brain.Then(new Step.Done());
        rig.Speak("make it fifteen");
        await rig.Until(() => rig.Prompt.Turns.Count == 2, "both to go to Claude");
        Assert.Contains("make it fifteen", rig.Prompt.Turns.Last().Request, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(TimeSpan.FromMinutes(10), rig.Conductor.Timers.All.Single().Length);
    }

    [Fact]
    public async Task A_timer_that_is_named_is_changed_beside_a_request()
    {
        await rig.Ask("set a timer for ten minutes");
        rig.Brain.Then(new TaskCompletionSource().Task, new Step.Done());
        rig.Speak("order twelve chairs for the office");
        await rig.Until(() => rig.Prompt.Turns.Count == 1);
        rig.Speak("add five minutes to the timer");
        await rig.Until(() => rig.Conductor.Timers.All.Single().Length == TimeSpan.FromMinutes(15));
        rig.Speak("make it twenty");
        await rig.Until(() => rig.Conductor.Timers.All.Single().Length == TimeSpan.FromMinutes(20));
        Assert.True(rig.Conductor.Busy);
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task After_a_request_a_timer_set_beside_it_is_not_what_undo_means()
    {
        var gate = new TaskCompletionSource();
        rig.Brain.Then(gate.Task, new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("order twelve chairs for the office");
        await rig.Until(() => rig.Prompt.Turns.Count == 1);
        rig.Speak("set a timer for ten minutes");
        await rig.Until(() => rig.Stage.Toasts.Count > 0);
        gate.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Brain.Then(new Step.Say("I took it back."));
        await rig.Ask("undo that");
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Single(rig.Conductor.Timers.All);
    }

    [Fact]
    public async Task The_ten_minute_timer_is_an_answer_and_no_new_timer()
    {
        await rig.Ask("set a timer for ten minutes");
        await rig.Ask("set a timer for twenty minutes");
        await rig.Ask("cancel the timer");
        Assert.StartsWith("There are 2", Line);
        await rig.Ask("the ten minute timer");
        Assert.Equal(TimeSpan.FromMinutes(20), rig.Conductor.Timers.All.Single().Length);
    }

    // ---- the same sentences through the whole router, with every part there ----

    /// <summary>Which part takes a sentence when nothing happened before. "-": nobody, so it is for Claude.</summary>
    [Theory]
    [InlineData("undo that", "Key")] [InlineData("undo that note", "-")] [InlineData("put it back", "-")] [InlineData("scratch that", "-")]
    [InlineData("pause", "Media")] [InlineData("pause it", "Media")] [InlineData("resume", "Media")] [InlineData("pause the timer", "Timers")] [InlineData("continue", "-")] [InlineData("go on", "-")]
    [InlineData("again", "-")] [InlineData("skip", "-")] [InlineData("skip this song", "Media")] [InlineData("restart it", "-")] [InlineData("start over", "-")] [InlineData("snooze", "Timers")]
    [InlineData("restart", "System")] [InlineData("restart the computer", "System")] [InlineData("restart the timer", "Timers")] [InlineData("restart Spotify", "-")]
    [InlineData("read my mail", "-")] [InlineData("read my notes", "-")] [InlineData("read this to me", "ReadAloud")] [InlineData("read me today's notes", "ReadNotes")] [InlineData("what did I note today", "ReadNotes")]
    [InlineData("read the note from Mia", "-")] [InlineData("read this note", "ReadAloud")]
    [InlineData("note: remind me to call mom at five", "Note")] [InlineData("note that the timer is broken", "Note")] [InlineData("note to self cancel the gym", "Note")] [InlineData("remind me to take a note at 5 pm", "Remind")]
    [InlineData("remember that my sister is Anna", "-")] [InlineData("remind me to call mom at 5 pm", "Remind")] [InlineData("remember this", "-")]
    [InlineData("when I say focus time, volume 20 and mute", "Routine")] [InlineData("which routines do I have", "Routine")]
    [InlineData("open Spotify", "Open")] [InlineData("open my thesis scene", "Scene")] [InlineData("open notes", "-")] [InlineData("open my browser", "Open")] [InlineData("open bluetooth settings", "Open")] [InlineData("open Cue settings", "System")]
    [InlineData("switch to dark mode", "System")] [InlineData("switch to my headphones", "System")] [InlineData("switch to Spotify", "Focus")]
    [InlineData("turn on night light", "System")] [InlineData("turn on the lamp", "-")] [InlineData("turn on the lights", "-")] [InlineData("turn it off", "-")] [InlineData("turn off the timer", "CancelTimers")] [InlineData("turn off the computer", "System")]
    [InlineData("cancel the shutdown", "System")] [InlineData("cancel the timer", "CancelTimers")] [InlineData("cancel the meeting", "-")] [InlineData("cancel that note", "-")] [InlineData("stop the music", "Media")]
    [InlineData("add five minutes", "-")] [InlineData("add milk to my notes", "Note")] [InlineData("make it fifteen", "-")] [InlineData("that one", "-")] [InlineData("what is this", "-")] [InlineData("delete this", "-")]
    public void One_part_takes_it(string words, string who)
    {
        using var folder = new Folder();
        using var timers = new Timers(folder.Data, rig.Time, rig.Time);
        var recent = new RecentTalk(rig.Time);
        var router = new Router(() => ["Spotify", "Word"], rig.Scenes, recent, rig.Time, new NameBook(folder.Data, rig.Time)) { Timers = timers, Old = new OldText(rig.Time), Notes = rig.Conductor.Notes, Routines = new RoutineBook(folder.Data, rig.Time) };
        var found = router.Match(words, Screens.Editor());
        Assert.Equal(who, found is null ? "-" : found.Act != InstantAct.None ? found.Act.ToString() : found.Steps[0].GetType().Name);
    }

    private sealed class Folder : IDisposable
    {
        public DataFolders Data { get; } = new(Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N")), "");
        public void Dispose() { try { Directory.Delete(Data.Roaming, true); } catch (IOException) { } }
    }
}
