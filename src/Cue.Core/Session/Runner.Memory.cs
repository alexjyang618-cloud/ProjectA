using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>What a request takes over from an earlier one: for Claude, for the rules of Safety, and for the choice of the model.</summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>A continued run that did nothing has been asked whether that is right.</summary>
        private bool doubted;

        /// <summary>The owner was asked whether an older job is meant, so the screen has to be read again.</summary>
        private bool asked;
        /// <summary>Addresses that Cue wrote down or said in an earlier request, and how they were judged by all else that was known there.</summary>
        private readonly Dictionary<string, Verdict> links = [];

        /// <summary>
        /// "Keep going": is it the job that stopped? Not when the window has a button of that name. And when something else was done since,
        /// the owner is asked, because an old job may be the last thing they want now. Null: go on.
        /// </summary>
        private async Task<RunEnd?> GoOnAsync()
        {
            var left = run.Maybe!;
            now = await glance.TakeAsync(Token).ConfigureAwait(false);
            var said = Spoken.Compact(Spoken.Phrase(Spoken.Clean(run.Request)));
            if (now.Controls.Any(c => !c.IsField && Spoken.Compact(c.Label) == said)) { run.IsNew(); return null; }
            if (t.Recent.Last()?.Id != left.Id)
            {
                asked = true;
                if (await WithOwnerAsync($"Go on with “{Words.Cut(left.Request, 80)}”?", null, true).ConfigureAwait(false) != "yes") return Nobody() ?? new(EndKind.Declined, "Okay, I left it.");
            }
            run.GoOn(t.Recent.Of(left.After));
            t.Safety.GoesOn(() => run.SinceThen);
            host.Changed(run);
            return null;
        }

        /// <summary>The first half of a joined request, or the job that goes on: what it held is as private as before.</summary>
        private void Carry()
        {
            // Added to a job that goes on: that one's old words are no newer for it.
            if (run.From is not null) t.Safety.GoesOn(() => run.SinceThen);
            if (run.From is null && run.Facts.Count + run.Pages.Count + run.Results.Count + run.Answers.Count == 0) return;
            foreach (var (_, text) in run.Results) t.Safety.Gave(text);
            // As the screens they are and not as a loose text: what stands on the form itself is no news to the form.
            foreach (var page in run.Pages) t.Safety.Showing(page);
            // The notes whole, and not as they are cut for a later request.
            var kept = run.Kept(0, default, Ending.Stopped, "");
            Carry(kept with
            {
                Request = "", Answers = [.. run.Answers.Select(a => (a.Question, ""))], Said = run.From?.Said ?? "", Data = null, Missed = [.. kept.Missed, .. run.From?.Missed ?? []],
                Notes = [.. run.Facts.Where(f => f.StartsWith(Run.NoteMark, StringComparison.Ordinal)), .. run.From?.Notes ?? []],
            });
        }

        /// <summary>The jobs before, when these words go on from them. Safety hears of exactly those that Claude is told.</summary>
        private void Recall()
        {
            var lines = t.Recent.Now().TakeLast(4).ToList();
            run.Works ??= [.. t.Recent.For(run.Request).Where(w => Prompt.Adds(w, lines.FirstOrDefault(e => e.Id == w.Id)))];
            foreach (var w in run.Works) if (w.Id != run.From?.Id) Carry(w);
            if (run.Works.Count > 0) Log.Info("run", $"memory: {run.Works.Count} earlier jobs");
        }

        /// <summary>
        /// The rules start over with every request, but Claude is told these things again, so they must not leave in an address or go
        /// into an unknown page unseen. That holds for the owner's old words too: they were said for another purpose. Few long pieces
        /// and not many short ones, because Safety keeps only so many.
        /// </summary>
        private void Carry(Work w)
        {
            string[] owners = [w.Request, .. w.Answers.Select(a => a.Answer)];
            string[] written = [.. w.Put.SelectMany(p => p.Values), .. w.Lines, .. w.Notes, .. w.Missed, .. w.Answers.Select(a => a.Question), .. w.Places.Select(p => p.Title),
                // A row or a file can say a lot. "Save" and "opened Word" say nothing, and would only make an ordinary address look like a leak.
                .. w.Clicked.Select(c => c.What).Concat(w.Other).Where(x => x.Count(c => c == ' ') > 2)];
            if (w.Data is { } data) t.Safety.Gave(data.Text);
            if (w.Places.Any(p => p.Url.Length > 0)) t.Safety.Gave(string.Join('\n', w.Places.Select(p => p.Url)));
            // "Now open that one": an address is judged by what else was known, and not by the words around it, which are often its own.
            Judge(owners);
            Tell(owners.Concat(written).Select(AddressRules.WithoutLinks));
            Judge([.. written, w.Said]);
            Tell([.. owners, .. written, w.Said]);
        }

        private void Tell(IEnumerable<string> texts)
        {
            var text = string.Join('\n', texts.Where(x => !string.IsNullOrWhiteSpace(x) && x != Rounds.Kept));
            if (text.Length > 0) t.Safety.Told(text);
        }

        private void Judge(IEnumerable<string> texts)
        {
            foreach (var link in texts.SelectMany(AddressRules.Links).Take(60))
                if (!links.ContainsKey(AddressRules.Plain(link))) links[AddressRules.Plain(link)] = t.Safety.Check(new Step.Go(link), now, null, run.OwnersWords, t.Settings());
        }

        private Verdict Judged(Step step, ScreenState on)
        {
            var verdict = t.Safety.Check(step, on, picture, run.OwnersWords, t.Settings());
            return verdict.Ruling == Ruling.Refuse && step is Step.Go go && links.TryGetValue(AddressRules.Plain(go.Url), out var before) ? before : verdict;
        }

        /// <summary>
        /// A job that goes on starts where it was, not with the quick model that had given up on it. And "now do the rest" of a long list is
        /// that list once more, though its own words sound like a small thing. The policy still has the last word.
        /// </summary>
        private Tier Began(Tier first)
        {
            var had = run.From?.Tier ?? (run.Works is [.., { Big: true } last] && FollowUp.MoreOfIt(run.Request) ? last.Tier < Tier.Smart ? last.Tier : Tier.Smart : Tier.Quick);
            while (had > first && t.Policy.Escalate(first) is { } next && next > first) first = next;
            return first;
        }

        /// <summary>A question was open for minutes and nobody came. The job waits for a "keep going" instead of taking it for a no.</summary>
        private RunEnd? Nobody()
        {
            if (!run.Unanswered) return null;
            run.Unanswered = false;
            return new(EndKind.Paused, "Nobody answered, so I stopped there. Say “keep going” and I ask again.");
        }

        /// <summary>"Keep going", a look at the list, done: the quick model takes what is there for all there is. It is asked once.</summary>
        private bool DidNothing()
        {
            if (run.From is not { } before || doubted || !finished || run.DidSomething) return false;
            // "What does she want from me", stopped and then answered: there was never anything to do.
            if (before.Put.Count + before.Clicked.Count == 0 && run.Said.Length + run.Card.Length > 0) return false;
            doubted = true;
            run.Hint("you have done nothing yet since the owner said keep going: read where the values come from, compare it with what is done, and do what is missing. Only when nothing is missing, say so");
            return true;
        }
    }
}
