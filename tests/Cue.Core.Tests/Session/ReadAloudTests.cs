using System.Collections.Concurrent;
using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Session;

internal sealed partial class FakeStage : IReadsAloud
{
    public sealed record Aloud(IReadOnlyList<ReadPiece> Pieces, int From, double Speed, Action<int> Began, Action<ReadEnd> Ended);
    public readonly ConcurrentQueue<Aloud> Readings = new();
    void IReadsAloud.Read(IReadOnlyList<ReadPiece> pieces, int from, double speed, Action<int> began, Action<ReadEnd> ended) => Readings.Enqueue(new(pieces, from, speed, began, ended));
}

/// <summary>A text that is read aloud, beside everything else that Cue does.</summary>
public class ReadAloudTests
{
    private const string Text = "Alpha one is the first sentence here. Alpha two is the second sentence here.\nBeta one is the first sentence here. Beta two is the second sentence here.\nGamma one is the only sentence here.";

    private static Rig New(Action<Rig>? before = null) => new(r => { r.Pc.Screen = Page(); before?.Invoke(r); });
    private static ScreenState Page(string text = Text) => Screens.Editor() with { Text = text, OwnText = text.Length };
    private static bool Shown(Rig rig, string line = Conductor.ReadingLine) => rig.Stage.Now is { Mode: Mode.Acting, Doing: Doing.ReadingAloud, Yours: true } now && now.Line == line;
    private static async Task Say(Rig rig, string words) { rig.Speak(words); await Rig.Calm(); await rig.Conductor.SettledAsync(); }
    private static async Task Pass(Rig rig, double seconds) { rig.Time.Advance(TimeSpan.FromSeconds(seconds)); await rig.Conductor.SettledAsync(); await Rig.Calm(); }

    /// <summary>The voice has begun, and this piece can be heard.</summary>
    private static async Task<Rig> Reading(int piece = 0, Action<Rig>? before = null)
    {
        var rig = New(before);
        await rig.Ask("read this to me");
        await rig.Until(() => rig.Stage.Readings.Count == 1 && Shown(rig), "the voice");
        rig.Stage.Sound(true);
        rig.Stage.Readings.Last().Began(piece);
        await rig.Conductor.SettledAsync();
        return rig;
    }

    private static async Task Again(Rig rig, int count, int from)
    {
        await rig.Until(() => rig.Stage.Readings.Count == count && Shown(rig), $"reading number {count}", 20);
        Assert.Equal(from, rig.Stage.Readings.Last().From);
    }

    [Fact]
    public async Task It_reads_without_claude_and_says_nothing_else()
    {
        using var rig = await Reading(1);
        var voice = rig.Stage.Readings.Single();
        Assert.Equal((0, 1.0), (voice.From, voice.Speed));
        Assert.StartsWith("Alpha one", voice.Pieces[0].Text);
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Stage.Said);
        Assert.False(rig.Conductor.Busy);
        Assert.InRange(rig.Stage.Now.Progress!.Value, 0.1, 0.4);
        Assert.Equal("read it aloud to the owner", rig.Conductor.Recent.All.Single().Outcome);
        voice.Ended(ReadEnd.Done);
        await rig.Conductor.SettledAsync();
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task Never_speak_is_about_answers()
    {
        using var rig = await Reading(before: r => r.Settings = new Settings { Speak = "never" });
        Assert.True(Shown(rig));
    }

    [Fact]
    public async Task The_selection_comes_first()
    {
        using var rig = New(r => r.Pc.Screen = Page() with { Selection = "Only this sentence, please." });
        await rig.Ask("read this to me");
        await rig.Until(() => rig.Stage.Readings.Count == 1);
        Assert.Equal("Only this sentence, please.", Assert.Single(rig.Stage.Readings.Last().Pieces).Text);
        await rig.Ask("read this page to me");
        await rig.Until(() => rig.Stage.Readings.Count == 2);
        Assert.StartsWith("Alpha one", rig.Stage.Readings.Last().Pieces[0].Text);
    }

    [Theory]
    [InlineData("read the selection", Runner.NothingSelected)]
    [InlineData("read this page to me", Runner.NoText)]
    public async Task Nothing_to_read_is_said(string words, string line)
    {
        using var rig = New(r => r.Pc.Screen = Page("...") with { OwnText = 0 });
        await rig.Ask(words, 50);
        await rig.Until(() => rig.Stage.Said.Contains(line));
        Assert.Equal((Mode.Answer, line), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        Assert.Empty(rig.Stage.Readings);
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task What_keeps_passwords_is_not_read()
    {
        using var rig = New(r => { r.Safety.Real = new Cue.Core.Language.Safety(); r.Pc.Screen = Page() with { App = "KeePass", Exe = "keepass.exe", Title = "Passwords" }; });
        await rig.Ask("read this to me");
        await rig.Until(() => rig.Stage.Said.Contains(Runner.SecretApp));
        Assert.Empty(rig.Stage.Readings);
    }

    [Fact]
    public async Task A_paragraph_that_is_not_selected_is_for_claude()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Say("Alpha."));
        await rig.Ask("read this paragraph to me");
        Assert.Single(rig.Prompt.Turns);
        Assert.Empty(rig.Stage.Readings);
    }

    [Fact]
    public async Task A_long_answer_of_cues_can_be_heard()
    {
        using var rig = New();
        var card = "# Trains\n" + string.Join('\n', Enumerable.Range(1, 12).Select(i => $"- Train {i} goes to Lisbon."));
        rig.Brain.Then(new Step.Card(card));
        await rig.Ask("which trains go to lisbon", stepMs: 0);
        rig.Speak("read it to me");
        await rig.Until(() => rig.Stage.Readings.Count == 1);
        Assert.StartsWith("Trains", rig.Stage.Readings.Last().Pieces[0].Text);
    }

    [Fact]
    public async Task After_a_short_answer_claude_knows_what_it_is()
    {
        using var rig = New();
        rig.Brain.Then(new Step.Say("Yes, one from Dana.")).Then(new Step.Say("She says hello."));
        await rig.Ask("is there a mail from dana");
        await rig.Ask("read it to me");
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Empty(rig.Stage.Readings);
    }

    [Fact]
    public async Task From_the_top_scrolls_there_first()
    {
        using var rig = New(r => r.Pc.Screen = Page() with { MoreAbove = true });
        rig.Pc.OnStep = (s, _) => { rig.Pc.Screen = Page("The very beginning of it is here."); return StepResult.Did("scrolled"); };
        await rig.Ask("read this page from the top");
        await rig.Until(() => rig.Stage.Readings.Count == 1);
        Assert.Equal(new Step.Scroll(-1, true), Assert.Single(rig.Pc.Steps));
        Assert.StartsWith("The very beginning", rig.Stage.Readings.Last().Pieces[0].Text);
    }

    // ---- the talk key ----

    [Fact]
    public async Task It_waits_while_the_owner_talks_and_goes_on_after_nothing()
    {
        using var rig = await Reading(1);
        var hushed = rig.Stage.Hushed;
        rig.Ears.Words = "";
        rig.Keys.Down();
        await rig.Until(() => rig.Stage.Hushed > hushed, "silence");
        rig.Stage.Sound(false);
        await Pass(rig, 5);
        Assert.Equal((1, Mode.Listening), (rig.Stage.Readings.Count, rig.Stage.Now.Mode));
        rig.Keys.Up();
        await Again(rig, 2, 1);
        // What the voice still says of its first turn changes nothing.
        rig.Stage.Readings.First().Ended(ReadEnd.Cut);
        rig.Stage.Readings.First().Began(3);
        await rig.Conductor.SettledAsync();
        Assert.True(Shown(rig));
        Assert.Equal(2, rig.Stage.Readings.Count);
    }

    [Fact]
    public async Task A_shortcut_with_the_talk_key_brings_it_back()
    {
        using var rig = await Reading(1);
        rig.Keys.Down();
        rig.Keys.Abort();
        await Again(rig, 2, 1);
    }

    [Theory]
    [InlineData("skip", 2, 1.0)] [InlineData("go back", 0, 1.0)] [InlineData("again", 0, 1.0)] [InlineData("Faster!", 1, 1.2)] [InlineData("next sentence", 2, 1.0)] [InlineData("okay", 1, 1.0)] [InlineData("never mind", 1, 1.0)]
    public async Task It_is_steered_without_a_request(string words, int from, double speed)
    {
        using var rig = await Reading(1);
        await Say(rig, words);
        await Again(rig, 2, from);
        Assert.Equal(speed, rig.Stage.Readings.Last().Speed, 3);
        Assert.Single(rig.Conductor.Recent.All);
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Pc.Steps);
    }

    [Theory]
    [InlineData("stop")] [InlineData("that's enough")]
    public async Task Stop_ends_it(string words)
    {
        using var rig = await Reading(1);
        await Say(rig, words);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        await Pass(rig, 30);
        await Say(rig, "volume 30");
        await Pass(rig, 30);
        Assert.Single(rig.Stage.Readings);
    }

    [Fact]
    public async Task Esc_ends_it()
    {
        using var rig = await Reading(1);
        rig.Keys.Esc();
        await Pass(rig, 30);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        Assert.Single(rig.Stage.Readings);
    }

    [Fact]
    public async Task Paused_until_the_owner_says_go_on_even_out_of_sight()
    {
        using var rig = await Reading(1);
        await Say(rig, "pause");
        Assert.True(Shown(rig, Conductor.PausedLine));
        Assert.Empty(rig.Pc.Steps);                                      // it was not about the music
        await Pass(rig, 61);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
        rig.Keys.Esc();                                                  // pressed for something else
        await rig.Ask("pause");
        Assert.IsType<Step.Media>(Assert.Single(rig.Pc.Steps));          // now it is
        await Pass(rig, 20);
        Assert.Single(rig.Stage.Readings);
        await Say(rig, "go on");
        await Again(rig, 2, 1);
    }

    [Fact]
    public async Task A_pause_is_not_kept_for_ever()
    {
        using var rig = await Reading(1);
        await Say(rig, "wait");
        await Pass(rig, 61);
        await Pass(rig, 600);
        rig.Brain.Then(new Step.Say("With what?"));
        await rig.Ask("go on");
        Assert.Single(rig.Stage.Readings);
        Assert.Single(rig.Prompt.Turns);
    }

    // ---- others who talk ----

    [Fact]
    public async Task After_a_plain_command_it_goes_on()
    {
        using var rig = await Reading(1);
        await rig.Ask("volume 30");
        Assert.Single(rig.Pc.Steps);
        await Again(rig, 2, 1);
    }

    [Fact]
    public async Task After_an_answer_it_goes_on_once_that_is_said_and_gone()
    {
        using var rig = await Reading(1);
        rig.Brain.Then(new Step.Say("It is a kind of cheese."));
        await rig.Ask("what is a manchego", stepMs: 0);
        await rig.Until(() => rig.Stage.Said.Count == 1, stepMs: 0);
        rig.Stage.Sound(false); rig.Stage.Sound(true);
        await Pass(rig, 20);                                             // the answer has left the stage, and is still being said
        Assert.Single(rig.Stage.Readings);
        rig.Stage.Sound(false);
        await Again(rig, 2, 1);
    }

    [Fact]
    public async Task A_voice_that_is_never_heard_does_not_hold_it_for_ever()
    {
        using var rig = await Reading(1);
        rig.Brain.Then(new Step.Say("It is a kind of cheese."));
        await rig.Ask("what is a manchego", stepMs: 0);
        await Pass(rig, 20);
        await Pass(rig, 10);
        await Again(rig, 2, 1);
    }

    [Fact]
    public async Task Closing_an_answer_goes_back_to_the_text_and_closing_the_text_ends_it()
    {
        using var rig = await Reading(1);
        rig.Brain.Then(new Step.Card("| a | b |"));
        await rig.Ask("compare them", stepMs: 0);
        rig.Conductor.PutAway();
        await Again(rig, 2, 1);
        rig.Conductor.PutAway();
        await Pass(rig, 30);
        Assert.Equal((2, Mode.Hidden), (rig.Stage.Readings.Count, rig.Stage.Now.Mode));
    }

    [Fact]
    public async Task Stop_during_a_question_in_between_ends_both()
    {
        using var rig = await Reading(1);
        rig.Pc.Hold = new();
        rig.Brain.Then(new Step.Click(1));
        rig.Speak("save it for me in here");
        await rig.Until(() => rig.Pc.Started.Count == 1);
        await Say(rig, "stop");
        await Pass(rig, 30);
        Assert.Single(rig.Stage.Readings);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task After_a_long_job_it_waits_to_be_asked()
    {
        using var rig = await Reading(1);
        rig.Brain.Then(new Step.Ask("Under which name?")).Then(new Step.Say("Saved."));
        rig.Speak("save it for me in here");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Time.Advance(TimeSpan.FromMinutes(4));
        rig.Stage.Answer.SetResult("Notes");
        await rig.Until(() => !rig.Conductor.Busy);
        await rig.Until(() => Shown(rig, Conductor.PausedLine), "the pause", 50);
        Assert.Single(rig.Stage.Readings);
    }

    [Fact]
    public async Task A_timer_rings_and_the_text_goes_on()
    {
        using var rig = await Reading(1);
        await rig.Ask("set a timer for one minute");
        await Pass(rig, 5);
        rig.Stage.Sound(true); rig.Stage.Sound(false);
        await Again(rig, 2, 1);
        var said = rig.Stage.Said.Count;
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        await rig.Until(() => rig.Stage.Said.Count == said + 1, "the timer");
        await Rig.Calm();
        Assert.Equal(2, rig.Stage.Readings.Count);
        rig.Stage.Sound(true); rig.Stage.Sound(false);
        await Again(rig, 3, 1);
    }

    [Fact]
    public async Task The_microphone_after_an_answer_comes_before_the_text()
    {
        using var rig = await Reading(1, r => r.Settings = new Settings { OpenMic = true });
        rig.Brain.Then(new Step.Say("It is a kind of cheese, and a good one, from the middle of Spain."));
        await rig.Ask("what is a manchego", stepMs: 0);
        rig.Stage.Silent();
        await rig.Until(() => rig.Ears.Calls.Contains("open"), "the microphone", 20);
        await Rig.Calm();
        Assert.Single(rig.Stage.Readings);
        rig.Ears.Finish("");
        await Again(rig, 2, 1);
        await Pass(rig, 20);
        Assert.Single(rig.Ears.Calls, c => c == "open");
    }

    // ---- the voice ----

    [Fact]
    public async Task No_sound_says_what_to_do()
    {
        using var rig = await Reading();
        rig.Stage.Readings.Last().Ended(ReadEnd.Failed);
        await rig.Conductor.SettledAsync();
        Assert.Equal((Mode.Error, Runner.NoVoice), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        await Pass(rig, 60);
        Assert.Equal(Mode.Hidden, rig.Stage.Now.Mode);
    }

    [Fact]
    public async Task Pulled_out_headphones_pause_it()
    {
        using var rig = await Reading(2);
        rig.Stage.Readings.Last().Ended(ReadEnd.Lost);
        await rig.Conductor.SettledAsync();
        Assert.True(Shown(rig, Conductor.PausedLine));
        await Say(rig, "continue");
        await Again(rig, 2, 2);
    }

    [Fact]
    public async Task A_sample_from_the_settings_interrupts_it()
    {
        using var rig = await Reading(2);
        rig.Stage.Readings.Last().Ended(ReadEnd.Cut);
        await rig.Conductor.SettledAsync();
        Assert.Single(rig.Stage.Readings);
        rig.Stage.Sound(false);
        await Again(rig, 2, 2);
    }

    [Fact]
    public async Task The_end_of_a_text_that_was_cut_is_shown_too()
    {
        using var rig = await Reading(before: r => r.Pc.Screen = Page() with { Selection = "This much.\n[The selection goes on.]" });
        rig.Stage.Readings.Last().Ended(ReadEnd.Done);
        await rig.Conductor.SettledAsync();
        Assert.Equal((Mode.Answer, MainText.SelectionGoesOn), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
    }

    [Fact]
    public async Task Another_text_takes_its_place()
    {
        using var rig = await Reading(2);
        rig.Pc.Screen = Page("Something else is in front now.");
        await rig.Ask("read this to me");
        await rig.Until(() => rig.Stage.Readings.Count == 2);
        Assert.StartsWith("Something else", rig.Stage.Readings.Last().Pieces[0].Text);
        Assert.Equal(0, rig.Stage.Readings.Last().From);
    }
}
