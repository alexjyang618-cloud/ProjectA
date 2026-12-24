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
            if (run.From is null && run.Facts.Count + run.Results.Count + run.Answers.Count == 0) return;
            foreach (var (_, text) in run.Results) t.Safety.Gave(text);
            // The pages that were read are given where Claude is told them (PagesRead), so nobody can tell one without the other.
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
            if (run.From is null)
            {
                var list = FollowUp.NewList(run.Request);
                bool Same(Work w) => FollowUp.Repeats(run.Request, w.Request);
                // The same words after a job that is done: the next list. A complete order for a list: that list, whatever was done or stopped before.
                var before = t.Recent.Of([.. lines.Select(e => e.Id)]).UnionBy(run.Works, w => w.Id)
                    .Where(w => w.Put.Count + w.Clicked.Count > 0 && (list || Same(w) && (w.Ending == Ending.Done || w.Lines.Count > 0))).ToList();
                repeated = [.. before.Select(w => w.Id)];
                // Whoever has a list into one form puts it into a second one next. So what a finished job entered is never told: Claude would leave
                // them all out. After a stop it is, or the rest cannot be told from what is in, but not when this is plainly another form.
                bare = [.. before.Where(w => w.Ending == Ending.Done).Select(w => w.Id)];
                // The words may not say which form it is. Then it is told once the form is in front.
                unclear = [.. before.Where(w => !bare.Contains(w.Id) && Prompt.Entered(w).Count > 0 && SameForm(w) is null && !FollowUp.SamePlace(run.Request, w.Request) && !FollowUp.OtherPlace(run.Request, w.Request))];
                before = [.. before.Select(w => SameForm(w) ?? FollowUp.SamePlace(run.Request, w.Request) ? w : w with { Lines = [] })];
                run.Works = [.. before.UnionBy(run.Works, w => w.Id).OrderBy(w => w.Id)];
                foreach (var w in before.Where(w => !bare.Contains(w.Id)))
                {
                    Tell([w.Request], line: true, owners: true);
                    Tell([.. Prompt.Entered(w), w.Why]);
                }
            }
            foreach (var w in run.Works) if (w.Id != run.From?.Id && !repeated.Contains(w.Id)) Carry(w);
            if (Rest().IsMatch(run.Request) && run.Works.Any(w => Language.Safety.SeveralPlain(w.Request))) t.Safety.Several();
            // The one line about each earlier request. What the block tells in its place is given above.
            var told = lines.Where(e => !repeated.Contains(e.Id) && run.Works.All(w => w.Id != e.Id)).ToList();
            Judge(told.SelectMany(e => (string[])[e.Request, e.Outcome]));
            Tell(told.Select(e => e.Request), line: true, owners: true);
            Tell(told.Select(e => e.Outcome), line: true);
            if (run.Works.Count > 0) Log.Info("run", $"memory: {run.Works.Count} earlier jobs");
        }

        /// <summary>Jobs that stopped, and nobody knows yet whether this order goes into the same form.</summary>
        private List<Work> unclear = [];

        /// <summary>
        /// The form has come up. When it is the one that the stopped job had begun, Claude hears who is in: before the first of them is entered,
        /// because it has just seen the form. When it is another one, it never does.
        /// </summary>
        private void WhichForm(bool first)
        {
            foreach (var job in unclear.ToList())
            {
                if (SameForm(job) is not { } same) continue;
                unclear.Remove(job);
                if (!same) continue;
                // For every conversation from now on.
                run.Works = [.. (run.Works ?? []).Select(w => w.Id == job.Id ? job : w)];
                var names = string.Join("; ", Prompt.Entered(job));
                Tell([names]);
                if (first) continue;
                results.Add(("the job that had stopped, entered into this same form", names, false));
                run.Hint("this is the form of the job that had stopped, and those named in the result are in it already: leave them out, and enter everyone else");
            }
        }

        /// <summary>The form in front is the one of that job. Null: no form is in front, or it does not say.</summary>
        private bool? SameForm(Work job)
        {
            // Most often the list is in front, and it may have fields to search and filter it. Only an empty form says anything.
            if (Surface.Sheet(planned) || planned.Controls.Count(c => c.Role is "row" or "listitem" or "treeitem") > 3 || !planned.Controls.Any(c => c.Role == "button" && Saves().IsMatch(c.Label))) return null;
            var fields = planned.Controls.Where(c => (c.IsField && string.IsNullOrEmpty(c.Value) || c.Role == "popup") && c.Role != "search" && c.Label.Length > 0 && !Surface.Bar(c)).Select(c => c.Label).ToHashSet();
            // Boxes are not among the fields above, so nobody misses them.
            var had = job.Put.Where(p => p.Into.Length > 0 && !p.Into.StartsWith("column ", StringComparison.Ordinal) && !p.Values.All(v => v is "on" or "off")).Select(p => p.Into).ToList();
            if (fields.Count < 2 || had.Count == 0) return null;
            var site = Words.Host(planned.Url ?? "");
            if (site.Length > 0 && job.Places.Any(p => p.Url.Length > 0) && job.Places.All(p => Words.Host(p.Url) != site)) return false;
            var there = had.Count(fields.Contains);
            return there == had.Count ? true : there * 2 < had.Count ? false : null;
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
            // Where it was is not what a page shows now. Such an address is judged like one that nobody named, and asked about at the most.
            var places = w.Places.Select(p => p.Url).Where(u => u.Length > 0).Distinct().ToList();
            Judge(places);
            foreach (var key in places.Select(AddressRules.Plain)) if (links.TryGetValue(key, out var was) && was.Ruling == Ruling.Refuse) links[key] = new(Ruling.Ask, "Open the page of the job before?", key);
            // "Now open that one": an address is judged by what else was known, and not by the words around it, which are often its own.
            Judge(owners);
            Tell(owners, line: true, owners: true);
            Tell(written.Select(AddressRules.WithoutLinks).Concat(places));
            Judge([.. written, w.Said]);
            Tell([.. written, w.Said]);
        }

        private void Tell(IEnumerable<string> texts, bool line = false, bool owners = false)
        {
            var text = string.Join('\n', texts.Where(x => !string.IsNullOrWhiteSpace(x) && x != Rounds.Kept));
            if (text.Length > 0) t.Safety.Told(text, line, owners);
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
        /// A job that goes on starts where it was, not with the quick model that had given up on it. And one more item of a long list, however
        /// small "add one more: ..." sounds, starts with the model of that list. The policy still has the last word.
        /// </summary>
        private Tier Began(Tier first)
        {
            var had = run.From?.Tier ?? (run.Works?.LastOrDefault(w => w.Big) is { } big && About(big) ? big.Tier < Tier.Smart ? big.Tier : Tier.Smart : Tier.Quick);
            while (had > first && t.Policy.Escalate(first) is { } next && next > first) first = next;
            return first;
        }

        /// <summary>
        /// An order that belongs to this job: it asks for more of the same, or repeats it, or it fits the job's form and that is in front. "Tell
        /// Mia I'm on my way" or "translate this page" a minute after a long list is told of the list as well, and would cost thirteen times
        /// as much for nothing.
        /// </summary>
        private bool About(Work job) => !FollowUp.Asks(run.Request) && (repeated.Contains(job.Id) || FollowUp.MoreItems(run.Request) || FollowUp.Enters(run.Request) && InFront(job));

        private bool InFront(Work job) => job.Places.Any(p => p.Url.Length > 0 || planned.Url is { Length: > 0 }
            ? Words.Host(p.Url).Length > 0 && Words.Host(p.Url) == Words.Host(planned.Url ?? "") : p.Handle != 0 && p.Handle == planned.Handle);

        /// <summary>A question was open for minutes and nobody came. The job waits for a "keep going" instead of taking it for a no.</summary>
        private RunEnd? Nobody()
        {
            if (!run.Unanswered) return null;
            run.Unanswered = false;
            return new(EndKind.Paused, "Nobody answered, so I stopped there. Say “keep going” and I ask again.");
        }

        /// <summary>
        /// Earlier jobs that this order does not go on with, by Id. Bare: asked for in the same words and done. Claude is not even told what
        /// those entered, because then it leaves out who is on both lists.
        /// </summary>
        private IReadOnlyList<int> repeated = [], bare = [];
        /// <summary>Claude wanted to see, find or ask something before it ended.</summary>
        private bool sought;

        /// <summary>
        /// "I already entered all five two minutes ago", to an owner who has the next list in front of them. An order that ends with
        /// nothing done and nothing looked at, because of an earlier job, gets one more turn. A question may be answered from memory.
        /// </summary>
        private bool OnlyRemembered()
        {
            if (run.From is not null || doubted || run.DidSomething || sought || run.Works is not { Count: > 0 } || FollowUp.Asks(run.Request)) return false;
            if (repeated.Count == 0 && !FollowUp.Rests(run.Said)) return false;
            doubted = true;
            remembered = run.Said;
            run.Said = run.Line = "";
            run.Hint("nothing was done yet in this request. It is asked now, so look at what is on screen now and do it there. The earlier job is listed only so that nothing goes into the same place twice");
            return true;
        }

        /// <summary>What it said before that extra turn. When the turn brings nothing, that was the answer after all.</summary>
        private string remembered = "";
        private void Restore() { if (run.Said.Length + run.Card.Length == 0 && !run.DidSomething) run.Said = remembered; }

        private bool leftOn;

        /// <summary>
        /// "Add one more: ..., laptop and monitor", and the form of the list has Lunch card ticked from the start. In a list every row says which
        /// boxes it has; here the owner named theirs, and both models leave the others as they are. Told once, and only when the owner
        /// named a box at all: otherwise the usual ones may well be meant. A box that was on for everybody on the list, such as "Active", stays.
        /// </summary>
        private void LeftOn()
        {
            if (leftOn || run.From is not null || run.Works?.LastOrDefault(w => w.Big) is not { } big || repeated.Contains(big.Id) || FollowUp.Asks(run.Request)) return;
            var words = AddressRules.Words(run.OwnersWords);
            var boxes = planned.Controls.Where(c => c.Role is "checkbox" or "switch" && big.Put.Any(p => p.Into == c.Label && (p.Values.Contains("off") || AddressRules.Own(c.Label, words)))).ToLookup(c => AddressRules.Own(c.Label, words));
            var on = boxes[false].Where(c => c.On == true).ToList();
            if (!boxes[true].Any() || on.Count == 0) return;
            leftOn = true;
            run.Hint($"on already in this form, and the request does not name it: {string.Join(", ", on.Take(6).Select(c => $"{c.N} \"{Words.Cut(c.Label, 40)}\""))}. The request names the boxes it wants, so uncheck this before you save");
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

        [GeneratedRegex(@"^(?:save|submit|add|create|register|enter|send|next|continue|finish|print)\b", RegexOptions.IgnoreCase)] private static partial Regex Saves();
        [GeneratedRegex(@"\b(?:the (?:rest|others|other ones|remaining)|all the rest|the next \w+|rest of them)\b", RegexOptions.IgnoreCase)] private static partial Regex Rest();
    }
}
