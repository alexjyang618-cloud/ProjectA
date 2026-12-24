using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What stays of a request once it is over, and who gets to see it.</summary>
public class MemoryTests
{
    private const string Long = "enter every vendor from my notes into the desk";

    private static Work Last(Rig rig) => rig.Conductor.Recent.Last() ?? throw new InvalidOperationException("no job was kept");

    [Fact]
    public async Task A_job_is_kept_with_where_it_was_and_what_it_found()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Screens.Editor() with { Url = "https://desk.example/list" };
        rig.Pc.OnStep = (s, _) => s switch { Step.Find => StepResult.Did("found 1 file", "C:\\vendors.txt"), Step.Open => StepResult.Did("opened vendors.txt"), Step.Click { N: 3 } => StepResult.Miss("that control is gone"), _ => StepResult.Did("ok") };
        rig.Brain.Then(new Step.Find("vendors")).Then(new Step.Open("vendors.txt"), new Step.Note("row 3 has no state"), new Step.Click(3, "Cancel"))
            .Then(new Step.Ask("Which desk?")).Then(new Step.Click(1, "Save"), new Step.Say("All are in."), new Step.Done());
        rig.Speak(Long);
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Speak("the big one");
        await rig.Until(() => !rig.Conductor.Busy);
        var work = Last(rig);
        Assert.Equal((Long, Ending.Done, "", "All are in.", Tier.Quick, rig.Conductor.Recent.All[^1].Id), (work.Request, work.Ending, work.Why, work.Said, work.Tier, work.Id));
        Assert.Equal([("Which desk?", "the big one")], work.Answers);
        Assert.Equal([("Notepad", "notes.txt", "https://desk.example/list", 100L)], work.Places);
        Assert.Equal(["found 1 file", "opened vendors.txt"], work.Other);
        Assert.Equal(["did not work: that control is gone"], work.Missed);
        Assert.Equal(["note: row 3 has no state"], work.Notes);
        Assert.Equal("C:\\vendors.txt", work.Data?.Text);
    }

    [Fact]
    public async Task Only_what_claude_worked_on_is_a_job()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        for (var i = 20; i < 26; i++) await rig.Ask("volume " + i);
        Assert.Equal(Long, Last(rig).Request);
        rig.Brain.Then(new Step.Done());
        await rig.Ask("and add one more for me");
        Assert.Equal([Long], rig.Prompt.Turns[^1].Works.Select(w => w.Request));
    }

    [Fact]
    public async Task A_request_of_its_own_is_told_nothing_of_the_job_before()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        rig.Pc.Screen = Screens.Of("Spotify", "spotify.exe", 777, "Spotify", ("button", "Play"));
        rig.Brain.Then(new Step.Say("Lima."), new Step.Done());
        await rig.Ask("what is the capital of peru");
        Assert.Empty(rig.Prompt.Turns[^1].Works);
    }

    /// <summary>What comes on top of a running request does not make it a follow-up to the job before that.</summary>
    [Fact]
    public async Task Words_added_to_a_request_bring_no_older_job()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        rig.Pc.Screen = Screens.Of("Spotify", "spotify.exe", 777, "Spotify", ("button", "Play"));
        rig.Brain.Then(new Step.Click(1, "Play"), new TaskCompletionSource().Task).Then(new Step.Done());
        rig.Speak("find something calm for the evening");
        await rig.Until(() => rig.Pc.Did.Count == 2);
        rig.Speak("and also make it quieter in here");
        await rig.Until(() => rig.Prompt.Turns.Count == 3 && !rig.Conductor.Busy);
        Assert.Empty(rig.Prompt.Turns[2].Works);
    }

    [Fact]
    public async Task A_stop_in_the_middle_of_a_step_is_noted()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(new Step.Click(1, "Save"));
        rig.Speak(Long);
        await rig.Until(() => rig.Pc.Started.Count == 1);
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal((Ending.Stopped, "the owner stopped it"), (Last(rig).Ending, Last(rig).Why));
        Assert.StartsWith("stopped in the middle of: Clicking", Assert.Single(Last(rig).Missed));
        Assert.EndsWith("so that may be half done", Last(rig).Facts[^1]);
    }

    [Fact]
    public async Task Keys_and_passwords_that_a_step_found_are_not_kept()
    {
        using var rig = new Rig();
        rig.Pc.OnStep = (_, _) => StepResult.Did("read the clipboard", "password: hunter2");
        rig.Brain.Then(new Step.Clipboard()).Then(new Step.Say("A password."), new Step.Done());
        await rig.Ask("what did i copy just now");
        Assert.Null(Last(rig).Data);
    }

    [Theory]
    [InlineData("forget what you did")]
    [InlineData("Forget everything you just did.")]
    [InlineData("please forget the last job")]
    [InlineData("forget your last jobs")]
    [InlineData("forget what we did")]
    [InlineData("forget this conversation")]
    public async Task Forget_what_you_did_clears_the_jobs_and_nothing_else(string words)
    {
        using var rig = new Rig();
        rig.Conductor.Facts.Remember("my sister is Anna");
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Say("Saved."), new Step.Done());
        await rig.Ask(Long);
        rig.Speak(words);
        await rig.Until(() => rig.Stage.Now.Line.StartsWith("Okay, I forgot") && !rig.Conductor.Busy);
        Assert.Null(rig.Conductor.Recent.Last());
        Assert.Empty(rig.Conductor.Recent.All);
        Assert.Single(rig.Conductor.Facts.All);
        rig.Brain.Then(new Step.Done());
        await rig.Ask("and add one more for me");
        Assert.Empty(rig.Prompt.Turns[^1].Works);
        Assert.Empty(rig.Prompt.Turns[^1].Recent);
    }

    [Theory]
    [InlineData("forget it")]
    [InlineData("forget that my car is blue")]
    [InlineData("forget everything")]
    [InlineData("forget my last address")]
    [InlineData("forget the last thing i told you")]
    [InlineData("forget what i said about dana")]
    public void Forgetting_a_fact_is_something_else(string words) =>
        Assert.NotEqual(InstantAct.ForgetJobs, new Router(() => [], null, new RecentTalk(new VirtualTime()), new VirtualTime()).Match(words, ScreenState.None)?.Act ?? InstantAct.None);

    /// <summary>"Forget ..." takes back what runs, and then that is forgotten too.</summary>
    [Fact]
    public async Task A_job_that_runs_is_stopped_and_forgotten_as_well()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new TaskCompletionSource().Task);
        rig.Speak(Long);
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("forget what you did");
        await rig.Until(() => rig.Stage.Now.Line.StartsWith("Okay, I forgot") && !rig.Conductor.Busy);
        Assert.Null(rig.Conductor.Recent.Last());
        Assert.Empty(rig.Conductor.Recent.All);
    }

    [Fact]
    public async Task After_an_hour_and_when_cue_closes_nothing_is_left()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long);
        rig.Time.Advance(TimeSpan.FromMinutes(30));
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask(Long + " again");
        rig.Time.Advance(TimeSpan.FromMinutes(31));
        await rig.Conductor.SettledAsync();
        Assert.Equal([Long + " again"], rig.Conductor.Recent.All.Select(e => e.Request));
        rig.Conductor.Dispose();
        await rig.Conductor.SettledAsync();
        Assert.Empty(rig.Conductor.Recent.All);
        Assert.Null(rig.Conductor.Recent.Last());
    }
}
