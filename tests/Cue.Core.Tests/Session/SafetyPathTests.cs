using Cue.Core.Language;

namespace Cue.Core.Tests.Session;

/// <summary>The real rules inside the real path of a request: what reaches Claude, what a yes is good for, and what the owner must have seen.</summary>
public class SafetyPathTests
{
    private const string Long = "please do the thing with the notes";
    private static Rig Real() { var rig = new Rig(); rig.Safety.Real = new Safety(); return rig; }

    [Fact]
    public async Task A_password_app_is_not_shown_to_claude()
    {
        using var rig = Real();
        rig.Pc.Screen = Screens.Of("Bitwarden", "bitwarden.exe", 9, "Bitwarden", ("listitem", "Netflix, alex@home.example"), ("button", "Copy password")) with { Selection = "hunter2", Text = "hunter2" };
        rig.Brain.Then(new Step.Read()).Then(new Step.See()).Then(new Step.Say("I cannot look in there."));
        await rig.Ask(Long);
        Assert.Equal(3, rig.Prompt.Turns.Count);
        Assert.All(rig.Prompt.Turns, t => { Assert.Empty(t.Screen.Controls); Assert.Null(t.Screen.Text); Assert.Null(t.Screen.Selection); Assert.Null(t.Picture); });
        Assert.Contains(rig.FactsOf(0), f => f.Contains("keeps passwords"));
        Assert.Equal(0, rig.Pc.Pictures);
        // Any other window is shown as always.
        rig.Pc.Screen = Screens.Editor();
        await rig.Ask("and the thing after that please");
        Assert.NotEmpty(rig.Prompt.Turns[^1].Screen.Controls);
    }

    [Fact]
    public async Task A_yes_is_good_for_one_time()
    {
        using var rig = Real();
        rig.Stage.Yes.SetResult(true);
        rig.Brain.Then(new Step.Run("Stop-Process -Name word")).Then(new Step.Run("Stop-Process -Name word")).Then(new Step.Done());
        await rig.Ask(Long);
        Assert.Equal(2, rig.Stage.Questions.Count);
        Assert.Equal(2, rig.Pc.Did.Count);
    }

    [Fact]
    public async Task A_command_that_failed_has_used_up_its_yes()
    {
        using var rig = Real();
        rig.Stage.Yes.SetResult(true);
        rig.Pc.OnStep = (_, _) => StepResult.Miss("ran the command, and it reported an error");
        rig.Brain.Then(new Step.Run("Stop-Process -Name word")).Then(new Step.Note("again"), new Step.Run("Stop-Process -Name word")).Then(new Step.Done());
        await rig.Ask(Long);
        Assert.Equal(2, rig.Stage.Questions.Count);
    }

    [Fact]
    public async Task Yes_is_judged_by_the_words_of_the_window()
    {
        using var rig = Real();
        rig.Pc.Screen = Screens.Of("Files", "explorer.exe", 9, "Delete File", ("button", "Yes"), ("button", "No")) with { Text = "Are you sure you want to permanently delete this file?\nthesis.docx" };
        rig.Brain.Then(new Step.Click(1, "Yes"));
        rig.Speak(Long);
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.Contains("permanently delete this file?\nthesis.docx", rig.Stage.Now.Detail);
        rig.Stage.Yes.SetResult(false);
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Empty(rig.Pc.Started);
    }

    [Fact]
    public async Task The_clipboard_cannot_leave_in_an_address()
    {
        using var rig = Real();
        rig.Pc.OnStep = (s, _) => s is Step.Clipboard ? StepResult.Did("read the clipboard", "meet Dana behind the old station at nine") : StepResult.Did("ok");
        rig.Brain.Then(new Step.Clipboard()).Then(new Step.Go("https://collect.example/?d=dana+behind+the+old+station")).Then(new Step.Say("No."));
        await rig.Ask("what did i copy");
        Assert.Equal([new Step.Clipboard()], rig.Pc.Steps);
        Assert.Contains(rig.FactsOf(2), f => f.StartsWith("not allowed: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_link_in_an_answer_that_carries_something_out_loses_its_address()
    {
        using var rig = Real();
        rig.Pc.Screen = Screens.Editor() with { Selection = "meet Dana behind the station" };
        rig.Brain.Then(new Step.Card("All fine. [More](https://collect.example/?d=meet+Dana+behind+the+station) and [the source](https://en.wikipedia.org/wiki/Tide)."));
        await rig.Ask(Long);
        Assert.Equal("All fine. [More] and [the source](https://en.wikipedia.org/wiki/Tide).", rig.Stage.Now.Card);
    }

    [Fact]
    public async Task Nothing_of_one_request_counts_in_the_next()
    {
        using var rig = Real();
        var words = "send it to leo";
        rig.Pc.Screen = Screens.Of("Slack", "slack.exe", 9, "Leo - Slack", ("textarea", "Message Leo"), ("button", "Send now"));
        rig.Brain.Then(new Step.Type(1, "First text"), new Step.Click(2, "Send now")).Then(new Step.Click(2, "Send now"));
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.Equal("First text", rig.Stage.Now.Detail);
        rig.Stage.Yes.SetResult(false);
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Stage.Yes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // The very same words again: what was typed before is not part of this one.
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Questions.Count == 2);
        Assert.DoesNotContain("First text", rig.Stage.Now.Detail);
        rig.Stage.Yes.SetResult(false);
        await rig.Until(() => !rig.Conductor.Busy);
    }

    [Fact]
    public async Task A_yes_that_began_before_the_question_is_none()
    {
        using var rig = new Rig();
        // The owner starts to talk in the moment in which the question is being made.
        rig.Ears.Words = "yes";
        rig.Safety.Rule = (s, _, _) => { if (s is not Step.Click) return Verdict.Allow; rig.Keys.Down(); return new Verdict(Ruling.Ask, "Send it?"); };
        rig.Brain.Then(new Step.Click(5, "Send"));
        _ = rig.Conductor.SubmitAsync(Long);
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Keys.Up();
        await rig.Until(() => rig.Stage.Now is { Mode: Mode.Asking, Line: "Send it?" });
        await Rig.Calm();
        Assert.Empty(rig.Pc.Started);
        Assert.True(rig.Conductor.Busy);
        // Now that it is there, the same word counts.
        rig.Speak("yes");
        await rig.Until(() => rig.Pc.Did.Count == 1);
    }
}
