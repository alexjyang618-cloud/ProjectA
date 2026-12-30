using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>"Scratch that", said into the dictation key, takes back what the last dictation wrote.</summary>
public class ScratchThatTests
{
    /// <summary>A field that takes dictated words and gives them back, as the real hands do it.</summary>
    private sealed class Desk : IDisposable
    {
        public string Field = "";
        public bool Seen = true;
        public readonly Rig Rig;
        public Desk()
        {
            Rig = new Rig();
            Rig.Pc.OnStep = (step, _) =>
            {
                switch (step)
                {
                    case Step.Write w: Field += w.Text; return StepResult.Did("wrote") with { Wrote = Seen ? new Written(w.Text, 1) : null };
                    case Step.TakeBack { What: var piece }:
                        if (!Field.EndsWith(piece.Text, StringComparison.Ordinal)) return StepResult.Miss("something else is before the cursor now");
                        Field = Field[..^piece.Text.Length];
                        return StepResult.Did("took it back");
                    default: return StepResult.Did("did");
                }
            };
        }
        public async Task Dictate(string words)
        {
            Rig.Ears.Words = words;
            Rig.Keys.DownToDictate(); Rig.Keys.UpFromDictate();
            await Rig.Until(() => !Rig.Conductor.Listening, stepMs: 0);
            await Rig.Until(() => Rig.Stage.Now.Mode is Mode.Answer or Mode.Error or Mode.Hidden, stepMs: 0);
        }
        public string Line => Rig.Stage.Now.Line;
        public int Tries => Rig.Pc.Steps.Count(s => s is Step.TakeBack);
        public void Dispose() => Rig.Dispose();
    }

    [Theory]
    [InlineData("Scratch that.")]
    [InlineData("scratch that")]
    [InlineData("Delete that.")]
    [InlineData("Undo that.")]
    [InlineData("Take that back.")]
    [InlineData("Never mind.")]
    [InlineData("Nevermind.")]
    [InlineData("No, scratch that.")]
    [InlineData("Scratch that, please.")]
    public async Task The_last_piece_goes_and_nothing_is_typed_for_the_command(string words)
    {
        using var d = new Desk { Field = "My own words. " };
        await d.Dictate("Hello there.");
        Assert.Equal("My own words. Hello there.", d.Field);
        await d.Dictate(words);
        Assert.Equal(("My own words. ", Dictation.Taken, Mode.Answer), (d.Field, d.Line, d.Rig.Stage.Now.Mode));
        Assert.Single(d.Rig.Pc.Steps.OfType<Step.Write>());
    }

    [Theory]
    [InlineData("And then we should scratch that idea.")]
    [InlineData("I think we should scratch that.")]
    [InlineData("Scratch that itch.")]
    [InlineData("Delete that file.")]
    [InlineData("Never mind the gap.")]
    [InlineData("Undo that button.")]
    [InlineData("Please take that back to the shop.")]
    [InlineData("They said scratch that")]
    public async Task Longer_words_are_text(string words)
    {
        using var d = new Desk();
        await d.Dictate("Hello there.");
        await d.Dictate(words);
        Assert.Equal("Hello there." + words, d.Field);
        Assert.Equal(0, d.Tries);
    }

    /// <summary>"Undo that" means the newest thing. With the talk key it was taken for the request before the dictation.</summary>
    [Theory]
    [InlineData("Undo that.")]
    [InlineData("Take that back.")]
    [InlineData("Scratch that.")]
    public async Task With_the_talk_key_it_is_the_dictation_too_when_that_came_last(string words)
    {
        using var d = new Desk();
        await d.Rig.Ask("set a timer for 10 minutes");
        await d.Dictate("Hello there.");
        d.Rig.Speak(words);
        await d.Rig.Until(() => !d.Rig.Conductor.Listening && !d.Rig.Conductor.Busy && d.Line == Dictation.Taken, "the piece to go", 1);
        Assert.Equal("", d.Field);
        Assert.Single(d.Rig.Conductor.Timers.All);
        Assert.Empty(d.Rig.Brain.Begun);
    }

    [Fact]
    public async Task With_the_talk_key_a_request_after_the_dictation_is_the_newer_one()
    {
        using var d = new Desk();
        await d.Dictate("Hello there.");
        await d.Rig.Ask("set a timer for 10 minutes");
        d.Rig.Speak("undo that");
        await d.Rig.Until(() => d.Rig.Conductor.Timers.All.Count == 0, "the timer to go", 1);
        Assert.Equal("Hello there.", d.Field);
        Assert.Equal(0, d.Tries);
    }

    [Fact]
    public async Task Each_one_more_takes_the_piece_before()
    {
        using var d = new Desk();
        await d.Dictate("One."); await d.Dictate("Two."); await d.Dictate("Three.");
        await d.Dictate("Scratch that.");
        Assert.Equal("One.Two.", d.Field);
        await d.Dictate("Scratch that.");
        Assert.Equal("One.", d.Field);
        await d.Dictate("Four.");
        await d.Dictate("Scratch that."); await d.Dictate("Scratch that.");
        Assert.Equal("", d.Field);
        await d.Dictate("Scratch that.");
        Assert.Equal((Dictation.NotTaken, 4), (d.Line, d.Tries));
    }

    [Fact]
    public async Task What_the_owner_has_changed_since_is_left_alone()
    {
        using var d = new Desk();
        await d.Dictate("Hello there.");
        d.Field += " And more";
        await d.Dictate("Scratch that.");
        Assert.Equal(("Hello there. And more", Dictation.NotTaken, Mode.Answer), (d.Field, d.Line, d.Rig.Stage.Now.Mode));
        // With the cursor back behind it, it works after all.
        d.Field = "Hello there.";
        await d.Dictate("Scratch that.");
        Assert.Equal(("", Dictation.Taken), (d.Field, d.Line));
    }

    [Fact]
    public async Task Where_cue_cannot_see_the_text_it_says_so_and_never_takes_an_older_piece()
    {
        using var d = new Desk();
        await d.Dictate("Hello there.");
        d.Seen = false;                                                     // a terminal, or a page that draws its text
        await d.Dictate("Two.");
        await d.Dictate("Scratch that.");
        Assert.Equal(("Hello there.Two.", Dictation.NotTaken, 0), (d.Field, d.Line, d.Tries));
        await d.Dictate("Never mind.");
        Assert.Equal(("Hello there.Two.", 0), (d.Field, d.Tries));
    }

    [Theory]
    [InlineData("the cursor is in a password field. Only the owner types passwords")]
    [InlineData("Photos did not take the text")]
    public async Task After_words_that_did_not_go_in_there_is_nothing_to_take_back(string why)
    {
        using var d = new Desk();
        await d.Dictate("Hello there.");
        var works = d.Rig.Pc.OnStep;
        d.Rig.Pc.OnStep = (step, _) => step is Step.Write ? StepResult.Miss(why) : StepResult.Did("copied");
        await d.Dictate("Hunter two.");
        d.Rig.Pc.OnStep = works;
        await d.Dictate("Scratch that.");
        Assert.Equal(("Hello there.", 0), (d.Field, d.Tries));
    }

    [Fact]
    public async Task After_five_minutes_and_after_forgetting_it_is_gone()
    {
        using var d = new Desk();
        await d.Dictate("Hello there.");
        d.Rig.Time.Advance(TimeSpan.FromMinutes(5));
        await d.Dictate("Scratch that.");
        Assert.Equal(("Hello there.", Dictation.NothingToTake, 0), (d.Field, d.Line, d.Tries));

        await d.Dictate("Two.");
        d.Rig.Speak("forget what you did");
        await d.Rig.Until(() => d.Line.StartsWith("Okay, I forgot", StringComparison.Ordinal));
        await d.Dictate("Scratch that.");
        Assert.Equal(("Hello there.Two.", Dictation.NothingToTake, 0), (d.Field, d.Line, d.Tries));
    }

    /// <summary>It is what people write to each other, too.</summary>
    [Fact]
    public async Task Never_mind_is_text_when_nothing_was_dictated()
    {
        using var d = new Desk();
        await d.Dictate("Never mind.");
        Assert.Equal("Never mind.", d.Field);
    }

    [Fact]
    public async Task Said_right_behind_a_dictation_that_is_still_being_written_it_waits_for_it()
    {
        using var d = new Desk();
        var hold = d.Rig.Pc.Hold = new();
        d.Rig.Ears.Words = "Hello there.";
        d.Rig.Keys.DownToDictate(); d.Rig.Keys.UpFromDictate();
        await d.Rig.Until(() => d.Rig.Pc.Started.Count == 1, stepMs: 0);
        d.Rig.Ears.Words = "Never mind.";
        d.Rig.Keys.DownToDictate(); d.Rig.Keys.UpFromDictate();
        await d.Rig.Conductor.SettledAsync();
        d.Rig.Pc.Hold = null;
        hold.SetResult();
        await d.Rig.Until(() => d.Line == Dictation.Taken, stepMs: 0);
        Assert.Equal("", d.Field);
    }

    [Fact]
    public async Task Hands_that_hang_are_given_up_and_it_is_not_tried_again()
    {
        using var d = new Desk();
        await d.Dictate("Hello there.");
        d.Rig.Pc.Hold = new(); d.Rig.Pc.Deaf = true;
        d.Rig.Ears.Words = "Scratch that.";
        d.Rig.Keys.DownToDictate(); d.Rig.Keys.UpFromDictate();
        await d.Rig.Until(() => d.Line == Dictation.NotTaken, "the limit", 200);
        Assert.False(d.Rig.Keys.Acting);
        d.Rig.Pc.Hold = null; d.Rig.Pc.Deaf = false;
        await d.Dictate("Scratch that.");
        Assert.Equal(Dictation.NothingToTake, d.Line);
    }

    [Fact]
    public void The_words_are_in_no_text_that_could_get_into_a_log()
    {
        var piece = new Written("Anna is ill", 1);
        foreach (var o in new object[] { piece, new Step.TakeBack(piece), StepResult.Did("x") with { Wrote = piece } }) Assert.DoesNotContain("Anna", o.ToString());
    }

    // ---- finding the piece before the cursor ----

    /// <summary>A program tells characters in its own way: here a line break is two letters and one step of the cursor, and so is an emoji.</summary>
    private static Func<int, string?> Program(string all) => count =>
    {
        var steps = System.Text.RegularExpressions.Regex.Matches(all, @"\r\n|[\uD800-\uDBFF][\uDC00-\uDFFF]|[\s\S]").Select(m => m.Value).ToList();
        return string.Concat(steps.TakeLast(count));
    };

    [Theory]
    [InlineData("Dear Sam. Hello there.", " Hello there.", 13)]
    [InlineData("Hello there.", "Hello there.", 12)]
    [InlineData("Milk\r\nEggs\r\nBread", "Eggs\nBread", 10)]
    [InlineData("Milk\rEggs\r", "Eggs\n", 5)]
    [InlineData("One 😀😀 two", "😀😀 two", 6)]
    [InlineData("a\u00a0b", " b", 2)]
    public void The_piece_is_found_however_the_program_counts(string field, string wrote, int steps) => Assert.Equal(steps, FieldText.Reach(wrote, Program(field)));

    [Theory]
    [InlineData("Hello there. ", "Hello there.")]                          // a space more
    [InlineData("Hello there", "Hello there.")]
    [InlineData("Hello there.)", "Hello there.")]                          // the editor closed a bracket
    [InlineData("Hello their.", "Hello there.")]
    [InlineData("hello there.", "Hello there.")]
    [InlineData("there.", "Hello there.")]
    [InlineData("", "Hello there.")]
    [InlineData("Hello there.\r\n", "Hello there.")]
    [InlineData("Hello there.", "Hello there.\n")]
    [InlineData("x", "")]
    public void Anything_else_is_left_alone(string field, string wrote) => Assert.Null(FieldText.Reach(wrote, Program(field)));

    [Fact]
    public void A_program_that_does_not_say_is_left_alone() => Assert.Null(FieldText.Reach("Hello", _ => null));
}
