using System.Collections.Concurrent;
using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>"Show numbers", "twelve": how they come up, what a number does, and every way they go.</summary>
public class NumbersTests
{
    private sealed class FakeNumbers : INumbers
    {
        public volatile IReadOnlyList<NumberMark>? Up;
        public readonly ConcurrentQueue<IReadOnlyList<NumberMark>> Shown = new();
        public int Hidden;
        public IReadOnlyList<Display> Displays { get; } = [new(new(0, 0, 1920, 1200), 1)];
        public volatile IReadOnlyList<Box> Above = [];
        public IReadOnlyList<Box> Over(ScreenState seen) => Above;
        public void Show(IReadOnlyList<NumberMark> marks, ScreenState seen) { Up = marks; Shown.Enqueue(marks); }
        public void Hide() { Up = null; Interlocked.Increment(ref Hidden); }
        public event Action? Lost;
        public void Lose() { Up = null; Lost?.Invoke(); }
    }

    private static (Rig, FakeNumbers) With(bool real = false) { var (rig, up) = (new Rig(real), new FakeNumbers()); rig.Conductor.Numbers = up; return (rig, up); }

    private static async Task Show(Rig rig, FakeNumbers up)
    {
        rig.Speak("show numbers");
        await rig.Until(() => up.Up is not null && !rig.Conductor.Busy && rig.Stage.Now.Line == Conductor.NumbersLine, "the numbers");
    }

    private static ScreenState Page(params string[] labels) => Screens.Of("Notepad", "notepad.exe", 100, "notes.txt", [.. labels.Select(l => ("button", l))]);
    /// <summary>Far less than a second goes by, so nothing is read again meanwhile.</summary>
    private static Task Soon(Rig rig, Func<bool> done, string what) => rig.Until(done, what, stepMs: 0.2);

    /// <summary>Seconds go by.</summary>
    private static Task Later(Rig rig, Func<bool> done, string what) => rig.Until(done, what, stepMs: 60);

    [Fact]
    public async Task They_come_up_without_claude()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        Assert.Equal([1, 2, 3, 4, 5], up.Up!.Select(m => m.N));
        Assert.Equal(["Save", "Name", "Cancel", "Search", "Send"], up.Up!.Select(m => m.Control.Label));
        Assert.Empty(rig.Brain.Begun);
        Assert.Empty(rig.Pc.Steps);
        // The look that the stage has for showing the way already.
        Assert.Equal((Mode.Acting, Doing.Showing, true), (rig.Stage.Now.Mode, rig.Stage.Now.Doing, rig.Stage.Now.Yours));
        Assert.True(rig.Keys.GuidingNow);
        // Nothing for Claude to hear of later.
        Assert.Empty(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task What_another_window_hides_gets_none()
    {
        var (rig, up) = With();
        using var _ = rig;
        up.Above = [rig.Pc.Screen.Controls.First(c => c.Label == "Cancel").Box];
        await Show(rig, up);
        Assert.DoesNotContain("Cancel", up.Up!.Select(m => m.Control.Label));
        Assert.Equal([1, 2, 3, 4], up.Up!.Select(m => m.N));
    }

    [Theory]
    [InlineData("three", ClickKind.Single)]
    [InlineData("3", ClickKind.Single)]
    [InlineData("click number three please", ClickKind.Single)]
    [InlineData("double click 3", ClickKind.Double)]
    [InlineData("right click 3", ClickKind.Right)]
    public async Task A_number_presses_at_once_and_they_come_back(string words, ClickKind kind)
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.OnStep = (_, _) => { Assert.Null(up.Up); Assert.False(rig.Keys.GuidingNow); rig.Pc.Screen = Page("Open", "Print"); return StepResult.Did("clicked"); };
        rig.Speak(words);
        await rig.Until(() => up.Up is { Count: 2 }, "the new numbers");
        Assert.Equal([new Step.Click(3, "Cancel", kind)], rig.Pc.Steps);
        Assert.Empty(rig.Brain.Begun);
        Assert.Equal([("Open", 1), ("Print", 2)], up.Up!.Select(m => (m.Control.Label, m.N)));
        // What was done is told as after any click, and then the line says again what to do.
        Assert.Contains(rig.Stage.Shows, s => s.Mode == Mode.Answer && s.Line.Contains("Cancel"));
        await Later(rig, () => rig.Stage.Now.Line == Conductor.NumbersLine, "the line");
        rig.Speak("two");
        await rig.Until(() => rig.Pc.Steps.Count == 2, "the second press");
        Assert.Equal(new Step.Click(2, "Print"), rig.Pc.Steps[1]);
        Assert.Empty(rig.Brain.Begun);
    }

    [Theory]
    [InlineData("to", 2)]
    [InlineData("For.", 4)]
    [InlineData("won", 1)]
    public async Task One_misheard_word_is_the_number(string words, int n)
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Speak(words);
        await rig.Until(() => rig.Pc.Steps.Count == 1, "the press");
        Assert.Equal(n, Assert.IsType<Step.Click>(rig.Pc.Steps[0]).N);
    }

    [Fact]
    public async Task Without_them_a_number_is_for_claude()
    {
        var (rig, _) = With();
        using var __ = rig;
        rig.Brain.Then(new Step.Say("Twelve what?"));
        await rig.Ask("twelve");
        Assert.Single(rig.Brain.Begun);
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task A_number_that_is_not_there_is_said_and_they_stay()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Speak("twelve");
        await Soon(rig, () => rig.Stage.Now.Line == "There is no 12 on the screen.", "the line");
        Assert.NotNull(up.Up);
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Brain.Begun);
        await Later(rig, () => rig.Stage.Now.Line == Conductor.NumbersLine, "the line for the numbers");
        Assert.NotNull(up.Up);
    }

    [Fact]
    public async Task What_is_not_there_any_more_is_not_pressed()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        // The page changes right before the owner talks: what has the number five now is another button.
        rig.Pc.Screen = Page("Save", "Name", "Cancel", "Search", "Delete everything");
        rig.Speak("five");
        await rig.Until(() => rig.Stage.Shows.Any(s => s.Line == Runner.NumbersMoved), "the line");
        await Later(rig, () => up.Up?.Any(m => m.Control.Label == "Delete everything") == true, "the new numbers");
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Brain.Begun);
    }

    [Fact]
    public async Task While_the_owner_talks_the_numbers_stay_as_they_are()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Keys.Down();
        // A new button at the top pushes no number to another control, and does not appear before the words are over.
        rig.Pc.Screen = rig.Pc.Screen with { Controls = [new Control(1, "button", "New", new Box(500, 5, 80, 18)), .. rig.Pc.Screen.Controls.Select(c => c with { N = c.N + 1 })] };
        var shown = up.Shown.Count;
        for (var i = 0; i < 40; i++) { rig.Time.Advance(TimeSpan.FromMilliseconds(100)); await Task.Delay(1); }
        Assert.Equal(shown, up.Shown.Count);
        rig.Ears.Words = "three";
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 1, "the press");
        Assert.Equal(new Step.Click(4, "Cancel"), rig.Pc.Steps[0]);
    }

    [Fact]
    public async Task They_follow_what_changes_and_keep_their_numbers()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.Screen = rig.Pc.Screen with { Controls = [new Control(1, "button", "New", new Box(500, 5, 80, 18)), .. rig.Pc.Screen.Controls.Select(c => c with { N = c.N + 1 })] };
        await Later(rig, () => up.Up is { Count: 6 }, "the new one");
        Assert.Equal([("New", 6), ("Save", 1), ("Name", 2), ("Cancel", 3), ("Search", 4), ("Send", 5)], up.Up!.Select(m => (m.Control.Label, m.N)));
        // The same screen again is not drawn again.
        var shown = up.Shown.Count;
        var looks = rig.Pc.Looks;
        await Later(rig, () => rig.Pc.Looks >= looks + 3, "three more looks");
        Assert.Equal(shown, up.Shown.Count);
    }

    // ---- the rules ----

    [Theory]
    [InlineData("Delete")]
    [InlineData("Send")]
    [InlineData("Pay now")]
    public async Task A_risky_one_asks_what_such_a_click_always_asks(string label)
    {
        foreach (var kinds in new[] { Levels.All, Kinds.Delete | Kinds.Send | Kinds.Pay })
        {
            var (rig, up) = With(real: true);
            using var _ = rig;
            rig.Settings = rig.Settings with { Asks = kinds };
            rig.Pc.Screen = Page("Back", label);
            await Show(rig, up);
            rig.Speak("two");
            await rig.Until(() => rig.Stage.Questions.Count == 1, "the question");
            Assert.Empty(rig.Pc.Steps);
            Assert.Null(up.Up);
            // Word for word what Claude's own click would have been asked about.
            using var other = new Rig(real: true) { Settings = rig.Settings };
            other.Pc.Screen = rig.Pc.Screen;
            other.Stage.Yes.SetResult(false);
            other.Brain.Then(new Step.Click(2, label));
            await other.Ask("please do the thing with the notes");
            if (kinds == Levels.All) Assert.NotEmpty(other.Stage.Questions); else Assert.Equal(other.Stage.Questions, rig.Stage.Questions);
            rig.Stage.Yes.SetResult(true);
            await rig.Until(() => rig.Pc.Steps.Count == 1, "the press");
            Assert.Equal(new Step.Click(2, label), rig.Pc.Steps[0]);
        }
    }

    /// <summary>On every level a numbered press asks when the same click of Claude's asks, and not when it does not.</summary>
    [Fact]
    public async Task Each_level_asks_about_a_number_as_about_claudes_click()
    {
        foreach (var kinds in new[] { Kinds.None, Kinds.Pay, Kinds.Send, Kinds.Delete, Kinds.Run, Kinds.Secure, Kinds.Pay | Kinds.Send, Levels.All & ~Kinds.Rest })
            foreach (var label in new[] { "Delete", "Send", "Pay now", "Layout" })
            {
                var (rig, up) = With(real: true);
                using var _ = rig;
                rig.Settings = rig.Settings with { Asks = kinds };
                rig.Pc.Screen = Page("Back", label);
                rig.Stage.Yes.SetResult(false);
                await Show(rig, up);
                rig.Speak("two");
                await rig.Until(() => up.Shown.Count > 1 && !rig.Conductor.Busy, "the end of the press");
                using var other = new Rig(real: true) { Settings = rig.Settings };
                other.Pc.Screen = rig.Pc.Screen;
                other.Stage.Yes.SetResult(false);
                other.Brain.Then(new Step.Click(2, label), new Step.Done());
                await other.Ask("please do the thing with the notes");
                Assert.Equal(other.Stage.Questions, rig.Stage.Questions);
                Assert.Equal(other.Pc.Steps, rig.Pc.Steps);
            }
    }

    [Fact]
    public async Task After_a_no_they_come_back_and_nothing_was_pressed()
    {
        var (rig, up) = With(real: true);
        using var _ = rig;
        rig.Pc.Screen = Page("Back", "Delete");
        rig.Stage.Yes.SetResult(false);
        await Show(rig, up);
        rig.Speak("two");
        await rig.Until(() => up.Shown.Count == 2, "the numbers again");
        Assert.Empty(rig.Pc.Steps);
        Assert.Contains(rig.Stage.Shows, s => s.Line == "Okay, I left it.");
    }

    [Fact]
    public async Task What_changed_while_the_owner_was_asked_is_not_pressed()
    {
        var (rig, up) = With(real: true);
        using var _ = rig;
        rig.Pc.Screen = Page("Back", "Delete");
        await Show(rig, up);
        rig.Speak("two");
        await rig.Until(() => rig.Stage.Questions.Count == 1, "the question");
        rig.Pc.Screen = Page("Back", "Send");
        rig.Stage.Yes.SetResult(true);
        await rig.Until(() => up.Up is not null, "the numbers again");
        Assert.Empty(rig.Pc.Steps);
        Assert.Contains(rig.Stage.Shows, s => s.Line == Runner.NumbersMoved);
    }

    [Fact]
    public async Task A_press_that_did_not_work_says_so_and_they_come_back()
    {
        var (rig, up) = With();
        using var _ = rig;
        rig.Pc.OnStep = (_, _) => StepResult.Miss("the taskbar covers it");
        await Show(rig, up);
        rig.Speak("one");
        await rig.Until(() => up.Shown.Count == 2, "the numbers again");
        Assert.Contains(rig.Stage.Shows, s => s.Mode == Mode.Error && s.Line.Contains("taskbar"));
        Assert.Empty(rig.Brain.Begun);
    }

    [Theory]
    [InlineData("bitwarden.exe", false)]
    [InlineData("regedit.exe", true)]
    public async Task Some_windows_get_none(string exe, bool blocked)
    {
        var (rig, up) = With();
        using var _ = rig;
        rig.Pc.Screen = Screens.Of("App", exe, 9, "App", blocked ? [] : [("button", "Copy password")]) with { Blocked = blocked };
        rig.Speak("show numbers");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Error, "a word about it");
        Assert.Empty(up.Shown);
        Assert.Empty(rig.Brain.Begun);
    }

    // ---- how they go ----

    [Fact]
    public async Task Esc_takes_them_away()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Keys.Esc();
        await Soon(rig, () => up.Up is null && rig.Stage.Now.Mode == Mode.Hidden, "nothing");
        Assert.False(rig.Keys.GuidingNow);
        var looks = rig.Pc.Looks;
        for (var i = 0; i < 30; i++) { rig.Time.Advance(TimeSpan.FromMilliseconds(200)); await Task.Delay(1); }
        Assert.Null(up.Up);
        Assert.Equal(looks, rig.Pc.Looks);
    }

    [Theory]
    [InlineData("hide numbers")]
    [InlineData("numbers off")]
    [InlineData("no numbers")]
    [InlineData("stop")]
    [InlineData("thanks")]
    public async Task Words_take_them_away(string words)
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Speak(words);
        await Soon(rig, () => up.Up is null && rig.Stage.Now.Mode == Mode.Hidden, "nothing");
        Assert.Empty(rig.Brain.Begun);
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task Any_other_words_run_as_always_on_a_screen_without_them()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.OnStep = (_, _) => { Assert.Null(up.Up); return StepResult.Did("done"); };
        rig.Speak("volume 12");
        await rig.Until(() => rig.Pc.Steps.Count == 1 && !rig.Conductor.Busy, "the volume");
        Assert.Equal(new Step.Volume(12), rig.Pc.Steps[0]);
        for (var i = 0; i < 30; i++) { rig.Time.Advance(TimeSpan.FromMilliseconds(200)); await Task.Delay(1); }
        Assert.Null(up.Up);
        Assert.False(rig.Keys.GuidingNow);
    }

    [Theory]
    [InlineData("twelve o'clock")]
    [InlineData("12 percent")]
    [InlineData("open 12")]
    [InlineData("timer 12")]
    public async Task Words_with_a_number_in_them_press_nothing(string words)
    {
        var (rig, up) = With();
        using var _ = rig;
        rig.Pc.Screen = Page([.. Enumerable.Range(1, 20).Select(i => $"Button {(char)('A' + i)}")]);
        rig.Brain.Always = _ => [new Step.Say("What about it?")];
        await Show(rig, up);
        rig.Speak(words);
        await rig.Until(() => up.Up is null && !rig.Conductor.Busy, "the end");
        Assert.DoesNotContain(rig.Pc.Steps, s => s is Step.Click);
    }

    [Fact]
    public async Task Half_a_minute_without_a_number_takes_them_away()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Time.Advance(TimeSpan.FromSeconds(25));
        await rig.Conductor.SettledAsync();
        Assert.NotNull(up.Up);
        // Somebody who is talking just then is not cut off.
        rig.Keys.Down();
        rig.Time.Advance(TimeSpan.FromSeconds(6));
        await rig.Conductor.SettledAsync();
        Assert.NotNull(up.Up);
        rig.Ears.Words = "";
        rig.Keys.Up();
        await rig.Until(() => up.Up is null && rig.Stage.Now.Mode == Mode.Hidden, "nothing", stepMs: 50);
    }

    [Theory]
    [InlineData(TouchKind.Click)]
    [InlineData(TouchKind.Key)]
    public async Task The_owners_own_hand_takes_them_away(TouchKind kind)
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Keys.Owner(new(kind, 50, 50));
        await Soon(rig, () => up.Up is null && rig.Stage.Now.Mode == Mode.Hidden, "nothing");
        Assert.False(rig.Keys.GuidingNow);
    }

    [Fact]
    public async Task A_touch_while_talking_only_counts_without_a_number()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Keys.Down();
        rig.Keys.Owner(new(TouchKind.Click, 50, 50));
        rig.Ears.Words = "one";
        rig.Keys.Up();
        await rig.Until(() => rig.Pc.Steps.Count == 1 && up.Up is not null, "the press");
        rig.Keys.Down();
        rig.Keys.Owner(new(TouchKind.Click, 50, 50));
        rig.Ears.Words = "";
        rig.Keys.Up();
        await rig.Until(() => up.Up is null, "nothing");
        Assert.Single(rig.Pc.Steps);
    }

    [Fact]
    public async Task The_wheel_over_the_window_brings_them_back_where_things_are_now()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        // Over another window: nothing has moved.
        rig.Keys.Owner(new(TouchKind.Wheel, 1500, 50));
        await rig.Conductor.SettledAsync();
        Assert.NotNull(up.Up);
        rig.Keys.Owner(new(TouchKind.Wheel, 50, 50));
        await rig.Conductor.SettledAsync();
        Assert.Null(up.Up);
        rig.Pc.Screen = Page("Further", "Down");
        await Later(rig, () => up.Up is { Count: 2 }, "the new numbers");
        Assert.Equal([1, 2], up.Up!.Select(m => m.N));
        Assert.Equal(Conductor.NumbersLine, rig.Stage.Now.Line);
    }

    [Fact]
    public async Task A_number_said_while_none_can_be_seen_presses_nothing()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.EyesHang = true;
        up.Lose();
        rig.Speak("one");
        await Soon(rig, () => rig.Stage.Now.Line == Conductor.NumbersComing, "the line");
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Brain.Begun);
        rig.Pc.EyesHang = false;
        await rig.Until(() => up.Up is not null, "the numbers");
    }

    [Fact]
    public async Task Another_program_in_front_takes_them_away()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.Screen = Screens.Of("Spotify", "spotify.exe", 777, "Spotify", ("button", "Play"));
        await Later(rig, () => up.Up is null && rig.Stage.Now.Mode == Mode.Hidden, "nothing");
        Assert.Single(up.Shown);
    }

    [Fact]
    public async Task What_a_press_opens_is_numbered_also_when_it_is_another_program()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.OnStep = (_, _) => { rig.Pc.Screen = Screens.Of("Spotify", "spotify.exe", 777, "Spotify", ("button", "Play")); return StepResult.Did("clicked"); };
        rig.Speak("one");
        await rig.Until(() => up.Up is { Count: 1 }, "its numbers");
        Assert.Equal("Play", up.Up![0].Control.Label);
    }

    [Fact]
    public async Task The_dictation_key_takes_them_away()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Keys.DownToDictate();
        await rig.Until(() => up.Up is null, "nothing");
    }

    /// <summary>The press is still under way when the owner begins to dictate into the field that it chose.</summary>
    [Fact]
    public async Task None_come_back_over_what_is_being_dictated()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.Hold = new();
        rig.Speak("two");
        await rig.Until(() => !rig.Pc.Started.IsEmpty, "the press");
        rig.Ears.Slow = new();
        rig.Keys.DownToDictate();
        await rig.Until(() => rig.Conductor.Listening, "the dictation");
        rig.Pc.Hold.SetResult();
        await rig.Until(() => !rig.Conductor.Busy, "the end of the press");
        for (var i = 0; i < 20; i++) { rig.Time.Advance(TimeSpan.FromMilliseconds(200)); await Task.Delay(1); }
        Assert.Null(up.Up);
        Assert.Single(up.Shown);
    }

    /// <summary>"Two" is a field, and the owner dictates into it at once: the press comes first, or the words go where the cursor was before.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_dictated_right_after_a_number_is_written_after_the_press(bool slow)
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Ears.Slow = new();
        rig.Keys.Down(); rig.Keys.Up();
        // The dictation key is down before the word is known.
        rig.Keys.DownToDictate();
        await rig.Until(() => rig.Ears.Calls.Count(c => c == "stop") == 2, "the end of the take", 0);
        if (slow) rig.Pc.Hold = new();
        var said = rig.Ears.Slow;
        rig.Ears.Slow = null;
        said.SetResult("two");
        await rig.Until(() => rig.Conductor.Listening && rig.Stage.Now.Line == Dictation.Hint, "the dictation", 1);
        await Rig.Calm();
        rig.Ears.Words = "See you at six.";
        rig.Keys.UpFromDictate();
        if (slow) { await Rig.Calm(); rig.Pc.Hold!.SetResult(); }
        await rig.Until(() => rig.Pc.Steps.Count == 2, "both", 1);
        Assert.Equal(new Step.Click(2, "Name"), rig.Pc.Steps[0]);
        Assert.Equal("See you at six.", Assert.IsType<Step.Write>(rig.Pc.Steps[1]).Text);
        await rig.Until(() => !rig.Conductor.Busy, "the end", 1);
        await Rig.Calm();
        Assert.Null(up.Up);
        Assert.DoesNotContain(rig.Stage.Shows, s => s.Line.Contains(Dictation.AndStopped));
    }

    [Fact]
    public async Task Esc_during_a_press_brings_none_back()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Pc.Hold = new();
        rig.Speak("one");
        await rig.Until(() => !rig.Pc.Started.IsEmpty, "the press");
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy, "the end");
        for (var i = 0; i < 20; i++) { rig.Time.Advance(TimeSpan.FromMilliseconds(200)); await Task.Delay(1); }
        Assert.Null(up.Up);
        Assert.Single(up.Shown);
    }

    // ---- beside the rest ----

    [Theory]
    [InlineData("three")]
    [InlineData("hide numbers")]
    public async Task Nobody_is_asked_ahead_for_a_number(string words)
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        var hidden = up.Hidden;
        rig.Keys.Down();
        rig.Ears.Settle(words);
        await rig.Conductor.SettledAsync();
        for (var i = 0; i < 10; i++) { rig.Time.Advance(TimeSpan.FromMilliseconds(5)); await Task.Delay(1); }
        Assert.Empty(rig.Brain.Begun);
        rig.Ears.Words = words;
        rig.Keys.Up();
        await rig.Until(() => up.Hidden > hidden, "the end of them");
        Assert.Empty(rig.Brain.Begun);
    }

    [Fact]
    public async Task Typed_numbers_count_as_well()
    {
        var (rig, up) = With();
        using var _ = rig;
        await Show(rig, up);
        rig.Keys.Box();
        rig.Conductor.Typing(true);
        await rig.Conductor.SubmitAsync("3");
        await rig.Until(() => rig.Pc.Steps.Count == 1, "the press");
        Assert.Equal(new Step.Click(3, "Cancel"), rig.Pc.Steps[0]);
    }

    [Fact]
    public async Task Without_anything_to_show_them_it_says_so()
    {
        using var rig = new Rig();
        rig.Speak("show numbers");
        await rig.Until(() => rig.Stage.Now.Mode == Mode.Error, "a word about it");
        Assert.Empty(rig.Brain.Begun);
    }
}
