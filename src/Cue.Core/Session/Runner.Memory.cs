using System.Text.RegularExpressions;
using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>What a request takes over from an earlier one: for Claude, for the rules of Safety, and for the choice of the model.</summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>A continued run that did nothing has been asked whether that is right.</summary>
        private bool doubted;

        /// <summary>The first half of a joined request, or the job that goes on: what it held is as private as before.</summary>
        private void Carry()
        {
            if (run.From is null && run.Facts.Count == 0) return;
            foreach (var (_, text) in run.Results) t.Safety.Gave(text);
            // As the screens they are and not as a loose text: what stands on the form itself is no news to the form.
            foreach (var page in run.Pages) t.Safety.Showing(page);
            // The notes whole, and not as they are cut for a later request.
            var kept = run.Kept(0, default, Ending.Stopped, "");
            Carry(kept with
            {
                Said = run.From?.Said ?? "", Data = null, Missed = [.. kept.Missed, .. run.From?.Missed ?? []],
                Notes = [.. run.Facts.Where(f => f.StartsWith(Run.NoteMark, StringComparison.Ordinal)), .. run.From?.Notes ?? []],
            });
        }

        /// <summary>The jobs before, when these words go on from them.</summary>
        private void Recall()
        {
            if (run.Works is null)
            {
                run.Works = t.Recent.For(run.Request, planned);
                // Not the owner's words of today: an old "share it" is no yes to sharing now. But no secret from the pages they are typed into either.
                foreach (var w in run.Works) t.Safety.Gave(string.Join('\n', [w.Request, .. w.Answers.Select(a => a.Answer)]), facts: true);
            }
            if (run.From is null) foreach (var w in run.Works) Carry(w);
            if (run.Works.Count > 0) Log.Info("run", $"memory: {run.Works.Count} earlier jobs");
        }

        /// <summary>
        /// The rules start over with every request, but Claude is told these things again, so they must not leave in an address or go
        /// into an unknown page unseen. Few long pieces and not many short ones, because Safety keeps only so many.
        /// </summary>
        private void Carry(Work w)
        {
            var own = AddressRules.Words(string.Join('\n', [w.Request, .. w.Answers.Select(a => a.Answer)]));
            var typed = w.Put.SelectMany(p => p.Values).Concat(w.Lines.Select(l => Frame().Replace(l, ""))).Where(v => v != Rounds.Kept).ToLookup(v => AddressRules.Own(v, own));
            // The owner said these words for exactly this use.
            Give(typed[true], facts: true);
            Give([.. typed[false], .. w.Notes, .. w.Missed, w.Said, .. w.Answers.Select(a => a.Question), .. w.Places.Select(p => p.Title),
                // A row or a file can say a lot. "Save" and "opened Word" say nothing, and would only make an ordinary address look like a leak.
                .. w.Clicked.Select(c => c.What).Concat(w.Other).Where(x => x.Count(c => c == ' ') > 2)]);
            if (w.Data is { } data) t.Safety.Gave(data.Text);
            foreach (var p in w.Places) if (p.Url.Length > 0) t.Safety.Gave(p.Url);
        }

        private void Give(IEnumerable<string> texts, bool facts = false)
        {
            var text = AddressRules.WithoutLinks(string.Join('\n', texts.Where(x => x.Length > 0)));
            if (text.Length > 0) t.Safety.Gave(text, facts);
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
            if (run.From is not { } before || doubted || !finished || acted) return false;
            // "What does she want from me", stopped and then answered: there was never anything to do.
            if (before.Put.Count + before.Clicked.Count == 0 && run.Said.Length + run.Card.Length > 0) return false;
            doubted = true;
            run.Hint("you have done nothing yet since the owner said keep going: read where the values come from, compare it with what is done, and do what is missing. Only when nothing is missing, say so");
            return true;
        }

        /// <summary>What the ledger adds to the words that were entered.</summary>
        [GeneratedRegex(@"^(?:\d+\. )?(?:same as before: )?| -> [^>]*$| \(not saved yet\)$|^begun, not saved yet: ")] private static partial Regex Frame();
    }
}
