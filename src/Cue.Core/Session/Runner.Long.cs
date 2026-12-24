namespace Cue.Core.Session;

/// <summary>
/// What a job with many items needs: it may go on as long as it gets on, its conversation starts over before it is too long, and it
/// waits when Claude cannot be reached for a moment. A request that enters nothing notices none of this.
/// </summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        private const string Going = " Say “keep going” and I go on.", GoingThen = " Then say “keep going” and I go on.";
        private const string TookOver = "a stronger model took over: that is you";

        /// <summary>The turn and the step of the last progress, and the rounds of this run (the run before it may have had some).</summary>
        private int progressTurn, progressStep, rounds, aloneFrom;
        /// <summary>The turn whose answer clicked Save last, and whether the screen was settled after that.</summary>
        private int sentTurn = -1, heldTold = -1;
        private bool settled;
        /// <summary>How many times "done" was doubted because the form still shows the last item.</summary>
        private int doubts;
        /// <summary>Since the last item Claude has ended an answer with a remark and no "done", and was asked to go on.</summary>
        private bool remarked;
        /// <summary>The items there were when this run took over.</summary>
        private int counted;
        private string lastSaid = "";
        private int talkTurns;
        /// <summary>This turn ended an item. The turn that said something to the owner last.</summary>
        private bool roundNow;
        private int saidTurn;
        /// <summary>Tries since Claude last answered in the middle of a job.</summary>
        private int retries;

        // The conversation: its size as Claude last counted it, and the characters that went in and out since it began.
        private int size, characters;
        private bool toldLong;
        /// <summary>The tier this job belongs on. A circle takes it above that for a while, from this round on.</summary>
        private Tier home;
        private int climbedAt = -1;
        /// <summary>The stronger models are used up, not only busy.</summary>
        private bool limited;

        /// <summary>A step worked: did it bring the job forward?</summary>
        private void Advance(Step step, Control? target, Effect effect, ScreenState on, bool already)
        {
            var progress = run.Rounds.Did(step, target, effect, on, already);
            if (run.Rounds.Waiting) sentTurn = turns;
            Forward(progress);
        }

        /// <summary>
        /// Turns, steps and time without progress start over. Also for a new part of a list: one with sixty screens is read in sixty turns.
        /// That has an end, because what is kept of a page has one.
        /// </summary>
        private void GotOn() { (progressTurn, progressStep) = (turns, steps); budget.Extend(); }

        private void Forward(Progress progress)
        {
            if (progress == Progress.None) return;
            // The same single field over and over, and a screen that never changes: the turns count from where that began.
            if (run.Rounds.Alone == 0) aloneFrom = turns;
            if (run.Rounds.Alone < Rounds.SameField) GotOn(); else progressTurn = aloneFrom;
            if (progress != Progress.Round) return;
            rounds++; roundNow = true;
            // The next item may look exactly like this one, and what went wrong with this one is over.
            seen.Clear();
            strikes = troubles = halfway = refusals = retries = 0;
            remarked = false;
            lastMiss = "";
            // "Five are in, 55 to go" is no last word once more are in.
            if (saidTurn < turns && run.Rounds.Far.Length > 0) run.Said = "";
        }

        /// <summary>The plain sentence for a stop, and how far the job got when it had got somewhere.</summary>
        private string Stopped(string plain) => run.Rounds.Far is { Length: > 0 } far ? $"{far} and stopped. {plain}" : plain;

        /// <summary>A stop because nothing moves any more. What went wrong last says more than that it did.</summary>
        private RunEnd Stopped() => RunEnd.Fail(lastMiss.Length > 0 ? Stopped(lastMiss) : run.Rounds.Far is { Length: > 0 } far ? $"{far}, then got stuck, so I stopped." : "I was going in circles, so I stopped.");

        /// <summary>The most turns or the most time for one request is used up.</summary>
        private RunEnd? Spent()
        {
            if (turns >= Limits.AllTurns) return Ceiling("this took very many steps");
            if (turns - progressTurn < Limits.Turns) return null;
            return run.Rounds.Far.Length > 0 ? Stopped() : RunEnd.Fail("I tried that forty times over and did not get there, so I stopped.");
        }

        private RunEnd OutOfTime() => budget.AllUsed ? Ceiling("this took an hour") : run.Rounds.Far.Length > 0 ? Stopped() : RunEnd.Fail(TooLong);

        private RunEnd Ceiling(string why) => RunEnd.Pause((run.Rounds.Far is { Length: > 0 } far ? $"{far} and stopped, because {why}." : $"I stopped, because {why}.") + LeftOut() + Going);

        /// <summary>For the end of a job, also of one that pauses: rows of the sheet that were seen and neither copied nor entered. Empty, or a sentence with a space before it.</summary>
        private string LeftOut() => run.Rounds.Count >= Limits.Job && run.Sheets.Doubt([.. run.Rounds.Ledger, .. run.Rounds.Entered.Fields.SelectMany(f => f.Values)]) is { Length: > 0 } doubt ? " " + doubt : "";

        // ---- was it saved? ------------------------------------------------------------------------------------------

        /// <summary>
        /// Save was the last thing done to a form. In a job the runner looks at once what became of it, because the next turn, and a new
        /// conversation even more, go by what is in.
        /// </summary>
        private async Task SavedAsync()
        {
            if (run.Rounds.Count == 0) return;
            if (run.Rounds.Waiting && changed) { await SettleAsync(wantText).ConfigureAwait(false); settled = true; }
            if (sentTurn != turns || heldTold == turns || !run.Rounds.Held || run.Rounds.Keeps || await ResetAsync().ConfigureAwait(false)) return;
            heldTold = turns;
            wantText = true;
            // No words: only that it happened, and when.
            Log.Info("run", $"the form still shows the last item after a save; turn {turns}, {run.Rounds.Count} items");
            run.Hint("the form still shows the last item, so it may not be saved: see why before the next one");
        }

        /// <summary>
        /// What Claude says about how many are in, against what was counted. The owner goes by that sentence, it is spoken, and it is what a
        /// later "how many did you enter" is answered from. Only when the count is a fact.
        /// </summary>
        private async Task<string> CountedAsync(string text)
        {
            if (run.Rounds.Count == 0 || !Claims.Says(text)) return text;
            // "Save", and the sentence right after it: the last one may just be going in.
            await SavedAsync().ConfigureAwait(false);
            var all = run.Rounds.Sure;
            // A wrong number of Cue's own, said with certainty, would be worse than one of Claude's.
            if (!run.Rounds.Certain || run.Rounds.Ledger.Count != all) return text;
            var told = Claims.Put(text, [all, all - counted], $"Done. {all} entered.");
            if (told != text) Log.Info("run", $"Claude said another number than the {all} items that were counted");
            return told;
        }

        /// <summary>
        /// A sheet was copied. The window most often ends right below what Ctrl+A chose, so an empty row there can be the end of the list or a gap
        /// in it. Cue looks one page further by itself, before Claude goes by the copy: that takes a second, and the chosen cells stay chosen.
        /// </summary>
        private async Task CompareAsync(ScreenState from, string table)
        {
            if (run.Copied(from, table)) GotOn();
            // Another window came up: that sheet is not in front to be looked at.
            if (changed) await SettleAsync(false).ConfigureAwait(false);
            if (now.Handle != from.Handle || t.Safety.Showing(now) is not null) return;
            run.Sheets.Saw(now);
            if (!run.Sheets.Copied(now, table)) return;
            for (var looks = 0; looks < 2 && run.Sheets.Unsure(now) is not 0 and var way; looks++)
            {
                await run.Gate.WhenOpen(Token).ConfigureAwait(false);
                Halt();
                var page = new Step.Scroll(way, Page: true);
                if (t.Safety.Check(page, now, picture, run.OwnersWords, t.Settings()).Ruling != Ruling.Allow) return;
                host.Acting(run, true, true);
                var went = await DoAsync(page, now).ConfigureAwait(false);
                host.Acting(run, false, true);
                if (!went.Ok) break;
                (changed, scrolled, pictureOld) = (true, true, true);
                arrival = (page, now);
                await SettleAsync(false).ConfigureAwait(false);
                if (now.Handle != from.Handle) return;
                run.Sheets.Saw(now);
            }
            run.Hint(run.Sheets.Unsure(now) != 0 ? "Cue could not see whether the sheet goes on beyond what was copied: look at the rows after its last one" : run.Sheets.Note(now) is "" ? "Cue compared the copy with the sheet: nothing is missing" : "Cue compared the copy with the sheet");
        }

        /// <summary>A slow page empties its form a moment later. True: it did, or it is another page now.</summary>
        private async Task<bool> ResetAsync(TimeSpan? limit = null)
        {
            var whole = limit ?? Limits.Reset;
            // By the clock: in an app that hangs, the reads take longer than the pauses.
            var from = t.Time.GetTimestamp();
            while (whole - t.Time.GetElapsedTime(from) is var left && left > TimeSpan.Zero)
            {
                await Task.Delay(left < Limits.Peek ? left : Limits.Peek, t.Time, Token).ConfigureAwait(false);
                var most = whole + Limits.Peek - t.Time.GetElapsedTime(from);
                now = await ReadAsync(() => t.Eyes.LookAsync(false, Token), most > Limits.Peek ? most : Limits.Peek).ConfigureAwait(false);
                Forward(run.Rounds.Look(now));
                if (!run.Rounds.Holds) return true;
            }
            return false;
        }

        /// <summary>Nobody is told that this went wrong, because nobody knows. Claude sees the page and its words, and decides.</summary>
        private Flow NotTaken()
        {
            run.Rounds.Refused();
            heldTold = turns;
            Log.Info("run", $"the next item was held back, the form still shows the last one; turn {turns}, {run.Rounds.Count} items");
            run.Know("not done: the form still shows the last item, so it may not be saved: look before the next one");
            wantText = true;
            return Flow.Again;
        }

        /// <summary>"Save, done", and the form did not take the last one of twelve. Claude hears of it before the owner is told that all is in.</summary>
        private async Task<bool> LastOneAsync(Feed last)
        {
            // One form: only a moment for the answer of the server, so that the owner can be told that it is saved.
            if (finished && sentTurn == turns && run.Said.Length == 0 && run.Rounds.Storing) await ResetAsync(2 * Limits.Peek).ConfigureAwait(false);
            if (run.Rounds.Count == 0 || doubts >= 3) return false;
            await SavedAsync().ConfigureAwait(false);
            if (sentTurn != turns || !run.Rounds.Held || run.Rounds.Keeps) return false;
            doubts++;
            wantText = true;
            if (!await last.FinishAsync(TimeSpan.FromSeconds(4)).WaitAsync(Token).ConfigureAwait(false)) Retire();
            await LookAgainAsync().ConfigureAwait(false);
            return true;
        }

        // ---- Claude does not answer -----------------------------------------------------------------------------------

        /// <summary>
        /// In the middle of a job nobody may be there to try again. So it waits a little and goes on in a new conversation, three times;
        /// each finished item gives it three more.
        /// </summary>
        private async Task<RunEnd?> PatientAsync(Exception e)
        {
            var state = (e as BrainException)?.State;
            if (state is BrainState.LimitReached && tier != Tier.Quick) { tier = Tier.Quick; capped = limited = true; return null; }
            if (state is BrainState.LimitReached or BrainState.SignedOut or BrainState.NotInstalled) return RunEnd.Pause(Stopped(e.Message) + LeftOut() + GoingThen);
            if (e is not (BrainException or TimeoutException)) Log.Error("run", e);
            if (retries == Limits.Again.Length) return RunEnd.Pause(Stopped(e is BrainException ? e.Message : e is TimeoutException ? TooSlow : TookWrong) + LeftOut() + GoingThen);
            // Perhaps only this model is overloaded. The next new conversation may have it back.
            if (retries > 0 && turnSteps.Count == 0 && tier != Tier.Quick) { tier = Tier.Quick; capped = true; }
            run.Hint("your last answer broke off");
            run.Line = TryingLine; run.Mode = Mode.Thinking; run.Doing = Core.Doing.Slow;
            host.Changed(run);
            await Task.Delay(Limits.Again[retries++], t.Time, Token).ConfigureAwait(false);
            return null;
        }

        // ---- a new conversation ---------------------------------------------------------------------------------------

        /// <summary>
        /// Every turn sends the whole conversation again. When it is long, Claude first writes down what is left, and after the next
        /// item a new one goes on with that, with what was entered and with the pages that were read.
        /// </summary>
        private async Task RenewAsync()
        {
            if (talk is not { } old) return;
            // Without its bill, about four characters are one token.
            size = old.LastUsage is { } used ? used.Input + used.CacheRead + used.CacheWrite : Math.Max(size, characters / 4);
            var room = run.Rounds.Count < Limits.Job ? Limits.Reading : 0;
            // Not in the middle of an item: a drop-down can be a button, and what is in the form then is not saved.
            if (talkTurns >= Limits.Shortest && (size >= Limits.Must + room || size >= Limits.Turn + room && roundNow && run.Rounds.Clean))
            {
                Log.Info("run", $"a new conversation after {size} tokens");
                // Given back before the next one is taken: that is the same process then, warm and empty. The last answer was read to its end.
                talk = null; feed = null;
                await old.DisposeAsync().ConfigureAwait(false);
                Settle();
            }
            else if (size >= Limits.Tell + room && !toldLong)
            {
                toldLong = true;
                run.Hint("this conversation starts over soon: write one note with what is left to do and the steps that work for one item, then go on");
            }
        }

        /// <summary>The model for the next conversation: the one the job began with, or less when the plan is nearly used.</summary>
        private void Settle()
        {
            if (capped && !limited) (capped, tier) = (false, home);
            else if (climbedAt >= 0 && tier == Tier.Deep && run.Rounds.Count > climbedAt) (tier, climbedAt) = (home, -1);
            tier = t.Policy.GoOn(tier);
        }

        /// <summary>The pages that were read, for a conversation that has not seen them. The one in front is on the screen anyway, but of a long list only the part that is shown now.</summary>
        private List<(string What, string Data)> PagesRead()
        {
            List<ScreenState> pages = [.. run.Pages.Where(p => p.Handle != planned.Handle || p.Url != planned.Url || p.Text is { } all && all.Length > (planned.Text?.Length ?? 0))];
            // It may have forgotten one since: it keeps the newest screens, and this one was read at the start.
            foreach (var p in pages) t.Safety.Showing(p);
            return [.. pages.Select(p => ($"read earlier: {Words.Cut(p.Title.Length > 0 ? p.Title : p.App, 60)}", Run.TextOf(p) + (!p.TextWhole && (p.MoreBelow == true || p.MoreAbove == true) || p.MoreRight == true || p.MoreLeft == true ? "\n(not all of it was read)" : "")))];
        }
    }
}
