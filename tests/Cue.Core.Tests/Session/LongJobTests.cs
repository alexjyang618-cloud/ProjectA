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
        await rig.Ask(FormPc.Ask, 100);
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
        Assert.Equal("I entered 12, then got stuck, so I stopped.", rig.Stage.Now.Line);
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
        Assert.Equal("I entered 5, then got stuck, so I stopped.", rig.Stage.Now.Line);
        Assert.Equal(9, rig.Prompt.Turns.Count);
    }

    [Fact]
    public async Task Ever_new_nonsense_ends_after_eight_hundred_turns()
    {
        using var rig = new Rig();
        var n = 0;
        rig.Brain.Always = _ => [new Step.Type(2, "a" + ++n), Look];
        await rig.Ask(FormPc.Ask, realSeconds: 60);
        Assert.Equal(Limits.AllTurns, rig.Prompt.Turns.Count);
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
