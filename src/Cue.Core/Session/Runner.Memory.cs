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
            // Asked just now whether the job may go on: that is the same question.
            run.GoAhead |= asked;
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
                before = [.. before.Select(w => bare.Contains(w.Id) || (SameForm(w) ?? FollowUp.SamePlace(run.Request, w.Request)) ? w : w with { Lines = [] })];
                // Those who stopped and of whom Claude is not told who is in. That can still turn out, once the form is in front.
                unclear = [.. t.Recent.Of([.. before.Where(w => !bare.Contains(w.Id) && w.Lines.Count == 0).Select(w => w.Id)]).Where(w => Prompt.Entered(w).Count > 0 && !FollowUp.OtherPlace(run.Request, w.Request))];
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
            if (run.Works.Count > 0) Written($"memory: {run.Works.Count} earlier jobs");
        }

        /// <summary>Jobs that stopped, and so far nothing says that this order goes into the same form.</summary>
        private List<Work> unclear = [];
        /// <summary>Those of them for which it could not be said while something was entered.</summary>
        private readonly HashSet<int> doubtful = [];

        /// <summary>
        /// The form has come up. When it is the one that the stopped job had begun, Claude hears who is in: before the first of them is entered,
        /// because it has just seen the form. A list with fields to filter it may look like another form, so that is no last word.
        /// </summary>
        private void WhichForm(bool first)
        {
            foreach (var job in unclear.ToList()) if (SameForm(job) == true) IsIn(job, first);
        }

        /// <summary>
        /// The last moment to know: Claude is about to fill a field that the stopped job had filled as well, on the same site or in the same
        /// program, and nothing says that it is another form. Then it is that one. The step waits until Claude has heard who is in.
        /// </summary>
        private bool IsThatForm(Step step, ScreenState on)
        {
            if (unclear.Count == 0) return false;
            if (step is not (Step.Type or Step.Write or Step.Pick)) return false;
            var into = step switch { Step.Type { N: { } n } => on.Find(n), Step.Pick p => on.Find(p.N), Step.Type or Step.Write => on.Controls.FirstOrDefault(c => c.Focused), _ => null };
            if (into is not null && (into.Role == "search" || Surface.Bar(into))) return false;
            bool Shares(Work j) => into is not null && Near(j) && Had(j).Contains(Field(into.Label));
            if (unclear.FirstOrDefault(j => SameForm(j) is null && Shares(j)) is not { } job)
            {
                // Something is entered, and still nobody can say where. One page of a longer form has few of its fields and looks like another form.
                doubtful.UnionWith(unclear.Where(j => SameForm(j) is null || Shares(j)).Select(j => j.Id));
                return false;
            }
            IsIn(job, false);
            return true;
        }

        private void IsIn(Work job, bool first)
        {
            unclear.Remove(job);
            // For every conversation from now on.
            run.Works = [.. (run.Works ?? []).Select(w => w.Id == job.Id ? job : w)];
            var names = string.Join("; ", Prompt.Entered(job));
            Tell([names]);
            if (first) return;
            results.Add(("the job that had stopped, entered into this same form", names, false));
            run.Hint("this is the form of the job that had stopped, and those named in the result are in it already: leave them out, and enter everyone else");
        }

        /// <summary>
        /// Nobody could tell whether it was the same form, and somebody of the stopped job was entered now as well. Twice in one form or once in
        /// two: the owner can see which, and must not find out months later.
        /// </summary>
        private string Twice()
        {
            var now = run.Rounds.Ledger.Select(Who).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<string> both = [.. unclear.Where(j => doubtful.Contains(j.Id)).SelectMany(j => j.Lines).Select(Who).Where(now.Contains).Distinct(StringComparer.OrdinalIgnoreCase)];
            if (both.Count == 0) return "";
            var names = both.Count > 4 ? $"{string.Join(", ", both.Take(3))} and {both.Count - 3} others" : both.Count == 1 ? both[0] : $"{string.Join(", ", both.SkipLast(1))} and {both[^1]}";
            return $" The job that was stopped had entered {names} too. If that was this form, check that they are not in twice.";
        }

        /// <summary>The name in a line of the ledger: the first value with letters and without digits, because a date or a number may stand before it.</summary>
        private static string Who(string line) => Item().Match(line) is { Success: true } m ? m.Groups[1].Value.Split(", ").FirstOrDefault(v => v.Any(char.IsLetter) && !v.Any(char.IsDigit) && !v.Contains('@')) ?? "" : "";

        /// <summary>
        /// The form in front is the one of that job. Null: no form is in front, or it does not say. Where the words name another form, it is
        /// another one, however alike the two are.
        /// </summary>
        private bool? SameForm(Work job)
        {
            if (FollowUp.OtherPlace(run.Request, job.Request)) return false;
            // What is no form to save says nothing. A form may keep some values, and may show those it has saved below it.
            if (Surface.Sheet(planned) || !planned.Controls.Any(c => c.Role == "button" && Saves().IsMatch(c.Label.Trim()))) return null;
            var fields = planned.Controls.Where(c => (c.IsField || c.Role == "popup") && c.Role != "search" && c.Label.Length > 0 && !Surface.Bar(c)).Select(c => Field(c.Label)).ToHashSet();
            var had = Had(job);
            if (fields.Count == 0 || had.Count == 0) return null;
            if (Words.Host(planned.Url ?? "").Length > 0 && job.Places.Any(p => p.Url.Length > 0) && !Near(job)) return false;
            var there = had.Count(fields.Contains);
            return there * 3 >= had.Count * 2 ? true : there * 2 < had.Count ? false : null;
        }

        /// <summary>The same site, or without one the same window or program.</summary>
        private bool Near(Work job) => Words.Host(planned.Url ?? "") is { Length: > 0 } site ? job.Places.Any(p => Words.Host(p.Url) == site) : job.Places.Any(p => p.Url.Length == 0 && (p.Handle == planned.Handle || p.App == planned.App));

        /// <summary>The fields that job filled in. Not its boxes, which nobody misses, and not what it searched with.</summary>
        private static HashSet<string> Had(Work job) =>
            [.. job.Put.Where(p => p.Into.Length > 0 && !p.Into.StartsWith("column ", StringComparison.Ordinal) && !p.Values.All(v => v is "on" or "off") && !Looking().IsMatch(p.Into)).Select(p => Field(p.Into)).Where(f => f.Length > 0)];

        /// <summary>"Name *" and "Name (required)" are the field "Name".</summary>
        private static string Field(string label) => Wanted().Replace(RiskyWords.Fold(label), "").Trim();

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
            foreach (var key in places.Select(AddressRules.Plain)) if (links.TryGetValue(key, out var was) && was.Ruling == Ruling.Refuse) links[key] = Verdict.Ask(Kinds.Send, "Open the page of the job before?", key);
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
            if (run is { Scheduled: true, Routine.Length: 0 }) return new(EndKind.Paused, "Nobody answered, so I did not do it.");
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

        [GeneratedRegex(@"^(?:save|submit|done|ok|apply|add|create|register|enter|send|next|continue|finish|print|book|post|update)\b", RegexOptions.IgnoreCase)] private static partial Regex Saves();
        [GeneratedRegex(@"^(?:search|find|filter|look up|address and search)\b", RegexOptions.IgnoreCase)] private static partial Regex Looking();
        [GeneratedRegex(@"\b(?:required|optional|mandatory)$")] private static partial Regex Wanted();
        [GeneratedRegex(@"^\d+\. (?:same as before: )?(.+?)(?: -> .*)?$", RegexOptions.Singleline)] private static partial Regex Item();
        [GeneratedRegex(@"\b(?:the (?:rest|others|other ones|remaining)|all the rest|the next \w+|rest of them)\b", RegexOptions.IgnoreCase)] private static partial Regex Rest();
    }
}
