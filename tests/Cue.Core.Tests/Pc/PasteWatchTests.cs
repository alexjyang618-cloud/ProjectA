using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class PasteWatchTests
{
    /// <summary>One paste with an app that answers when it is told to. Runs like Paster does: every 10 ms a look, every 40 ms a question.</summary>
    private sealed class Trip(bool web = false, bool direct = true)
    {
        public readonly PasteWatch Watch = new(web, direct);
        public long Now;
        public bool Answers = true, Hung;

        public Trip To(long ms)
        {
            for (; Now < ms; Now += 10) Step();
            return this;
        }
        public Pasted Result(long most = 10_000)
        {
            for (; Now < most; Now += 10) { Step(); if (Watch.Result(Now, Hung) is { } r) return r; }
            throw new InvalidOperationException("no result");
        }
        public long BackAt(long most = 200_000)
        {
            for (; Now < most; Now += 10) { Step(); if (Watch.Keep(Now) != Custody.Hold) return Now; }
            throw new InvalidOperationException("never put back");
        }
        private void Step() { if (Now % 40 == 0) Watch.Probed(Answers, Now); }
    }

    [Fact]
    public void An_app_that_takes_it_at_once_gives_the_clipboard_back_at_once()
    {
        var t = new Trip().To(30);
        t.Watch.Fetched(Asker.Target, t.Now);
        Assert.Equal(Pasted.Taken, t.Result());
        Assert.InRange(t.Now, 30 + PasteWatch.Twice, 200);
        Assert.Equal(Custody.PutBack, t.Watch.Keep(t.Now));
        Assert.Equal(Withdrawn.Taken, t.Watch.Withdraw(t.Now));
    }

    [Fact]
    public void An_app_that_takes_it_and_then_works_on_it_is_not_disturbed()
    {
        var t = new Trip().To(30);
        t.Watch.Fetched(Asker.Target, t.Now);
        t.Answers = false;
        Assert.Equal(Pasted.Taken, t.Result());
        Assert.InRange(t.Now, 1330, 1400);
        Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now));
        t.To(2000).Answers = true;
        Assert.InRange(t.BackAt(), 2000, 2050);
    }

    [Fact]
    public void An_app_that_takes_it_and_never_answers_again_does_not_keep_the_clipboard()
    {
        var t = new Trip().To(30);
        t.Watch.Fetched(Asker.Target, t.Now);
        t.Answers = false;
        Assert.InRange(t.BackAt(), 5030, 5050);
    }

    // ---- the app is busy ----

    [Fact]
    public void Nothing_comes_back_while_a_busy_app_still_has_the_keys_before_it()
    {
        var t = new Trip { Answers = false };
        Assert.Equal(Pasted.Ignored, t.Result());
        Assert.InRange(t.Now, 2 * PasteWatch.Patience, 2 * PasteWatch.Patience + 50);
        Assert.Null(t.Watch.Withdraw(t.Now));
        t.Watch.Emptied(t.Now);
        Assert.Equal(Withdrawn.Safe, t.Watch.Withdraw(t.Now));
        for (; t.Now < 60_000; t.Now += 10) { if (t.Now % 40 == 0) t.Watch.Probed(false, t.Now); Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now)); }
        // It wakes up, comes to the keys and finds nothing.
        t.Watch.Fetched(Asker.Target, t.Now);
        Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now));
        t.Answers = true;
        Assert.InRange(t.BackAt(), 60_000 + PasteWatch.Twice, 60_300);
    }

    [Fact]
    public void One_answer_of_a_busy_app_is_no_proof()
    {
        var t = new Trip { Answers = false };
        t.Result();
        t.Watch.Emptied(t.Now);
        // Between two long pieces of work it answers what was asked, before it looks at its keys.
        for (int n = 0; n < 10; n++)
        {
            t.Answers = true;
            t.To(t.Now + 200);
            Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now));
            t.Answers = false;
            t.To(t.Now + 1500);
            Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now));
        }
        t.Answers = true;
        var from = t.Now;
        Assert.InRange(t.BackAt(), from + PasteWatch.CalmWithdrawn, from + PasteWatch.CalmWithdrawn + 100);
    }

    [Fact]
    public void Few_answers_far_apart_are_no_proof()
    {
        var w = new PasteWatch(false, true);
        w.Emptied(0);
        w.Probed(true, 0); w.Probed(true, 1000); w.Probed(true, 2000);
        Assert.Equal(Custody.Hold, w.Keep(2000));
        w.Probed(true, 3000);
        Assert.Equal(Custody.PutBack, w.Keep(3000));
    }

    [Fact]
    public void An_app_that_never_answers_again_does_not_keep_the_clipboard_for_ever()
    {
        var t = new Trip { Answers = false, Hung = true };
        t.Result();
        t.Watch.Emptied(t.Now);
        Assert.Equal(PasteWatch.Most, t.BackAt());
    }

    [Fact]
    public void A_window_that_closed_pastes_nothing()
    {
        var t = new Trip { Answers = false }.To(500);
        t.Watch.Closed();
        Assert.Equal(Pasted.Ignored, t.Watch.Result(t.Now, true));
        Assert.Equal(Withdrawn.Safe, t.Watch.Withdraw(t.Now));
        Assert.Equal(Custody.PutBack, t.Watch.Keep(t.Now));
    }

    // ---- nobody asks ----

    [Fact]
    public void An_app_that_does_not_paste_is_given_up_on_and_the_clipboard_follows_soon()
    {
        var t = new Trip();
        Assert.Equal(Pasted.Ignored, t.Result());
        Assert.InRange(t.Now, PasteWatch.Patience, PasteWatch.Patience + 20);
        Assert.Null(t.Watch.Withdraw(t.Now));
        t.Watch.Emptied(t.Now);
        Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now));
        Assert.InRange(t.BackAt(), PasteWatch.Patience + PasteWatch.CalmWithdrawn, PasteWatch.Patience + PasteWatch.CalmWithdrawn + 100);
    }

    [Fact]
    public void The_app_takes_it_in_the_last_moment()
    {
        var t = new Trip();
        Assert.Equal(Pasted.Ignored, t.Result());
        t.Watch.Fetched(Asker.Target, t.Now);
        Assert.Equal(Withdrawn.Taken, t.Watch.Withdraw(t.Now));
    }

    [Theory, InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public void Someone_without_a_name_takes_it_in_the_last_moment(bool web, bool direct)
    {
        var t = new Trip(web, direct);
        Assert.Equal(Pasted.Ignored, t.Result());
        t.Watch.Fetched(Asker.Nameless, t.Now + 5);
        Assert.Equal(Withdrawn.Unsure, t.Watch.Withdraw(t.Now + 10));
        Assert.Equal(Pasted.Ignored, t.Watch.Result(t.Now + 900, false));
    }

    // ---- a page ----

    [Fact]
    public void A_page_fetches_without_a_name()
    {
        var t = new Trip(web: true, direct: false).To(40);
        t.Watch.Fetched(Asker.Nameless, t.Now);
        Assert.Equal(Pasted.Perhaps, t.Result());
        Assert.InRange(t.Now, 340, 360);
        // The page shows the text, so nobody withdraws it.
        Assert.InRange(t.BackAt(), 340, 500);
    }

    [Fact]
    public void A_stuck_page_is_not_vouched_for_by_its_browser()
    {
        var t = new Trip(web: true, direct: false).To(10);
        // A clipboard manager without a name was first, and the field still shows what it had.
        t.Watch.Fetched(Asker.Nameless, t.Now);
        Assert.Equal(Pasted.Perhaps, t.Result());
        t.To(1900);
        Assert.Null(t.Watch.Withdraw(t.Now));
        t.Watch.Emptied(t.Now);
        // It looks at that change as well.
        t.Watch.Fetched(Asker.Nameless, t.Now + 10);
        Assert.InRange(t.BackAt(), 1900 + PasteWatch.Apart, 1900 + PasteWatch.Apart + 50);
    }

    [Fact]
    public void A_page_in_a_window_that_hangs_waits_until_it_answers()
    {
        var t = new Trip(web: true, direct: false) { Answers = false };
        t.Result();
        t.Watch.Emptied(t.Now);
        t.To(30_000);
        Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now));
        t.Answers = true;
        Assert.InRange(t.BackAt(), 30_400, 30_500);
    }

    // ---- someone else was first ----

    [Fact]
    public void A_clipboard_manager_that_was_first_leaves_only_waiting()
    {
        var t = new Trip().To(5);
        t.Watch.Fetched(Asker.Other, t.Now);
        Assert.Equal(Pasted.Perhaps, t.Result());
        Assert.InRange(t.Now, PasteWatch.AfterOthers, PasteWatch.AfterOthers + 20);
        Assert.Equal(Custody.PutBack, t.Watch.Keep(t.Now));
    }

    [Fact]
    public void A_clipboard_manager_that_was_first_does_not_make_a_busy_app_paste_the_old_clipboard()
    {
        var t = new Trip { Answers = false }.To(5);
        t.Watch.Fetched(Asker.Other, t.Now);
        Assert.Equal(Pasted.Perhaps, t.Result());
        t.To(20_000);
        // Nobody could tell what the field shows, so the text stays on offer: that is what the app will paste.
        Assert.Equal(Custody.Hold, t.Watch.Keep(t.Now));
        t.Answers = true;
        Assert.InRange(t.BackAt(), 20_400, 20_500);
    }

    // ---- something new was copied ----

    [Theory, InlineData(true, true, Withdrawn.Safe), InlineData(false, true, Withdrawn.Unsure), InlineData(true, false, Withdrawn.Unsure)]
    public void What_was_copied_meanwhile_stays_and_typing_needs_a_proof(bool answers, bool direct, Withdrawn want)
    {
        var t = new Trip(direct: direct) { Answers = answers }.To(700);
        t.Watch.Replaced();
        t.Result();
        Assert.Equal(want, t.Watch.Withdraw(t.Now));
        Assert.Equal(Custody.Leave, t.Watch.Keep(t.Now));
    }

    // ---- everything at once ----

    /// <summary>
    /// Apps of every kind and speed. Whatever happens: while the keys are on their way the owner's clipboard is not back, and once Cue
    /// types, a late paste brings nothing.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public void The_old_clipboard_is_never_pasted_and_nothing_comes_twice(bool direct)
    {
        for (var awake = 0; awake <= 20_000; awake += 170)
            foreach (var manager in new Asker?[] { null, Asker.Other, Asker.Nameless })
                foreach (var tells in new[] { true, false })
                {
                    var w = new PasteWatch(web: !direct, direct);
                    string clipboard = "text", pasted = "";
                    bool typed = false, rendered = false, arrived = false, told = false, back = false;
                    void Fetch(Asker who, long ms) { if (clipboard == "old" || rendered) return; w.Fetched(who, ms); rendered = clipboard == "text"; }
                    for (long ms = 0; ms < 40_000 && !(arrived && back); ms += 10)
                    {
                        if (ms == 10 && manager is { } m) Fetch(m, ms);
                        if (!arrived && ms >= awake)
                        {
                            // A page fetches without a name; its window answered all the time.
                            arrived = true;
                            Fetch(direct ? Asker.Target : Asker.Nameless, ms);
                            pasted += clipboard;
                        }
                        if (ms % 40 == 0) w.Probed(!direct || ms >= awake, ms);
                        if (!told && w.Result(ms, hung: false) is { } r)
                        {
                            told = true;
                            var done = r == Pasted.Taken || r == Pasted.Perhaps && !(tells && !pasted.Contains("text", StringComparison.Ordinal));
                            if (!done)
                            {
                                var left = w.Withdraw(ms);
                                if (left is null) { w.Emptied(ms); clipboard = ""; rendered = false; left = Withdrawn.Safe; }
                                Assert.NotEqual(Withdrawn.Unsure, left);
                                if (left == Withdrawn.Safe) typed = true;
                            }
                        }
                        if (told && !back && w.Keep(ms) == Custody.PutBack) { back = true; clipboard = "old"; }
                    }
                    var what = $"awake after {awake}, manager {manager}, field tells {tells}";
                    Assert.True(back, "never back: " + what);
                    // Three things no sign tells apart: a page stuck for longer than Cue holds on, and a nameless manager before a page that says nothing.
                    if (!direct && awake > PasteWatch.Apart || !direct && manager == Asker.Nameless && !tells) continue;
                    Assert.DoesNotContain("old", pasted);
                    Assert.True((typed ? 1 : 0) + (pasted.Contains("text", StringComparison.Ordinal) ? 1 : 0) == 1, $"typed {typed}, pasted \"{pasted}\": {what}");
                }
    }

    [Theory]
    [InlineData("notepad.exe", "Notepad", false, false, true)]
    [InlineData("chrome.exe", "Chrome_WidgetWin_1", true, true, false)]
    [InlineData("firefox.exe", "MozillaWindowClass", false, true, false)]
    [InlineData("thunderbird.exe", "MozillaWindowClass", false, false, false)]
    [InlineData("slack.exe", "Chrome_WidgetWin_1", false, false, false)]
    [InlineData("idea64.exe", "SunAwtFrame", false, false, false)]
    [InlineData("MSTSC.exe", "TscShellContainerClass", false, false, false)]
    public void Who_answers_for_itself(string exe, string cls, bool web, bool browser, bool speaks) => Assert.Equal(speaks, PasteWatch.Speaks(exe, cls, web, browser));
}

public class CopyWatchTests
{
    private const int Waits = 600;

    private static (CopyNext What, long At)[] Run(long? lands, Asker by = Asker.Target, long keysAt = -1, long clicksAt = -1, int formats = 1)
    {
        var watch = new CopyWatch(Waits);
        var all = new List<(CopyNext, long)>();
        for (long ms = 0; ms < 20_000; ms += 10)
        {
            long? changed = lands is { } l && ms >= l ? Math.Min(ms, l + 10 * (formats - 1)) : null;
            var next = watch.Next(ms, changed, by, ms == keysAt, ms == clicksAt);
            if (next == CopyNext.Wait) continue;
            all.Add((next, ms));
            if (next != CopyNext.None) return [.. all];
        }
        throw new InvalidOperationException("never ended");
    }

    [Fact]
    public void A_copy_in_time_is_taken_when_it_is_whole()
    {
        Assert.Equal([(CopyNext.Take, 120 + CopyWatch.Still)], Run(120));
        Assert.Equal([(CopyNext.Take, 120 + 40 + CopyWatch.Still)], Run(120, formats: 5));
        // A clipboard that never comes to rest does not hold Cue up.
        Assert.Equal([(CopyNext.Take, 420)], Run(120, formats: 1000));
    }

    [Fact]
    public void Nothing_selected()
    {
        Assert.Equal([(CopyNext.None, Waits + 10), (CopyNext.Stop, CopyWatch.Late)], Run(null));
    }

    [Theory, InlineData(620), InlineData(1500), InlineData(2990)]
    public void A_late_copy_is_undone_too(long lands)
    {
        var all = Run(lands);
        Assert.Equal((CopyNext.Take, lands + CopyWatch.Still), all[^1]);
        Assert.Single(all, a => a.What == CopyNext.None);
    }

    [Fact]
    public void A_copy_that_nobody_signed_counts_as_the_one_Cue_asked_for() => Assert.Equal(CopyNext.Take, Run(200, Asker.Nameless)[^1].What);

    [Theory, InlineData(200), InlineData(2000)]
    public void What_another_program_copies_stays(long lands) => Assert.Equal(CopyNext.Leave, Run(lands, Asker.Other)[^1].What);

    [Fact]
    public void What_the_owner_copies_stays()
    {
        Assert.Equal(CopyNext.Leave, Run(300, keysAt: 250)[^1].What);
        Assert.Equal(CopyNext.Leave, Run(2000, keysAt: 1950)[^1].What);
        Assert.Equal(CopyNext.Leave, Run(2000, clicksAt: 1800)[^1].What);
        // A click while Cue still waits is no copy, and neither is a key once the copy is there.
        Assert.Equal(CopyNext.Take, Run(300, clicksAt: 250)[^1].What);
        Assert.Equal(CopyNext.Take, Run(300, keysAt: 320)[^1].What);
    }
}

public class ClipboardKeepTests
{
    private static ClipFormat Has(ClipPart part) => new(part, true);
    private static ClipFormat Lacks(ClipPart part, bool skipped = false) => new(part, false, skipped);

    [Fact]
    public void An_empty_clipboard_is_easy_to_keep()
    {
        Assert.Equal(Kept.Empty, ClipboardKeep.Judge([]));
        Assert.Equal(Kept.Empty, ClipboardKeep.Judge([Has(ClipPart.Note), Lacks(ClipPart.Note)]));
    }

    [Fact]
    public void One_format_of_a_kind_is_enough()
    {
        Assert.Equal(Kept.Whole, ClipboardKeep.Judge([Has(ClipPart.Text), Has(ClipPart.Rich), Lacks(ClipPart.Rich)]));
        Assert.Equal(Kept.Whole, ClipboardKeep.Judge([Has(ClipPart.Picture), Lacks(ClipPart.Picture, true), Lacks(ClipPart.Note)]));
    }

    [Fact]
    public void What_a_program_keeps_to_itself_is_missed_only_when_it_could_have_been_copied()
    {
        Assert.Equal(Kept.Whole, ClipboardKeep.Judge([Has(ClipPart.Text), Lacks(ClipPart.Own)]));
        Assert.Equal(Kept.Partly, ClipboardKeep.Judge([Has(ClipPart.Text), Lacks(ClipPart.Own, true)]));
        Assert.Equal(Kept.Nothing, ClipboardKeep.Judge([Lacks(ClipPart.Own)]));
    }

    [Theory, InlineData(ClipPart.Text), InlineData(ClipPart.Rich), InlineData(ClipPart.Picture), InlineData(ClipPart.Drawing), InlineData(ClipPart.Files)]
    public void A_kind_that_is_gone_is_missed(ClipPart part)
    {
        Assert.Equal(Kept.Nothing, ClipboardKeep.Judge([Lacks(part)]));
        Assert.Equal(Kept.Partly, ClipboardKeep.Judge([Has(ClipPart.Own), Lacks(part)]));
    }

    [Fact]
    public void What_cannot_be_given_back_is_not_risked_for_a_text_that_can_be_typed()
    {
        foreach (var kept in new[] { Kept.Empty, Kept.Whole })
            foreach (var length in new[] { 1, 90, 100_000 })
                foreach (var lines in new[] { true, false })
                    Assert.Equal(ClipUse.Paste, ClipboardKeep.For(kept, length, lines));
        Assert.Equal(ClipUse.Type, ClipboardKeep.For(Kept.Nothing, 90, true));
        Assert.Equal(ClipUse.Type, ClipboardKeep.For(Kept.Nothing, ClipboardKeep.MostTyped, false));
        Assert.Equal(ClipUse.PasteAndTell, ClipboardKeep.For(Kept.Nothing, ClipboardKeep.MostTyped + 1, false));
        Assert.Equal(ClipUse.Type, ClipboardKeep.For(Kept.Partly, 90, false));
        Assert.Equal(ClipUse.PasteAndTell, ClipboardKeep.For(Kept.Partly, 90, true));
        Assert.Equal(ClipUse.PasteAndTell, ClipboardKeep.For(Kept.Partly, 5000, false));
    }

    [Fact]
    public void Looking_at_the_selection_is_never_worth_a_loss()
    {
        Assert.Equal([Kept.Empty, Kept.Whole], Enum.GetValues<Kept>().Where(ClipboardKeep.MayCopy));
    }
}
