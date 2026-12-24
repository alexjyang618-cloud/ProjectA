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
        private int progressTurn, progressStep, rounds;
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
            if (progress == Progress.None) return;
            (progressTurn, progressStep) = (turns, steps);
            budget.Extend();
            if (progress != Progress.Round) return;
            rounds++; roundNow = true;
            // The next item may look exactly like this one, and what went wrong with this one is over.
            seen.Clear();
            strikes = troubles = halfway = refusals = retries = 0;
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

        private RunEnd Ceiling(string why) => RunEnd.Pause((run.Rounds.Far is { Length: > 0 } far ? $"{far} and stopped, because {why}." : $"I stopped, because {why}.") + Going);

        // ---- Claude does not answer -----------------------------------------------------------------------------------

        /// <summary>
        /// In the middle of a job nobody may be there to try again. So it waits a little and goes on in a new conversation, three times;
        /// each finished item gives it three more.
        /// </summary>
        private async Task<RunEnd?> PatientAsync(Exception e)
        {
            var state = (e as BrainException)?.State;
            if (state is BrainState.LimitReached && tier != Tier.Quick) { tier = Tier.Quick; capped = limited = true; return null; }
            if (state is BrainState.LimitReached or BrainState.SignedOut or BrainState.NotInstalled) return RunEnd.Pause(Stopped(e.Message) + GoingThen);
            if (e is not (BrainException or TimeoutException)) Log.Error("run", e);
            if (retries == Limits.Again.Length) return RunEnd.Pause(Stopped(e is BrainException ? e.Message : e is TimeoutException ? TooSlow : TookWrong) + GoingThen);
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
            var room = run.Rounds.Count == 0 ? Limits.Reading : 0;
            if (size >= Limits.Must + room || size >= Limits.Turn && roundNow)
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

        /// <summary>The pages that were read, for a conversation that has not seen them. The one in front is there anyway, with its rows, and mostly with its text.</summary>
        private IEnumerable<(string What, string Data, bool Trusted)> PagesRead() =>
            run.Pages.Where(p => p.Handle != planned.Handle || p.Url != planned.Url || planned.Text is null && p.Text is { Length: > 0 }).Select(p => ($"read earlier: {Words.Cut(p.Title.Length > 0 ? p.Title : p.App, 60)}", Run.TextOf(p) + (!p.TextWhole && (p.MoreBelow == true || p.MoreAbove == true) ? "\n(not all of it was read)" : ""), false));
    }
}
