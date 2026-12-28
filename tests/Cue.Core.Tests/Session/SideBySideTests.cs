using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>The owner works in one window and Cue in another, at the same time.</summary>
public class SideBySideTests
{
    private static readonly ScreenState Mail = Screens.Of("Outlook", "outlook.exe", 200, "Private mail", ("button", "Reply"), ("field", "Search"));

    // ---- whose doing it was that a window came up ----

    [Theory]
    [InlineData(-1, 100, false, true)]          // right after a click of Cue's: its window
    [InlineData(-1, 2900, false, true)]
    [InlineData(-1, 3100, false, false)]        // long after: it came by itself
    [InlineData(-1, 14_000, true, true)]        // an app that Cue opened takes its time
    [InlineData(-1, 16_000, true, false)]
    [InlineData(50, 500, false, false)]         // the owner clicked since: theirs
    [InlineData(50, 500, true, false)]
    [InlineData(2500, 5000, true, true)]        // they clicked somewhere before that, and the app comes now
    [InlineData(700, 500, false, true)]         // their click was before Cue's step
    public void A_window_that_comes_up_is_followed_only_when_it_is_cues_doing(int theirsAgo, int oursAgo, bool opens, bool follows)
    {
        const long now = 100_000;
        Assert.Equal(follows, SideBySide.Follows(now, theirsAgo < 0 ? long.MinValue / 2 : now - theirsAgo, now - oursAgo, opens, belongs: false));
        // The question a program asks belongs to its window, whoever was last to do something.
        Assert.True(SideBySide.Follows(now, now, now - oursAgo, opens, belongs: true));
    }

    [Fact]
    public void Before_cue_did_anything_no_window_is_its_doing() =>
        Assert.False(SideBySide.Follows(100_000, long.MinValue / 2, long.MinValue / 2, false, false));

    [Theory]
    [InlineData(2000, false, false, true)]
    [InlineData(200, false, false, false)]      // still typing
    [InlineData(2000, true, false, false)]      // dragging something, or Shift is down
    [InlineData(2000, false, true, false)]      // a menu would close
    public void The_front_is_borrowed_only_while_the_owners_hands_rest(int still, bool held, bool menu, bool may) =>
        Assert.Equal(may, SideBySide.MayBorrow(still, held, menu));

    // ---- a job keeps to its window ----

    [Fact]
    public async Task What_the_owner_goes_to_meanwhile_is_never_shown_to_claude()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Look()).Then(new Step.Click(5, "Send"), new Step.Read()).Then(new Step.Say("Done."));
        rig.Pc.OnStep = (_, _) => { rig.Pc.Elsewhere = Mail; return StepResult.Did("clicked"); };
        await rig.Ask("save this and then send it to them");
        Assert.Equal(3, rig.Prompt.Turns.Count);
        Assert.All(rig.Prompt.Turns, t => Assert.Equal((100, "Notepad"), (t.Screen.Handle, t.Screen.App)));
        Assert.All(rig.Pc.Did, d => Assert.Equal(100, d.Seen.Handle));
        // And when it is over, Cue looks where the owner is again.
        Assert.Equal([100L, 0L], rig.Pc.Stays);
    }

    [Fact]
    public async Task What_they_add_from_another_window_goes_to_the_job_where_it_was()
    {
        using var rig = new Rig();
        var wait = new TaskCompletionSource();
        rig.Brain.Then(new Step.Click(1, "Save"), wait.Task).Then(new Step.Click(5, "Send"), new Step.Done());
        rig.Speak("save this and then see what they say");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Pc.Elsewhere = Mail;
        rig.Speak("and send it to them as well");
        await rig.Until(() => rig.Pc.Did.Count == 2 && !rig.Conductor.Busy);
        Assert.Equal(100, rig.Prompt.Turns[^1].Screen.Handle);
        Assert.Equal(100, rig.Pc.Did.Last().Seen.Handle);
    }

    [Fact]
    public async Task A_new_request_is_about_the_window_the_owner_is_in()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done()).Then(new Step.Say("It is from Dana."));
        await rig.Ask("save this and tell nobody");
        rig.Pc.Elsewhere = Mail;
        await rig.Ask("who is this mail from then");
        Assert.Equal(200, rig.Prompt.Turns[^1].Screen.Handle);
        Assert.Equal([100L, 0L, 200L, 0L], rig.Pc.Stays);
    }

    [Fact]
    public async Task Every_step_that_can_bring_up_a_window_says_so_and_says_when_it_is_over()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Volume(20), new Step.Open("Word"), new Step.Done());
        await rig.Ask("save this and open word a bit more quietly");
        Assert.Equal(["acts", "acted", "opens", "acted"], rig.Pc.Moves);
    }

    [Fact]
    public async Task Taking_over_ends_the_stay_at_once()
    {
        using var rig = new Rig();
        rig.Pc.Hold = new();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("save this and tell nobody");
        await rig.Until(() => !rig.Pc.Started.IsEmpty);
        rig.Keys.Touch();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(0, rig.Pc.Stays.Last());
    }
}
