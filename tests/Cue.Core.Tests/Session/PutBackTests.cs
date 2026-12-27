using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

public class PutBackTests
{
    private static ScreenState Form(long handle = 100) => Screens.Of("Notepad", "notepad.exe", handle, "notes.txt", ("field", "Name"), ("field", "City"), ("button", "Save"), ("password", "Key"), ("field", "Card number"));

    /// <summary>A window whose fields hold text, as the hands would report it.</summary>
    private sealed class Pc
    {
        public readonly Rig Rig;
        public readonly string[] Fields = ["Anna", "Rome", "", "secret", "4242"];
        public Pc()
        {
            Rig = new Rig();
            Rig.Pc.Screen = Form();
            Rig.Pc.OnStep = (step, _) =>
            {
                switch (step)
                {
                    case Step.Type { N: { } n } t: var old = Fields[n - 1]; Fields[n - 1] = t.Text; return StepResult.Did("typed") with { Was = old.Length > 0 ? new Replaced(old, t.Text, n) : null };
                    case Step.PutBack { What: { Place: int at } what }:
                        if (Fields[at - 1] != what.Wrote) return StepResult.Miss("You have changed that text since, so I left it as it is");
                        Fields[at - 1] = what.Old; return StepResult.Did("put the old text back");
                    default: return StepResult.Did("ok");
                }
            };
        }
        private int asked;
        public async Task Do(params Step[] steps) { Rig.Brain.Then([.. steps]); await Rig.Ask($"do thing {++asked}"); }
        public bool Restored => Rig.Pc.Steps.Any(s => s is Step.PutBack);
        public string Outcome => Rig.Conductor.Recent.All[^1].Outcome;
    }

    [Theory]
    [InlineData("undo that")] [InlineData("Undo that.")] [InlineData("put it back")] [InlineData("No, the old text.")] [InlineData("undo")] [InlineData("put that back please")] [InlineData("change it back")] [InlineData("give me the old text back")]
    public async Task The_old_text_comes_back_without_Claude(string words)
    {
        var pc = new Pc(); using var rig = pc.Rig;
        await pc.Do(new Step.Type(1, "Ben"), new Step.Done());
        var turns = rig.Prompt.Turns.Count;
        await rig.Ask(words);
        Assert.Equal("Anna", pc.Fields[0]);
        Assert.Equal(turns, rig.Prompt.Turns.Count);
        // It is gone now, so the same words are for Claude again.
        rig.Brain.Then(new Step.Done());
        await rig.Ask("undo it");
        Assert.Equal(turns + 1, rig.Prompt.Turns.Count);
        // And the text never was in what Claude reads or in the history.
        Assert.DoesNotContain(rig.Prompt.Turns, t => string.Join("|", t.Done).Contains("Anna") || t.Recent.Any(r => r.Outcome.Contains("Anna")) || t.Works.Any(w => w.ToString()!.Contains("Anna")));
    }

    [Fact]
    public async Task What_was_done_since_is_what_undo_means_but_an_answer_undoes_nothing()
    {
        var pc = new Pc();
        using var rig = pc.Rig;
        await pc.Do(new Step.Type(1, "New words"), new Step.Done());
        await pc.Rig.Ask("volume 20");
        pc.Rig.Brain.Then(new Step.Say("The volume was 50 before."));
        await pc.Rig.Ask("undo that");
        Assert.False(pc.Restored);
        await pc.Do(new Step.Type(1, "Newer words"), new Step.Done());
        await pc.Rig.Ask("what time is it");
        await pc.Rig.Ask("undo that");
        Assert.True(pc.Restored);
    }

    [Fact]
    public async Task What_the_owner_changed_since_stays()
    {
        var pc = new Pc(); using var rig = pc.Rig;
        await pc.Do(new Step.Type(1, "Ben"), new Step.Done());
        pc.Fields[0] = "Benjamin";
        var turns = rig.Prompt.Turns.Count;
        await rig.Ask("put it back");
        Assert.Equal("Benjamin", pc.Fields[0]);
        Assert.Equal(turns, rig.Prompt.Turns.Count);
        Assert.Contains("You have changed that text since", pc.Outcome);
        // Said once. "Undo that" means something else from then on.
        rig.Brain.Then(new Step.Done());
        await rig.Ask("undo that");
        Assert.Equal(turns + 1, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Something_came_after_it_or_before_it()
    {
        // Saved since: a bare "undo that" is for Claude, the old text by its name is still there.
        var pc = new Pc(); using (var rig = pc.Rig)
        {
            await pc.Do(new Step.Type(1, "Ben"), new Step.Click(3, "Save"), new Step.Done());
            rig.Brain.Then(new Step.Done());
            await rig.Ask("undo that");
            Assert.False(pc.Restored);
            await rig.Ask("bring back the old text");
            Assert.Equal("Anna", pc.Fields[0]);
        }
        // Two fields: which one is a guess.
        pc = new Pc(); using (var rig = pc.Rig)
        {
            await pc.Do(new Step.Type(1, "Ben"), new Step.Type(2, "Oslo"), new Step.Done());
            rig.Brain.Then(new Step.Done());
            await rig.Ask("undo that");
            Assert.False(pc.Restored);
        }
        // Clicking into the field and selecting is no change.
        pc = new Pc(); using (var rig = pc.Rig)
        {
            await pc.Do(new Step.Click(1, "Name"), new Step.Key(["ctrl", "a"]), new Step.Type(1, "Ben"), new Step.Done());
            await rig.Ask("undo that");
            Assert.True(pc.Restored);
        }
        // A later request that did something else.
        pc = new Pc(); using (var rig = pc.Rig)
        {
            await pc.Do(new Step.Type(1, "Ben"), new Step.Done());
            await pc.Do(new Step.Click(3, "Save"), new Step.Done());
            rig.Brain.Then(new Step.Done());
            await rig.Ask("undo that");
            Assert.False(pc.Restored);
        }
    }

    [Fact]
    public async Task Another_window_is_in_front()
    {
        var pc = new Pc(); using var rig = pc.Rig;
        await pc.Do(new Step.Type(1, "Ben"), new Step.Done());
        rig.Pc.Screen = Form(200);
        rig.Brain.Then(new Step.Done());
        await rig.Ask("put it back");
        Assert.False(pc.Restored);
    }

    // ---- what is kept ----

    private readonly VirtualTime time = new();
    private static readonly Replaced Was = new("Anna", "Ben");
    private static void Type(OldText old, int run, int n, Replaced? was, ScreenState? on = null) =>
        old.After(run, new Step.Type(n, "Ben"), (on ?? Form()).Find(n), Effect.Small, on ?? Form(), StepResult.Did("typed") with { Was = was });

    [Fact]
    public void It_is_kept_for_a_few_minutes_and_undo_for_one()
    {
        var old = new OldText(time);
        Assert.Null(old.For("undo that", Form()));
        Type(old, 1, 1, Was);
        Assert.Equal(new Step.PutBack(Was), old.For("undo that", Form()));
        Assert.Null(old.For("undo that", null));
        time.Advance(TimeSpan.FromSeconds(61));
        Assert.Null(old.For("undo that", Form()));
        Assert.NotNull(old.For("put it back", Form()));
        time.Advance(TimeSpan.FromMinutes(4));
        Assert.Null(old.For("the old text", Form()));
    }

    [Fact]
    public void Nothing_secret_is_kept()
    {
        var old = new OldText(time);
        Type(old, 1, 4, Was); Assert.Null(old.For("the old text", Form()));
        Type(old, 2, 5, Was); Assert.Null(old.For("the old text", Form()));
        // At the cursor, which is in such a field.
        var on = Form() with { Controls = [new Control(1, "password", "Key", default, Focused: true)] };
        old.After(3, new Step.Write("Ben"), null, Effect.Small, on, StepResult.Did("wrote") with { Was = Was });
        Assert.Null(old.For("the old text", on));
        Type(old, 4, 1, Was, Form() with { Exe = "bitwarden.exe" }); Assert.Null(old.For("the old text", Form()));
        foreach (var o in new object[] { Was, StepResult.Did("x") with { Was = Was }, new Step.PutBack(Was) }) Assert.DoesNotContain("Anna", o.ToString());
    }

    [Fact]
    public void Looking_and_the_volume_change_nothing()
    {
        var old = new OldText(time);
        Type(old, 1, 1, Was);
        old.After(1, new Step.Hover(3), null, Effect.Large, Form(), StepResult.Did("ok"));
        old.After(1, new Step.Scroll(9), null, Effect.Large, Form(), StepResult.Did("ok"));
        old.After(2, new Step.Volume(30), null, Effect.None, Form(), StepResult.Did("ok"));
        Assert.NotNull(old.For("undo that", Form()));
        // A text that did not get there for sure may have got there in part.
        old.After(3, new Step.Type(1, "Cleo"), Form().Find(1), Effect.Small, Form(), StepResult.Miss("no"));
        Assert.Null(old.For("undo that", Form()));
        Assert.NotNull(old.For("the old text", Form()));
    }

    [Fact]
    public void Text_that_ended_with_Enter_may_be_sent()
    {
        var old = new OldText(time);
        old.After(1, new Step.Type(1, "Ben\n"), Form().Find(1), Effect.Large, Form(), StepResult.Did("typed") with { Was = Was });
        Assert.Null(old.For("undo that", Form()));
        Assert.NotNull(old.For("no the old text", Form()));
    }

    [Theory]
    [InlineData("put it back in the drawer")] [InlineData("put the window back")] [InlineData("read me the old text")] [InlineData("undo the last three changes")] [InlineData("go back")] [InlineData("what was the old text")]
    public void These_are_for_Claude(string words)
    {
        var recent = new RecentTalk(time);
        var old = new OldText(time);
        Type(old, 1, 1, Was);
        Assert.DoesNotContain(new Router(() => [], null, recent, time) { Old = old }.Match(words, Form())?.Steps ?? [], s => s is Step.PutBack);
    }

    // ---- hover and held clicks on their way ----

    [Fact]
    public async Task After_a_hover_Claude_sees_what_came_up()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Form();
        rig.Pc.OnStep = (s, _) => s is Step.Hover ? StepResult.Did("rested the pointer on \"Save\"", "Keeps the file on this PC") : StepResult.Did("ok");
        rig.Brain.Then(new Step.Hover(3, "Save"), new Step.Click(3, "Save")).Then(new Step.Say("It keeps the file."), new Step.Done());
        await rig.Ask("what does this button do");
        Assert.Equal([new Step.Hover(3, "Save")], rig.Pc.Steps);
        Assert.Equal(2, rig.Prompt.Turns.Count);
        Assert.Contains(rig.Prompt.Turns[1].Results, r => r.Data == "Keeps the file on this PC" && !r.Trusted);
        Assert.Contains("rested the pointer on \"Save\"", rig.FactsOf(1));
    }

    [Fact]
    public async Task A_hover_on_nothing_is_a_miss()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Hover(99, "Nowhere")).Then(new Step.Done());
        await rig.Ask("what does this button do");
        Assert.Empty(rig.Pc.Steps);
    }

    [Fact]
    public async Task Rows_chosen_with_a_key_held_are_all_clicked_in_one_answer()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Screens.Of("File Explorer", "explorer.exe", 9, "Documents", ("listitem", "a"), ("listitem", "b"), ("listitem", "c"), ("listitem", "d"));
        rig.Brain.Then(new Step.Click(1, "a"), new Step.Click(3, "c", Held: HeldKey.Ctrl), new Step.Click(4, "d", Held: HeldKey.Ctrl), new Step.Done());
        await rig.Ask("select a, c and d");
        Assert.Equal([new Step.Click(1, "a"), new Step.Click(3, "c", Held: HeldKey.Ctrl), new Step.Click(4, "d", Held: HeldKey.Ctrl)], rig.Pc.Steps);
        // After the first click the window is read again; between the others it is not.
        Assert.Equal(1, rig.Pc.Settles);
    }
}
