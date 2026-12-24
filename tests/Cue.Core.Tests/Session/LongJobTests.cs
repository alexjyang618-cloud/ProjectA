using System.Collections.Concurrent;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>A list from one window goes into a form in another, item by item. As long as it gets on it is not stopped, and when nothing gets on it is.</summary>
public class LongJobTests
{
    private static readonly Step Look = new Step.Look();
    private static BrainException Busy => new(BrainState.Broken, "Claude is overloaded right now.");

    private static void AllIn(FormPc form) => Assert.Equal(form.Names, form.Saved);

    // ---- jobs that are well ----

    [Fact]
    public async Task Sixty_records_of_two_turns_each_are_finished()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 60);
        var (i, half) = (0, false);
        rig.Brain.Always = _ =>
        {
            if (i == 60) return [new Step.Done()];
            half = !half;
            return half ? [.. form.Fill(i), FormPc.Active, FormPc.Country, Look] : [FormPc.Germany, FormPc.Save, .. i++ >= 0 ? new[] { Look } : []];
        };
        await rig.Ask(FormPc.Ask);
        AllIn(form);
        Assert.Equal(121, rig.Prompt.Turns.Count);
        Assert.Equal([Tier.Quick], rig.Brain.Begun);
        Assert.NotEqual(Mode.Error, rig.Stage.Now.Mode);
    }

    [Theory]
    [InlineData(Tier.Quick)]
    [InlineData(Tier.Smart)]
    public async Task The_same_first_click_on_every_empty_form_is_no_circle(Tier start)
    {
        using var rig = new Rig();
        rig.Policy.First = _ => start;
        var form = new FormPc(rig, 60);
        var (i, half) = (0, false);
        rig.Brain.Always = _ =>
        {
            if (i == 60) return [new Step.Done()];
            half = !half;
            return half ? [FormPc.Country, Look] : [FormPc.Germany, .. form.Enter(i++)];
        };
        await rig.Ask(FormPc.Ask);
        AllIn(form);
        Assert.Equal([start], rig.Brain.Begun);
        Assert.DoesNotContain(rig.Prompt.Turns.SelectMany(t => t.Done), f => f.Contains("did the same steps"));
    }

    [Fact]
    public async Task Going_back_to_the_list_for_every_item_is_no_circle()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 60, onList: true);
        var i = 0;
        rig.Brain.Always = _ => i == 60 ? [new Step.Done()] : form.OnList ? [new Step.Focus(2), Look] : [new Step.Type(1, form.Names[i++]), FormPc.Save, new Step.Focus(2), new Step.Read()];
        await rig.Ask(FormPc.Ask);
        AllIn(form);
        Assert.Equal([Tier.Quick], rig.Brain.Begun);
    }

    [Fact]
    public async Task Waiting_for_every_item_to_be_saved_is_no_standing_still()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 60) { Slow = true };
        var i = 0;
        rig.Brain.Always = _ =>
        {
            if (form.Saving) { form.Saving = false; form.Draw(); return [new Step.Wait(2)]; }
            return i == 60 ? [new Step.Done()] : form.Enter(i++);
        };
        await rig.Ask(FormPc.Ask, 250, 30);
        AllIn(form);
        Assert.Equal([Tier.Quick], rig.Brain.Begun);
    }

    [Fact]
    public async Task Two_items_with_the_same_data_only_bring_a_hint_and_the_text_of_the_page()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 1);
        var i = 0;
        rig.Brain.Always = _ => i++ < 3 ? form.Enter(0) : [new Step.Done()];
        await rig.Ask(FormPc.Ask);
        Assert.Equal(3, form.Saved.Count);
        Assert.Equal([Tier.Quick], rig.Brain.Begun);
        var told = Assert.Single(rig.Prompt.Turns, t => t.Done.Any(f => f.StartsWith("you did the same steps on this same screen before: if this is a new item go on")));
        Assert.NotNull(told.Screen.Text);
    }

    [Fact]
    public async Task Answers_that_break_off_now_and_then_are_survived()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var (i, asked) = (0, 0);
        rig.Brain.Always = _ => ++asked switch { 5 or 25 => [Busy], 15 => [new Step.Type(2, "half"), Busy], _ => i == 40 ? [new Step.Done()] : form.Enter(i++) };
        await rig.Ask(FormPc.Ask, 50);
        AllIn(form);
        Assert.Equal(4, rig.Brain.Begun.Count);
        Assert.Contains(rig.Stage.Shows, s => s.Line == Runner.TryingLine);
    }

    [Fact]
    public async Task Claude_is_asked_three_more_times_and_then_the_job_can_go_on_later()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var (i, asked) = (0, 0);
        List<DateTime> tries = [];
        rig.Brain.Always = _ => { if (++asked <= 5) return form.Enter(i++); tries.Add(rig.Time.Now); return [Busy]; };
        // More than a minute on the pretend clock: three seconds here, and the real limit only ends a test that hangs.
        await rig.Ask(FormPc.Ask, 100, 90);
        Assert.Equal(4, tries.Count);
        Assert.InRange((tries[1] - tries[0]).TotalSeconds, 5, 14);
        Assert.InRange((tries[2] - tries[1]).TotalSeconds, 15, 40);
        Assert.InRange((tries[3] - tries[2]).TotalSeconds, 45, 90);
        Assert.Equal("I entered 5 and stopped. Claude is overloaded right now. Then say “keep going” and I go on.", rig.Stage.Now.Line);
        Assert.StartsWith("paused: ", rig.Conductor.Recent.All.Single().Outcome.Split("; ")[^1]);
    }

    [Fact]
    public async Task Esc_ends_the_wait_for_claude()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var i = 0;
        rig.Brain.Always = _ => i < 3 ? form.Enter(i++) : [Busy];
        rig.Speak(FormPc.Ask);
        await rig.Until(() => rig.Stage.Now.Line == Runner.TryingLine);
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 0);
    }

    [Theory]
    [InlineData(BrainState.LimitReached, "You have reached your limit. It resets at 14:30.")]
    [InlineData(BrainState.SignedOut, "Claude Code is signed out.")]
    public async Task A_limit_in_the_middle_pauses_the_job(BrainState state, string message)
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var i = 0;
        rig.Brain.Always = _ => i < 7 ? form.Enter(i++) : [new BrainException(state, message)];
        await rig.Ask(FormPc.Ask);
        // A pause is no mistake: it waits for the owner, and says so longer than an answer stays.
        Assert.Equal((Mode.Answer, $"I entered 7 and stopped. {message} Then say “keep going” and I go on.", TimeSpan.FromMinutes(3)), (rig.Stage.Now.Mode, rig.Stage.Now.Line, rig.Stage.Now.Stay));
        Assert.Single(rig.Brain.Begun);
        // The next day's limit is there, or the owner has signed in: everything that was entered is known.
        var left = rig.Conductor.Recent.Unfinished()!;
        Assert.Equal((Ending.Paused, 7), (left.Ending, left.Lines.Count));
        rig.Brain.Always = _ => i < 9 ? form.Enter(i++) : [new Step.Done()];
        rig.Speak("keep going");
        await rig.Until(() => form.Saved.Count == 9 && !rig.Conductor.Busy);
        Assert.Equal(7, rig.Prompt.Turns.First(t => t.Works.Count > 0).Entered.Count);
        Assert.Equal((FormPc.Ask, Ending.Done, 9), (rig.Conductor.Recent.Last()!.Request, rig.Conductor.Recent.Last()!.Ending, rig.Conductor.Recent.Last()!.Lines.Count));
        Assert.Null(rig.Conductor.Recent.Unfinished());
    }

    [Fact]
    public async Task Refusals_here_and_there_are_survived_and_five_are_not()
    {
        async Task<(Rig, FormPc)> Play(params int[] refused)
        {
            var rig = new Rig();
            var form = new FormPc(rig, 30);
            rig.Safety.Rule = (s, _, _) => s is Step.Type t && refused.Any(r => t.Text == FormPc.Name(r)) ? new(Ruling.Refuse, "I do not type that.") : Verdict.Allow;
            var i = 0;
            rig.Brain.Always = _ => i == 30 ? [new Step.Done()] : form.Enter(i++);
            await rig.Ask(FormPc.Ask);
            return (rig, form);
        }
        var (few, some) = await Play(7, 14);
        using (few) { Assert.Equal(28, some.Saved.Count); Assert.NotEqual(Mode.Error, few.Stage.Now.Mode); }
        var (many, most) = await Play(3, 6, 9, 12, 15, 18);
        using (many) { Assert.Equal(10, most.Saved.Count); Assert.Equal("I entered 10 and stopped. I do not type that.", many.Stage.Now.Line); }
        var (two, _) = await Play(4, 5);
        using (two) Assert.Equal("I entered 3 and stopped. I do not type that.", two.Stage.Now.Line);
    }

    [Fact]
    public async Task Each_item_may_bring_a_picture_up_to_sixty()
    {
        async Task<int> Taken(int people)
        {
            using var rig = new Rig();
            var form = new FormPc(rig, people);
            var i = 0;
            rig.Brain.Always = _ => i == people ? [new Step.Done()] : [.. form.Fill(i++), FormPc.Save, new Step.See()];
            await rig.Ask(FormPc.Ask);
            AllIn(form);
            return rig.Pc.Pictures;
        }
        Assert.Equal(20, await Taken(20));
        Assert.Equal(Limits.AllPictures, await Taken(70));
    }

    [Fact]
    public async Task An_old_miss_is_not_the_reason_for_a_later_stop()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var (i, asked) = (0, 0);
        rig.Brain.Always = _ => ++asked == 3 ? [new Step.Click(99, "Nothing"), Look] : i < 9 ? form.Enter(i++) : [new Step.Scroll(asked), Look];
        await rig.Ask(FormPc.Ask);
        Assert.Equal((Mode.Error, "I entered 9, then got stuck, so I stopped."), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        Assert.Equal(10 + Limits.Turns, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task A_field_that_fails_beside_others_that_work_is_no_reason_for_a_stronger_model()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 20);
        var i = 0;
        rig.Brain.Always = _ => i == 20 ? [new Step.Done()] : i % 2 == 0 ? [.. form.Fill(i++), new Step.Click(99, "Nothing")] : form.Enter(i++);
        await rig.Ask(FormPc.Ask);
        Assert.Equal(10, form.Saved.Count);
        Assert.Equal([Tier.Quick], rig.Brain.Begun);
    }

    /// <summary>Every page of a list is a turn. New rows are getting on, the same ones again are not.</summary>
    [Theory]
    [InlineData(60, 61)] [InlineData(5, 5 + Limits.Turns)]
    public async Task A_long_list_may_be_read_to_its_end(int screens, int turns)
    {
        using var rig = new Rig();
        var at = 0;
        ScreenState Part() => Screens.Of("Excel", "excel.exe", 1, "people.xlsx") with { ScrolledTo = 100.0 * at / screens, MoreAbove = at > 0, MoreBelow = at < screens, Text = string.Join('\n', Enumerable.Range(at * 5, 7).Select(n => $"row {n} Person {n}")) };
        rig.Pc.Screen = Part();
        // At the end it goes up and down between the last two.
        rig.Pc.OnStep = (s, _) => { at = at < screens ? at + 1 : at - 1; rig.Pc.Screen = Part(); return StepResult.Did("scrolled"); };
        var n = 0;
        rig.Brain.Always = _ => ++n > 60 ? [new Step.Say("Done."), new Step.Done()] : [new Step.Scroll(n), new Step.Read()];
        await rig.Ask("read all of this list and say who is in it");
        Assert.InRange(rig.Prompt.Turns.Count, turns - 2, turns + 2);
        Assert.Equal(screens == 60 ? Mode.Answer : Mode.Error, rig.Stage.Now.Mode);
    }

    // ---- jobs that are not ----

    [Fact]
    public async Task The_same_record_tried_again_and_again_is_no_progress()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var i = 0;
        // The page looks a little different every time, so it is no circle either.
        rig.Brain.Always = _ => { form.Clock++; form.Draw(); return form.Enter(Math.Min(i++, 11)); };
        await rig.Ask(FormPc.Ask);
        Assert.Equal("I entered 12 (some more than once), then got stuck, so I stopped.", rig.Stage.Now.Line);
        Assert.Equal(12 + Limits.Turns, rig.Prompt.Turns.Count);
        Assert.StartsWith("failed: ", rig.Conductor.Recent.All.Single().Outcome.Split("; ")[^1]);
    }

    [Fact]
    public async Task The_same_record_on_the_same_empty_form_is_a_circle()
    {
        using var rig = new Rig();
        rig.Policy.Top = Tier.Quick;
        var form = new FormPc(rig, 40);
        var i = 0;
        rig.Brain.Always = _ => form.Enter(Math.Min(i++, 4));
        await rig.Ask(FormPc.Ask);
        Assert.Equal("I entered 5 (some more than once), then got stuck, so I stopped.", rig.Stage.Now.Line);
        Assert.Equal(9, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Ever_new_items_end_after_eight_hundred_turns()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 900);
        var n = 0;
        rig.Brain.Always = _ => form.Enter(n++);
        await rig.Ask(FormPc.Ask, realSeconds: 60);
        Assert.Equal(Limits.AllTurns, rig.Prompt.Turns.Count);
        Assert.StartsWith("I entered 800 and stopped", rig.Stage.Now.Line);
        Assert.EndsWith("because this took very many steps. Say “keep going” and I go on.", rig.Stage.Now.Line);
        Assert.StartsWith("paused: ", rig.Conductor.Recent.All.Single().Outcome.Split("; ")[^1]);
    }

    [Fact]
    public async Task A_job_that_gets_on_has_an_hour()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 500);
        var i = 0;
        var start = rig.Time.Now;
        rig.Brain.Always = _ => { rig.Time.Advance(TimeSpan.FromSeconds(25)); return form.Enter(i++); };
        await rig.Ask(FormPc.Ask);
        Assert.InRange((rig.Time.Now - start).TotalMinutes, 59.9, 62);
        Assert.Contains(rig.Stage.Shows, s => s.Line == $"I entered {form.Saved.Count} and stopped, because this took an hour. Say “keep going” and I go on.");
        Assert.InRange(form.Saved.Count, 140, 144);
        Assert.StartsWith("paused: ", rig.Conductor.Recent.All.Single().Outcome.Split("; ")[^1]);
    }

    [Fact]
    public async Task Without_progress_six_minutes_are_the_most_also_in_the_middle_of_a_job()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var i = 0;
        rig.Brain.Always = _ => { rig.Time.Advance(TimeSpan.FromSeconds(25)); return i < 10 ? form.Enter(i++) : [new Step.Scroll(++i), Look]; };
        await rig.Ask(FormPc.Ask);
        Assert.Contains(rig.Stage.Shows, s => s.Line == "I entered 10, then got stuck, so I stopped.");
        Assert.InRange(rig.Prompt.Turns.Count, 23, 26);
    }

    [Fact]
    public async Task The_owners_time_for_a_question_counts_neither_for_the_six_minutes_nor_for_the_hour()
    {
        using var rig = new Rig();
        // 53 minutes of entering, and 5 in which it looks for something, with the question in the middle of them.
        var form = new FormPc(rig, 128);
        var (i, lost) = (0, 0);
        rig.Brain.Always = _ =>
        {
            if (i == 128) return [new Step.Done()];
            rig.Time.Advance(TimeSpan.FromSeconds(25));
            if (i == 20 && lost++ < 12) return lost == 10 ? [new Step.Ask("Which one?")] : [new Step.Scroll(lost), Look];
            return form.Enter(i++);
        };
        rig.Speak(FormPc.Ask);
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        // Almost as long as a question may stay open.
        rig.Time.Advance(TimeSpan.FromMinutes(2.9));
        rig.Stage.Answer.SetResult("the first");
        await rig.Until(() => !rig.Conductor.Busy);
        AllIn(form);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ever_another_text_in_one_field_is_no_job(bool save)
    {
        using var rig = new Rig();
        var n = 0;
        rig.Brain.Always = _ => save ? [new Step.Type(2, "ref " + ++n), new Step.Click(1, "Save"), Look] : [new Step.Type(2, "10:0" + ++n), new Step.Click(99, "Nothing")];
        await rig.Ask("put the time in and save it once");
        Assert.InRange(rig.Prompt.Turns.Count, 2, Limits.Turns + 2);
        Assert.Equal(Mode.Error, rig.Stage.Now.Mode);
        // Failing every time, it gets a stronger model as soon as any other request.
        if (!save) { Assert.Contains(Tier.Smart, rig.Brain.Begun); Assert.InRange(rig.Prompt.Turns.Count, 2, 10); }
    }

    // ---- one yes for the Submit of a job ----

    private static FormPc Submitting(Rig rig, int people)
    {
        rig.Safety.Real = new();
        var form = new FormPc(rig, people) { Button = "Submit" };
        form.Draw();
        var i = 0;
        rig.Brain.Always = _ => i == people ? [new Step.Done()] : [.. form.Fill(i++), form.Press, Look];
        return form;
    }

    [Fact]
    public async Task Twelve_records_with_a_submit_button_are_one_question()
    {
        using var rig = new Rig();
        var form = Submitting(rig, 12);
        rig.Stage.Yes.TrySetResult(true);
        await rig.Ask(FormPc.Ask);
        AllIn(form);
        Assert.Equal("Click “Submit” in crm.example-app.io? I won't ask again for this button during this job.", Assert.Single(rig.Stage.Questions));
        Assert.Contains("Name: " + form.Names[0], rig.Stage.Details.Single());
    }

    [Fact]
    public async Task A_no_to_submit_ends_the_job_with_nothing_saved()
    {
        using var rig = new Rig();
        var form = Submitting(rig, 12);
        rig.Stage.Yes.TrySetResult(false);
        await rig.Ask(FormPc.Ask);
        Assert.Empty(form.Saved);
        Assert.Single(rig.Stage.Questions);
        Assert.Single(rig.Prompt.Turns);
    }

    /// <summary>The yes is over with the request: a job that goes on after a stop asks again, once, and so does "now do the rest".</summary>
    [Theory]
    [InlineData(true, "keep going")] [InlineData(false, "now do the rest")]
    public async Task What_goes_on_later_asks_once_more(bool breaks, string next)
    {
        using var rig = new Rig();
        var form = Submitting(rig, 6);
        rig.Stage.Yes.TrySetResult(true);
        var (i, stop) = (0, true);
        rig.Brain.Always = _ => i == 3 && stop || i == 6 ? (stop = false) || breaks && i == 3 ? [new BrainException(BrainState.SignedOut, "Sign in to Claude first.")] : [new Step.Done()] : [.. form.Fill(i++), form.Press, Look];
        await rig.Ask(FormPc.Ask);
        Assert.Equal((3, 1), (form.Saved.Count, rig.Stage.Questions.Count));
        rig.Speak(next);
        await rig.Until(() => !rig.Conductor.Busy && form.Saved.Count == 6);
        AllIn(form);
        Assert.Equal(2, rig.Stage.Questions.Count);
        Assert.All(rig.Stage.Questions, q => Assert.EndsWith(Cue.Core.Language.Safety.Once, q));
    }

    [Fact]
    public async Task A_question_about_submit_that_nobody_answers_is_asked_again_when_the_job_goes_on()
    {
        using var rig = new Rig();
        var form = Submitting(rig, 3);
        rig.Speak(FormPc.Ask);
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 2000);
        Assert.Empty(form.Saved);
        Assert.Contains("Nobody answered", rig.Stage.Now.Line);
        rig.Stage.Yes.SetResult(true);
        var i = 0;
        rig.Brain.Always = _ => i == 3 ? [new Step.Done()] : [.. form.Fill(i++), form.Press, Look];
        rig.Speak("keep going");
        await rig.Until(() => !rig.Conductor.Busy && form.Saved.Count == 3);
        AllIn(form);
        // The one between them is about the site: what was typed before the stop counts as text from somewhere else by now.
        Assert.Equal(["Click “Submit” in", "Put text from", "Click “Submit” in"], rig.Stage.Questions.Select(q => string.Join(' ', q.Split(' ').Take(3))));
    }

    /// <summary>The form keeps what it did not take. Claude mends one field and submits again: that is something new. Submitting it as it is, is not.</summary>
    [Fact]
    public async Task Submitting_the_same_form_twice_is_asked_about()
    {
        using var rig = new Rig();
        var form = Submitting(rig, 2);
        rig.Stage.Yes.TrySetResult(true);
        var turn = 0;
        rig.Brain.Always = _ => turn++ switch
        {
            0 => [.. form.Fill(0), form.Press, Look],
            1 => [new Step.Type(2, "right@x.org"), form.Press, Look],
            2 => [form.Press, Look],
            _ => [new Step.Done()],
        };
        await rig.Ask(FormPc.Ask);
        Assert.Equal((3, 2), (form.Saved.Count, rig.Stage.Questions.Count));
    }

    /// <summary>Something covers the button for a moment, at the first record or in the middle: the promise holds. A click nobody answered may have arrived.</summary>
    [Theory]
    [InlineData(1, "something covers it", 1)] [InlineData(4, "something covers it", 1)] [InlineData(4, "Chrome did not react, so I stopped waiting for it", 2)]
    public async Task A_submit_that_missed_is_no_second_question(int at, string why, int questions)
    {
        using var rig = new Rig();
        var form = Submitting(rig, 12);
        rig.Stage.Yes.TrySetResult(true);
        var (i, clicks, again) = (0, 0, false);
        var real = rig.Pc.OnStep!;
        rig.Pc.OnStep = (step, on) => step is Step.Click { N: 5 } && ++clicks == at ? StepResult.Miss(why) : real(step, on);
        rig.Brain.Always = _ =>
        {
            if (clicks == at && !again) { again = true; return [form.Press, Look]; }
            return i == 12 ? [new Step.Done()] : [.. form.Fill(i++), form.Press, Look];
        };
        await rig.Ask(FormPc.Ask);
        AllIn(form);
        Assert.Equal(questions, rig.Stage.Questions.Count);
        Assert.Single(rig.Stage.Questions, q => q.EndsWith(Cue.Core.Language.Safety.Once, StringComparison.Ordinal));
    }

    // ---- items without a name of their own ----

    /// <summary>Four people, five days, three shifts: no value is new after the tenth item, and every item is.</summary>
    [Theory]
    [InlineData(1, 0)] [InlineData(2, 0)] [InlineData(1, 5_000)] [InlineData(2, 5_000)]
    public async Task A_roster_of_shifts_is_entered_whole_and_nothing_twice(int turnsForOne, int size)
    {
        using var rig = new Rig();
        var values = new string[4];
        List<string> saved = [];
        ScreenState Draw() => Screens.Of("Google Chrome", "chrome.exe", 5, "Shifts", ("field", "Person"), ("field", "Day"), ("field", "Shift"), ("button", "Save")) is var s ? s with { Controls = [.. s.Controls.Select(c => c.IsField ? c with { Value = values[c.N] ?? "" } : c)] } : s;
        rig.Pc.Screen = Draw();
        rig.Pc.OnStep = (step, _) =>
        {
            if (step is Step.Type { N: { } n } t) values[n] = t.Text;
            // The day stays for the next one, as many forms do it.
            if (step is Step.Click) { saved.Add(string.Join(",", values)); values[1] = values[3] = ""; }
            rig.Pc.Screen = Draw();
            return StepResult.Did("ok");
        };
        if (size > 0) rig.Brain.Size = k => k * size;
        var (i, half) = (0, false);
        rig.Brain.Always = t =>
        {
            if (t.First && t.Entered.Count > 0) (i, half) = (t.Entered.Count(l => char.IsAsciiDigit(l[0])), false);
            if (i == 60) return [new Step.Done()];
            Step[] fill = [new Step.Type(1, "P" + i % 4), new Step.Type(2, "D" + i / 4 % 5), new Step.Type(3, "S" + i / 20)], save = [new Step.Click(4, "Save"), Look];
            if (turnsForOne == 2 && !half) { half = true; return [.. fill, Look]; }
            (i, half) = (i + 1, false);
            return turnsForOne == 2 ? save : [.. fill, .. save];
        };
        await rig.Ask("enter all shifts");
        Assert.Equal((60, 60), (saved.Count, saved.Distinct().Count()));
        Assert.Equal("Done. 60 entered.", rig.Stage.Now.Line);
        Assert.Equal(size > 0, rig.Brain.Begun.Count > 2);
        Assert.All(rig.Brain.Begun, b => Assert.Equal(Tier.Quick, b));
    }

    // ---- is it saved? ----

    /// <summary>Five records in one answer, on a page that empties its form after a second.</summary>
    [Theory]
    [InlineData(0)] [InlineData(300)] [InlineData(1_200)]
    public async Task A_form_that_is_emptied_late_is_waited_for(int ms)
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 20) { Late = TimeSpan.FromMilliseconds(ms) };
        var i = 0;
        rig.Brain.Always = _ => i == 20 ? [new Step.Done()] : [.. Enumerable.Range(0, 5).SelectMany(_ => (Step[])[.. form.Fill(i++), FormPc.Save]), Look];
        // Twenty items on a slow page are half a minute on the pretend clock. The limit in real seconds only ends a test that hangs:
        // on a slow machine this one needed more than the usual ten.
        await rig.Ask(FormPc.Ask, ms >= 1_000 ? 100 : 20, 90);
        Assert.Equal(Enumerable.Range(0, 20).Select(n => $"{form.Names[n]},p{n}@x.org"), form.Full);
        Assert.Equal(5, rig.Prompt.Turns.Count);
        Assert.Equal("Done. 20 entered.", rig.Stage.Now.Line);
    }

    [Theory]
    [InlineData(0)] [InlineData(3)]
    public async Task What_the_form_does_not_take_is_not_written_over_and_not_counted(int bad)
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 6);
        form.Refuses = v => v.GetValueOrDefault(2, "").StartsWith($"p{bad}@");
        var (i, corrected) = (0, false);
        rig.Brain.Always = t =>
        {
            if (t.Done.Any(f => f.Contains("still shows the last item"))) { corrected = true; i = bad + 1; return [new Step.Type(2, "right@x.org"), FormPc.Save, Look]; }
            return i == 6 ? [new Step.Done()] : [.. Enumerable.Range(0, Math.Min(3, 6 - i)).SelectMany(_ => (Step[])[.. form.Fill(i++), FormPc.Save]), Look];
        };
        await rig.Ask(FormPc.Ask, 50);
        Assert.True(corrected);
        Assert.Equal(form.Names, form.Saved);
        Assert.Contains(form.Names[bad] + ",right@x.org", form.Full);
        Assert.Equal([Tier.Quick], rig.Brain.Begun);
        Assert.Equal("Done. 6 entered.", rig.Stage.Now.Line);
        // The words of the page came along: they say what is wrong.
        Assert.NotNull(rig.Prompt.Turns.First(t => t.Done.Any(f => f.Contains("still shows the last item"))).Screen.Text);
    }

    [Fact]
    public async Task Done_with_the_last_one_still_in_the_form_is_doubted_and_then_told()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 5);
        form.Refuses = v => v.GetValueOrDefault(1, "") == form.Names[4];
        var i = 0;
        rig.Brain.Always = _ => i < 4 ? form.Enter(i++) : [.. form.Fill(4), FormPc.Save, new Step.Done()];
        await rig.Ask(FormPc.Ask, 50);
        Assert.Contains(rig.Prompt.Turns, t => t.Done.Any(f => f.StartsWith("the form still shows the last item")));
        Assert.Equal("I entered 4. The form still shows the last one, so check that it is saved.", rig.Stage.Now.Line);
    }

    /// <summary>
    /// The page of tests/live/server.py. "Save and add another" sends the record and empties the form when the server has answered, "Save"
    /// goes to another address then. Blind: like many real fields these do not say that they are empty, and only the drop-downs show it.
    /// </summary>
    private sealed class LivePage
    {
        private readonly Rig rig;
        private readonly bool blind, shifts;
        private readonly string[] values = ["", "", "", "", ""];
        private (DateTime At, bool Leaves)? answer;
        private bool left;
        public readonly List<string> Saved = [];

        public LivePage(Rig rig, bool blind, bool shifts)
        {
            (this.rig, this.blind, this.shifts) = (rig, blind, shifts);
            rig.Pc.OnStep = Do;
            rig.Pc.OnRead = () =>
            {
                if (answer is not { } a || a.At > rig.Time.Now) return;
                (answer, left) = (null, a.Leaves);
                Array.Fill(values, "");
                Draw();
            };
            Draw();
        }

        private Control Field(int n, string label) => new(n, "field", label, new Box(10, 20 * n, 80, 18), null, blind && values[n].Length == 0 ? null : values[n]);
        private Control List(int n, string label) => new(n, "popup", label, new Box(10, 20 * n, 80, 18), null, values[n].Length == 0 ? "Choose..." : values[n]);
        private void Draw() => rig.Pc.Screen = new ScreenState
        {
            App = "Microsoft Edge", Exe = "msedge.exe", Handle = 2, Title = left ? "Saved" : "New", Url = "http://127.0.0.1:8765/" + (left ? "saved" : "new"),
            Controls = left ? [new(1, "link", "Add another", default), new(2, "link", "Everybody", default)]
                : [shifts ? List(1, "Person") : Field(1, "Full name"), shifts ? List(2, "Day") : Field(2, "Work email"), List(3, shifts ? "Shift" : "Office"), Field(4, "Notes"), new(5, "button", "Save and add another", default), new(6, "button", "Save", default)],
        };

        private StepResult Do(Step step, ScreenState on)
        {
            if (step is Step.Type { N: { } n } t) values[n] = t.Text;
            if (step is Step.Pick p) values[p.N] = p.Option;
            if (step is Step.Click c) { Saved.Add(string.Join("|", values[1..])); answer = (rig.Time.Now + TimeSpan.FromMilliseconds(150), c.N == 6); }
            Draw();
            return StepResult.Did("ok");
        }

        public Step[] Enter(int k, bool last) => shifts
            ? [new Step.Pick(1, "Person " + k % 4), new Step.Pick(2, "Day " + k / 12), new Step.Pick(3, "Shift " + k / 4 % 3), .. k % 7 == 2 ? new Step[] { new Step.Type(4, "Front desk") } : [], new Step.Click(last ? 6 : 5, last ? "Save" : "Save and add another")]
            : [new Step.Type(1, "Person " + k), new Step.Type(2, $"p{k}@x.org"), new Step.Pick(3, "Office " + k % 3), new Step.Click(last ? 6 : 5, last ? "Save" : "Save and add another")];
    }

    [Theory]
    [InlineData(false, false, true)] [InlineData(false, false, false)] [InlineData(false, true, true)] [InlineData(false, true, false)]
    [InlineData(true, false, true)] [InlineData(true, false, false)] [InlineData(true, true, true)] [InlineData(true, true, false)]
    public async Task When_claude_says_nothing_the_owner_reads_how_many_are_in(bool shifts, bool blind, bool leaves)
    {
        using var rig = new Rig();
        var page = new LivePage(rig, blind, shifts);
        const int all = 36;
        rig.Brain.Then([.. Enumerable.Range(0, 20).SelectMany(k => page.Enter(k, false)), Look]).Then([.. Enumerable.Range(20, 16).SelectMany(k => page.Enter(k, leaves && k == all - 1)), new Step.Done()]);
        rig.Brain.Then(new Step.Done());
        await rig.Ask("put everyone on this list into the form", 20);
        Assert.Equal((all, all), (page.Saved.Count, page.Saved.Distinct().Count()));
        Assert.Equal("Done. 36 entered.", rig.Stage.Now.Line);
    }

    /// <summary>From a run on a real page: twelve were saved, and Claude said thirteen. Also in the same answer as the last Save.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task A_wrong_count_is_neither_spoken_nor_kept(bool sameAnswer)
    {
        using var rig = new Rig();
        rig.Settings = new Settings { Speak = "always" };
        var page = new LivePage(rig, false, false);
        Step wrong = new Step.Say("All 13 people from the roster are saved in the new hire form.");
        Step[] all = [.. Enumerable.Range(0, 12).SelectMany(k => page.Enter(k, k == 11))];
        if (sameAnswer) rig.Brain.Then([.. all, wrong, new Step.Done()]); else rig.Brain.Then([.. all, Look]).Then(wrong, new Step.Done());
        await rig.Ask("put everyone on this list into the form", 20);
        Assert.Equal("Done. 12 entered.", rig.Stage.Now.Line);
        Assert.Equal(["Done. 12 entered."], rig.Stage.Said);
        Assert.Equal("Done. 12 entered.", rig.Conductor.Recent.Last()!.Said);
        Assert.DoesNotContain("13", rig.Conductor.Recent.All.Single().Outcome);
    }

    [Theory]
    [InlineData("All 12 people are in the form.")] [InlineData("Everybody is in, from Nora to Ivan.")]
    public async Task What_claude_says_stays_when_it_is_right(string said)
    {
        using var rig = new Rig();
        var page = new LivePage(rig, false, false);
        rig.Brain.Then([.. Enumerable.Range(0, 12).SelectMany(k => page.Enter(k, k == 11)), new Step.Say(said), new Step.Done()]);
        await rig.Ask("put everyone on this list into the form", 20);
        Assert.Equal(said, rig.Stage.Now.Line);
    }

    [Fact]
    public async Task One_form_that_was_saved_is_called_by_its_first_field()
    {
        using var rig = new Rig();
        var page = new LivePage(rig, false, false);
        rig.Brain.Then([.. page.Enter(7, true), new Step.Done()]);
        await rig.Ask("add one more, person 7", 20);
        Assert.Equal("Done. “Person 7” is saved.", rig.Stage.Now.Line);
    }

    [Theory]
    [InlineData("Name", "Email", "Zoe Park", "Done. “Zoe Park” is saved.")] [InlineData("Event title", "Room", "Dentist", "Done. “Dentist” is saved.")]
    [InlineData("Quantity", "Color", "3", "Done. Saved.")] [InlineData("Date", "Hours", "2026-12-24", "Done. Saved.")] [InlineData("User name", "Team", "alex", "Done. Saved.")]
    public async Task Only_a_name_is_used_as_a_name(string one, string two, string value, string end)
    {
        using var rig = new Rig();
        string[] values = ["", ""];
        void Draw() => rig.Pc.Screen = Page("https://a.example/new", ("field", one, values[0]), ("field", two, values[1]), ("button", "Save", null));
        Draw();
        rig.Pc.OnStep = (s, _) => { if (s is Step.Type { N: { } n } t) values[n - 1] = t.Text; else values = ["", ""]; Draw(); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Type(1, value), new Step.Type(2, "x"), new Step.Click(3, "Save"), new Step.Done());
        await rig.Ask("fill this in and save it");
        Assert.Equal(end, rig.Stage.Now.Line);
    }

    /// <summary>Stopped after eight, and then "keep going": the owner reads the count of the whole job.</summary>
    [Theory]
    [InlineData("before the form was seen empty")] [InlineData("before the save")] [InlineData("in the click")] [InlineData("not saved")]
    public async Task A_job_that_was_stopped_and_goes_on_is_counted_whole(string when)
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 20);
        var hold = new TaskCompletionSource();
        var act = rig.Pc.OnStep!;
        var clicks = 0;
        Step[] part = when == "before the save" ? form.Fill(8) : [.. form.Fill(8), FormPc.Save];
        rig.Pc.OnStep = (s, on) =>
        {
            if (s is Step.Click && ++clicks == 9)
            {
                // The page never got it. / It got it, and the hands were stopped before they could say so.
                if (when == "not saved") { form.Clear(); return StepResult.Did("clicked"); }
                if (when == "in the click") { act(s, on); throw new OperationCanceledException(); }
            }
            return act(s, on);
        };
        if (when == "in the click") form.OnSave = n => { if (n == 9) { rig.Keys.Esc(); Thread.Sleep(30); } };
        rig.Brain.Then([.. Enumerable.Range(0, 8).SelectMany(k => (Step[])[.. form.Fill(k), FormPc.Save]), .. part, hold.Task]);
        rig.Speak(FormPc.Ask);
        await rig.Until(() => rig.Pc.Did.Count >= (when is "in the click" ? 26 : when == "before the save" ? 26 : 27));
        if (when != "in the click") rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        // The hands may still be letting go: the page is only empty after that.
        if (when == "in the click") await rig.Until(() => rig.Pc.Screen.Controls[0].Value == "");
        Assert.Equal(when is "before the save" or "not saved" ? 8 : 9, form.Saved.Count);
        var i = form.Saved.Count;
        rig.Brain.Always = _ => i == 20 ? [new Step.Done()] : [.. form.Enter(i++)];
        rig.Speak("keep going");
        await rig.Until(() => form.Saved.Count == 20 && !rig.Conductor.Busy);
        Assert.Equal(form.Names, form.Saved);
        // Stopped before anybody had looked, nobody can know about that one. The owner hears which one it is.
        Assert.Equal(when is "in the click" or "before the form was seen empty" ? "Done. 19 entered. Check “Person Number9 Of List”: I could not see whether that one was saved." : "Done. 20 entered.", rig.Stage.Now.Line);
        Assert.Equal(20, Lines(rig).Count);
    }

    /// <summary>One save where nobody could tell. The owner hears which one, and never only the last click.</summary>
    [Fact]
    public async Task What_is_not_confirmed_is_said_at_the_end()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 6);
        var before = rig.Pc.OnRead;
        var i = 0;
        // After the third one the fields do not say what they hold.
        rig.Pc.OnRead = () => { before?.Invoke(); form.Draw(); if (form.Saved.Count == 3) rig.Pc.Screen = rig.Pc.Screen with { Controls = [.. rig.Pc.Screen.Controls.Select(c => c with { Value = null })] }; };
        rig.Brain.Always = _ => i == 6 ? [new Step.Done()] : form.Enter(i++);
        await rig.Ask(FormPc.Ask);
        Assert.Equal("Done. 5 entered. Check “Person Number3 Of List”: I could not see whether that one was saved.", rig.Stage.Now.Line);
    }

    // What a second look at all this found: see also RoundsTests.

    private static ScreenState Page(string url, params (string Role, string Label, string? Value)[] all) => new()
    {
        App = "Google Chrome", Exe = "chrome.exe", Title = "Form", Url = url, Handle = 2, Bounds = new Box(0, 0, 1000, 800), Text = "x",
        Controls = [.. all.Select((x, i) => new Control(i + 1, x.Role, x.Label, new Box(10, 20 * i, 80, 18), null, x.Value))],
    };
    private static IReadOnlyList<string> Lines(Rig rig) => rig.Conductor.Recent.Last()!.Lines;

    /// <summary>The list and the form are one address, as with forms that pop up. Claude opens the last one to see whether it is right.</summary>
    [Fact]
    public async Task An_item_that_is_opened_again_and_closed_is_still_entered()
    {
        using var rig = new Rig();
        var (name, list) = ("", false);
        List<string> saved = [];
        void Draw() => rig.Pc.Screen = list ? Page("https://a.example/people", [("button", "Add person", null), .. saved.Select(s => ("link", "Edit " + s, (string?)null))]) : Page("https://a.example/people", ("field", "Name", name), ("button", "Save", null), ("button", "Cancel", null));
        Draw();
        rig.Pc.OnStep = (s, _) =>
        {
            if (s is Step.Type t) name = t.Text;
            if (s is Step.Click c) switch (c.Label)
            {
                case "Save": saved.Add(name); (name, list) = ("", true); break;
                case "Add person": (name, list) = ("", false); break;
                case "Cancel": list = true; break;
                default: (name, list) = (c.Label![5..], false); break;
            }
            Draw();
            return StepResult.Did("ok");
        };
        foreach (var p in new[] { "Ann", "Bob", "Cid" }) { if (p != "Ann") rig.Brain.Then(new Step.Click(1, "Add person"), Look); rig.Brain.Then(new Step.Type(1, p), new Step.Click(2, "Save"), Look); }
        rig.Brain.Then(new Step.Click(4, "Edit Cid"), Look).Then(new Step.Click(3, "Cancel"), Look).Then(new Step.Hard()).Then(new Step.Done());
        await rig.Ask("enter everyone from the list into the form");
        Assert.Equal(["1. Ann -> Save", "2. Bob -> Save", "3. Cid -> Save"], rig.Prompt.Turns.Last(t => t.First).Entered);
        Assert.Equal("Done. 3 entered.", rig.Stage.Now.Line);
    }

    [Theory]
    [InlineData("Edit", "Back")] [InlineData("Edit", "Cancel")] [InlineData("Ann", "Close")]
    public async Task Opening_and_closing_one_item_for_ever_is_a_circle(string open, string shut)
    {
        using var rig = new Rig();
        var (name, list, k) = ("", false, 0);
        void Draw() => rig.Pc.Screen = list ? Page("https://a.example/people", ("link", open, null), ("button", "Help", null)) : Page("https://a.example/people", ("field", "Name", name), ("button", "Save", null), ("button", shut, null));
        Draw();
        rig.Pc.OnStep = (s, _) => { if (s is Step.Type t) name = t.Text; if (s is Step.Click) list = !list; Draw(); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Type(1, "Ann"), new Step.Click(2, "Save"), Look);
        rig.Brain.Always = _ => k++ % 2 == 0 ? [new Step.Click(1, open), Look] : [new Step.Click(3, shut), Look];
        await rig.Ask("enter ann and check it");
        Assert.InRange(rig.Prompt.Turns.Count, 3, 10);
        Assert.Equal(["1. Ann -> Save"], Lines(rig));
    }

    /// <summary>The page empties only the field that is wrong, or a field that shows nothing by itself was empty all the time.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task One_empty_field_beside_a_full_one_is_no_save(bool clears)
    {
        using var rig = new Rig();
        var values = new string[3];
        void Draw() => rig.Pc.Screen = Page("https://a.example/new", ("field", "Name", values[1] ?? ""), ("field", "Phone", clears ? values[2] ?? "" : ""), ("button", "Save", null));
        Draw();
        rig.Pc.OnStep = (s, _) => { if (s is Step.Type { N: { } n } t) values[n] = t.Text; if (s is Step.Click) values[2] = ""; Draw(); return StepResult.Did("ok"); };
        for (var i = 0; i < 4; i++) rig.Brain.Then(new Step.Type(1, "P" + i), new Step.Type(2, "bad" + i), new Step.Click(3, "Save"), Look);
        await rig.Ask("enter everyone from the list into the form", 50);
        Assert.Equal("Done. I clicked “Save” 4 times, but I could not see that any of them was saved. Please check the list.", rig.Stage.Now.Line);
        Assert.Contains(rig.Prompt.Turns, t => t.Done.Any(f => f.StartsWith("the form still shows the last item")));
        Assert.Equal(4, Lines(rig).Count);
        Assert.All(Lines(rig), l => Assert.EndsWith("(not confirmed)", l));
    }

    /// <summary>"design" and Enter make a small box of it and empty the field. Nothing is saved by that.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task A_field_for_tags_ends_no_item(bool nameFirst)
    {
        using var rig = new Rig();
        var values = new string[4];
        List<string> saved = [];
        void Draw() => rig.Pc.Screen = Page("https://a.example/new", ("field", "Name", values[1] ?? ""), ("field", "Tags", ""), ("field", "City", values[3] ?? ""), ("button", "Save", null));
        Draw();
        rig.Pc.OnStep = (s, _) => { if (s is Step.Type { N: { } n } t && n != 2) values[n] = t.Text; if (s is Step.Click) { saved.Add(values[1]); values = new string[4]; } Draw(); return StepResult.Did("ok"); };
        Step tag = new Step.Type(2, "design\n");
        for (var i = 0; i < 4; i++)
        {
            Step name = new Step.Type(1, "P" + i);
            rig.Brain.Then(nameFirst ? [name, tag, Look] : [tag, Look]).Then([.. nameFirst ? Array.Empty<Step>() : [name], new Step.Type(3, "C" + i), new Step.Click(4, "Save"), Look]);
        }
        rig.Brain.Then(new Step.Done());
        await rig.Ask("enter everyone from the list into the form", 50);
        Assert.Equal(["P0", "P1", "P2", "P3"], saved);
        Assert.Equal(4, Lines(rig).Count);
        Assert.All(Lines(rig), l => Assert.EndsWith(" -> Save", l));
        Assert.Equal("Done. 4 entered.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Save_at_the_end_of_a_long_form_proves_nothing_when_the_fields_were_scrolled_away()
    {
        using var rig = new Rig();
        var (values, bottom) = (new string[3], false);
        void Draw() => rig.Pc.Screen = bottom ? Page("https://a.example/new", ("button", "Save", null), ("button", "Help", null)) : Page("https://a.example/new", ("field", "Name", values[1] ?? ""), ("field", "Phone", values[2] ?? ""), ("button", "More", null));
        Draw();
        rig.Pc.OnStep = (s, _) => { if (s is Step.Type { N: { } n } t) values[n] = t.Text; if (s is Step.Scroll to) bottom = to.Notches > 0; Draw(); return StepResult.Did("ok"); };
        for (var i = 0; i < 4; i++) rig.Brain.Then(new Step.Scroll(-9, true), Look).Then(new Step.Type(1, "P" + i), new Step.Type(2, "bad" + i), new Step.Scroll(9, true), Look).Then(new Step.Click(1, "Save"), Look);
        rig.Brain.Then(new Step.Done());
        await rig.Ask("enter everyone from the list into the form", 50);
        Assert.DoesNotContain("entered", rig.Stage.Now.Line);
    }

    /// <summary>No Save anywhere: what is typed is saved at once, and then comes the next page.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task Forms_that_save_by_themselves_are_a_job_too(bool link)
    {
        using var rig = new Rig();
        var (record, value, entered, i) = (1, "", 0, 0);
        void Draw() => rig.Pc.Screen = Page("https://app.example/r/" + record, ("field", "Phone", value), ("field", "City", ""), ("link", "Open the one after this", null));
        Draw();
        rig.Pc.OnStep = (s, _) => { if (s is Step.Type { N: 1 } t) { value = t.Text; entered++; } if (s is Step.Click or Step.Go) { record++; value = ""; } Draw(); return StepResult.Did("ok"); };
        rig.Brain.Always = _ => i == 60 ? [new Step.Done()] : [new Step.Type(1, "555-" + ++i), new Step.Type(2, "C" + i), link ? new Step.Click(3, "Open the one after this") : new Step.Go("https://app.example/r/" + (i + 1)), Look];
        await rig.Ask("change the phone of everyone on the list", 20);
        Assert.Equal(60, entered);
        Assert.NotEqual(Mode.Error, rig.Stage.Now.Mode);
        Assert.Equal(60, Lines(rig).Count);
        Assert.All(Lines(rig), l => Assert.EndsWith(" (not confirmed)", l));
        Assert.Equal("Done. I filled in 60.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task On_an_app_that_hangs_the_wait_for_the_form_is_two_seconds_all_the_same()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 4);
        form.Refuses = v => v.GetValueOrDefault(1, "") == form.Names[2];
        var i = 0;
        var late = DateTime.MaxValue;
        rig.Brain.Always = _ => { if (i == 2) late = rig.Time.Now; if (i == 3) { rig.Pc.EyesHang = false; return [new Step.Done()]; } return form.Enter(i++); };
        var hung = 0;
        rig.Pc.OnRead += () => { if (i == 3 && ++hung > 1) rig.Pc.EyesHang = true; };
        await rig.Ask(FormPc.Ask, 50);
        Assert.InRange((rig.Time.Now - late).TotalSeconds, 2, 14);
    }

    [Fact]
    public async Task Another_field_of_the_page_is_free_while_the_form_still_shows_the_item()
    {
        using var rig = new Rig();
        var (values, saves) = (new string[4], 0);
        void Draw() => rig.Pc.Screen = Page("https://a.example/x", ("field", "Title", values[1] ?? ""), ("button", "Save", null), ("search", "Search", values[3] ?? ""));
        Draw();
        rig.Pc.OnStep = (s, _) => { if (s is Step.Type { N: { } n } t) values[n] = t.Text; if (s is Step.Click && ++saves < 3) values[1] = ""; Draw(); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Type(1, "a"), new Step.Click(2, "Save"), Look).Then(new Step.Type(1, "b"), new Step.Click(2, "Save"), Look).Then(new Step.Type(1, "c"), new Step.Click(2, "Save"), new Step.Type(3, "zebra"), new Step.Done());
        await rig.Ask("save three notes and then search for zebra", 50);
        Assert.Equal("zebra", values[3]);
        Assert.DoesNotContain(rig.Prompt.Turns.SelectMany(t => t.Done), f => f.StartsWith("not done: the form still shows"));
    }

    [Fact]
    public async Task An_answer_after_two_messages_is_asked_about_once_and_spoken_once()
    {
        using var rig = new Rig();
        rig.Settings = new Settings { Speak = "always" };
        var value = "";
        void Draw() => rig.Pc.Screen = Page("https://chat.example/x", ("field", "Message Mia", value), ("button", "Send", null));
        Draw();
        rig.Pc.OnStep = (s, _) => { value = s is Step.Type t ? t.Text : ""; Draw(); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Type(1, "hi"), new Step.Click(2, "Send"), Look).Then(new Step.Type(1, "ho"), new Step.Click(2, "Send"), Look);
        rig.Brain.Always = _ => [new Step.Say("Both are sent.")];
        await rig.Ask("tell mia hi and then ho");
        Assert.Equal(4, rig.Prompt.Turns.Count);
        Assert.Equal(["Both are sent."], rig.Stage.Said);
        Assert.Equal("Both are sent.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task Guessing_the_names_in_a_list_ends_soon()
    {
        using var rig = new Rig();
        rig.Pc.Screen = Page("https://a.example/u", ("popup", "State", "Choose"));
        rig.Pc.OnStep = (_, _) => new(false, "that is not in the list", "Ohio\nTexas");
        var n = 0;
        rig.Brain.Always = _ => [new Step.Pick(1, "guess " + ++n)];
        await rig.Ask("pick the state");
        Assert.InRange(rig.Prompt.Turns.Count, 4, 9);
        Assert.Contains(Tier.Smart, rig.Brain.Begun);
        Assert.Equal(Mode.Error, rig.Stage.Now.Mode);
    }

    [Theory]
    [InlineData("scroll down two lines", false)] [InlineData("scroll down three times", false)]
    [InlineData("scroll through all of this list and put everyone on it into the form", true)] [InlineData("put everyone on this list into the form", true)]
    public async Task What_the_owner_says_about_scrolling_is_done_as_said(string words, bool page)
    {
        using var rig = new Rig();
        rig.Pc.Screen = Page("https://a.example/u", ("link", "a", null)) with { MoreBelow = true };
        rig.Brain.Then(new Step.Scroll(3), new Step.Done());
        await rig.Ask(words);
        Assert.Equal(page, Assert.IsType<Step.Scroll>(rig.Pc.Steps[0]).Page);
    }

    // ---- ordinary requests ----

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task An_answer_after_searches_needs_no_further_turn(int searches)
    {
        using var rig = new Rig();
        var n = 0;
        rig.Brain.Always = _ => ++n <= searches ? [new Step.Type(4, "acme " + n), new Step.Key(["enter"]), Look] : [new Step.Say("There is no mail from Acme.")];
        await rig.Ask("is there a mail from acme");
        Assert.Equal(searches + 1, rig.Prompt.Turns.Count);
        Assert.Equal("There is no mail from Acme.", rig.Stage.Now.Line);
    }

    [Theory]
    [InlineData("search")] [InlineData("message")]
    public async Task When_claude_fails_after_one_text_the_owner_hears_it_at_once(string what)
    {
        using var rig = new Rig();
        var n = 0;
        var start = rig.Time.Now;
        rig.Brain.Always = _ => ++n == 1 ? [new Step.Type(what == "search" ? 4 : 2, "acme"), new Step.Key(["enter"]), Look] : [Busy];
        await rig.Ask("find the acme mail", 50);
        Assert.InRange((rig.Time.Now - start).TotalSeconds, 0, 4);
        Assert.Equal("Claude is overloaded right now.", rig.Stage.Now.Line);
    }

    [Theory]
    [InlineData(Tier.Quick, 3)] [InlineData(Tier.Deep, 4)]
    public async Task The_same_click_that_changes_nothing_ends_as_soon_as_ever(Tier top, int clicks)
    {
        using var rig = new Rig();
        rig.Policy.Top = top;
        rig.Brain.Always = _ => [new Step.Click(5, "Send"), Look];
        await rig.Ask("press it");
        Assert.Equal(clicks, rig.Pc.Steps.Count);
        Assert.Equal(top == Tier.Quick ? [Tier.Quick] : [Tier.Quick, Tier.Smart, Tier.Deep], rig.Brain.Begun);
        Assert.Equal("I was going in circles, so I stopped.", rig.Stage.Now.Line);
    }

    [Fact]
    public async Task One_form_is_read_no_more_often_than_it_was()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 1);
        rig.Brain.Then([.. form.Fill(0), FormPc.Save, Look]).Then(new Step.Done());
        await rig.Ask("put this person into the form");
        Assert.Equal((1, 0), (rig.Pc.Settles, rig.Pc.Looks - 1));
        Assert.DoesNotContain("entered", rig.Stage.Now.Line);
    }

    // ---- words that must stay here ----

    [Fact]
    public async Task What_was_typed_never_gets_into_the_log()
    {
        var log = new ConcurrentQueue<string>();
        var before = Log.Sink;
        Log.Sink = log.Enqueue;
        try
        {
            using var rig = new Rig();
            var form = new FormPc(rig, 6, onList: true);
            rig.Brain.Size = n => n * 20_000;
            var i = 0;
            rig.Brain.Always = _ => form.OnList ? [new Step.Read(), new Step.Focus(2), Look] : i == 6 ? [new Step.Done()] : i == 4 && rig.Brain.Begun.Count < 3 ? [Busy] : [new Step.Note("Person Number5 Of List is next"), .. form.Enter(i++)];
            form.OnList = false; form.Draw();
            await rig.Ask(FormPc.Ask, 50);
            Assert.Contains(rig.Prompt.Turns, t => t.Entered.Any(l => l.Contains("Person Number")));
        }
        finally { Log.Sink = before; }
        Assert.Contains(log, l => l.Contains("rounds"));
        Assert.DoesNotContain(log, l => l.Contains("Person Number") || l.Contains("@x.org"));
    }
}
