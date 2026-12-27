namespace Cue.Core.Tests.Session;

/// <summary>When a turn is told where the pointer is.</summary>
public class PointerTests
{
    private static readonly Pointed OnSave = new(20, 5, 1);
    private static Rig Pointing(Pointed? at = null, Func<ScreenState, ScreenState>? with = null)
    {
        var rig = new Rig();
        var screen = Screens.Editor() with { Pointer = at ?? OnSave };
        rig.Pc.Screen = with?.Invoke(screen) ?? screen;
        return rig;
    }
    private static async Task<Pointed?> Told(Rig rig, string words) { rig.Brain.Then(new Step.Say("Fine.")); await rig.Ask(words); return rig.Prompt.Turns[^1].Pointer; }

    [Theory]
    [InlineData("what does this button do", true)]
    [InlineData("delete this", true)]
    [InlineData("make this friendlier", false)]
    [InlineData("what is this page about", false)]
    [InlineData("tell Sam I am late", false)]
    public async Task Only_a_request_with_such_a_word(string words, bool told) { using var rig = Pointing(); Assert.Equal(told ? OnSave : null, await Told(rig, words)); }

    [Fact]
    public async Task What_is_selected_wins_where_it_can_be_meant()
    {
        using (var rig = Pointing(with: s => s with { Selection = "Pyrrhic" })) Assert.Null(await Told(rig, "what does this mean"));
        using (var rig = Pointing(with: s => s with { Selection = "Pyrrhic" })) Assert.Equal(OnSave, await Told(rig, "what does this button do"));
    }

    [Fact]
    public async Task That_is_the_last_answer_right_after_it()
    {
        using var rig = Pointing();
        await Told(rig, "how do I get to Boston");
        Assert.Null(await Told(rig, "what does that mean"));
        Assert.Equal(OnSave, await Told(rig, "what does this mean"));
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(OnSave, await Told(rig, "open that"));
    }

    [Fact]
    public async Task Told_once_and_again_only_with_a_picture()
    {
        using var rig = Pointing();
        rig.Brain.Then(new Step.Look());
        rig.Brain.Then(new Step.See(false));
        rig.Brain.Then(new Step.Say("A button."));
        await rig.Ask("what is this");
        Assert.Equal([true, false, true], rig.Prompt.Turns.Select(t => t.Pointer is not null));
        Assert.NotNull(rig.Prompt.Turns[2].Picture);
    }

    [Fact]
    public async Task Once_Cue_has_done_something_there_is_something_else_under_it()
    {
        using var rig = Pointing();
        rig.Pc.OnStep = (_, _) => { rig.Pc.Screen = Screens.Of("Notepad", "notepad.exe", 100, "notes.txt", ("button", "Delete for good"), ("button", "Cancel")) with { Pointer = OnSave }; return StepResult.Did("clicked"); };
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Look());
        rig.Brain.Then(new Step.See(false));
        rig.Brain.Then(new Step.Say("Done."));
        await rig.Ask("click this");
        Assert.Equal([true, false, false], rig.Prompt.Turns.Select(t => t.Pointer is not null));
    }

    [Fact]
    public async Task A_window_that_must_not_be_shown_has_no_pointer()
    {
        using var rig = Pointing(with: s => s with { Blocked = true });
        Assert.Null(await Told(rig, "what is this"));
        using var bare = new Rig();
        Assert.Null(await Told(bare, "what is this"));
    }
}
