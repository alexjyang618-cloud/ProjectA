namespace Cue.Core.Session;

/// <summary>Making, listing and deleting routines. Running one is the conductor's: each of its steps is a request of its own.</summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>Splitting a sentence takes Claude about a second. Longer than this, and the owner should just say it again.</summary>
        private static readonly TimeSpan Splitting = TimeSpan.FromSeconds(20);
        private const string SplitLine = "Reading the steps";
        internal const string NotSplit = "I could not tell the steps apart. Say it like this: when I say focus time, open Spotify and set the volume to 20.";

        private async Task<RunEnd?> RoutineAsync(RoutineAsk ask)
        {
            var book = t.Router.Routines!;
            var known = book.Get(ask.Name);
            switch (ask.Act)
            {
                case RoutineAct.Make: return await MakeAsync(ask, book).ConfigureAwait(false);
                case RoutineAct.List when book.All.Count == 0: return Say("You have no routines yet. Say, for example: when I say focus time, open Spotify and set the volume to 20.");
                case RoutineAct.List:
                    run.Card = string.Join("\n\n", book.All.Select(r => $"**{r.Name}**\n{RoutineWords.Listed(r.Steps)}"));
                    return Say($"You have {(book.All.Count == 1 ? "one routine" : $"{book.All.Count} routines")}: {Router.List(book.Names)}.");
                case var _ when known is null: return Say(book.All.Count == 0 ? $"There is no routine called {ask.Name}. You have none yet." : $"There is no routine called {ask.Name}. You have {Router.List(book.Names)}.");
                case RoutineAct.Tell: return Say($"{known.Name}: {RoutineWords.Told(known.Steps)}");
                case RoutineAct.Change: return Say($"I cannot change one step alone. Say all of it again: when I say {known.Name.ToLowerInvariant()}, and then every step. It takes the place of the old one.");
                case RoutineAct.Rename:
                    if (RoutineRules.Name(ask.To, t.Router, book, known.Name) is { } problem) return Say(problem);
                    return Say(book.Rename(known.Name, ask.To) ?? $"It is called {ask.To} now.");
                default:
                    if (await WithOwnerAsync($"Delete the routine {known.Name}?{AlsoScheduled(known.Name)}", RoutineWords.Listed(known.Steps), true).ConfigureAwait(false) != "yes") return new(EndKind.Declined, "Okay, I kept it.");
                    return Say(book.Remove(known.Name) ?? $"{known.Name} is deleted.");
            }
        }

        private async Task<RunEnd?> MakeAsync(RoutineAsk ask, RoutineBook book)
        {
            var (name, steps, said) = (ask.Name, ask.Steps, ask.Said);
            // A name that cannot be used is told before anybody waits for the steps. "When I say hello, what happens?" may still be a question.
            if (name.Length > 0 && (steps is not null || ask.Plain) && RoutineRules.Name(name, t.Router, book) is { } early) return Say(early);
            if (steps is null)
            {
                var (found, other, failed) = await SplitAsync(said, name).ConfigureAwait(false);
                if (failed is not null) return failed;
                // "When I say hello in Japanese, is that right?" is a question like any other.
                if (other) return null;
                if (found is not { } split) return Say(NotSplit);
                (name, steps) = split;
            }
            var asked = name.Length == 0;
            if (asked)
            {
                if (await WithOwnerAsync("What do you want to say for it?", null, false).ConfigureAwait(false) is not { } given) return new(EndKind.Declined, "Okay, never mind.");
                name = RoutineWords.Trim(Spoken.Clean(given));
                if (RoutineRules.Name(name, t.Router, book) is { } no) return Say(no);
            }
            if (steps.Count == 0)
            {
                if (await WithOwnerAsync($"What should {name} do?", null, false).ConfigureAwait(false) is not { } given) return new(EndKind.Declined, "Okay, never mind.");
                steps = RoutineWords.Split(given);
                if (steps is null)
                {
                    var (found, _, failed) = await SplitAsync($"When I say {name}, {given}", name).ConfigureAwait(false);
                    if (failed is not null) return failed;
                    if (found is not { } split) return Say(NotSplit);
                    steps = split.Steps;
                }
            }
            else if (!asked && RoutineRules.Name(name, t.Router, book) is { } late) return Say(late);
            if (RoutineRules.Steps(name, steps, book) is { } wrong) return Say(wrong);

            var old = book.Get(name) is not null;
            var question = old ? "Save it in place of the old one?" : "Save it?";
            var whole = $"{name}: {RoutineWords.Told(steps)} {question}";
            // What fits is one sentence, which is also heard whole. A long one is a list to look at.
            var yes = whole.Length <= 220 ? await WithOwnerAsync(whole, null, true).ConfigureAwait(false)
                : await WithOwnerAsync($"{name} has {steps.Count} steps. {question}", RoutineWords.Listed(steps), true).ConfigureAwait(false);
            if (yes != "yes") return new(EndKind.Declined, "Okay, I did not save it.");
            return Say(book.Save(name, steps) ?? $"Saved. Say “{name.ToLowerInvariant()}”, and I do {(steps.Count == 1 ? "that" : $"these {steps.Count} things")}.");
        }

        /// <summary>One quick turn that only splits the owner's sentence. Nothing it answers is carried out: the owner sees the steps and says yes or no.</summary>
        private async Task<((string Name, IReadOnlyList<string> Steps)? Found, bool Other, RunEnd? Failed)> SplitAsync(string said, string name)
        {
            (run.Mode, run.Doing, run.Line) = (Mode.Thinking, Core.Doing.Nothing, SplitLine);
            host.Changed(run);
            var lines = new List<string>();
            using var limit = new CancellationTokenSource(Splitting, t.Time);
            using var both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, Token);
            try
            {
                await using var talk = t.Brain.Begin(Tier.Quick);
                await foreach (var line in talk.SendAsync(new BrainTurn(RoutineWords.Question(said)), both.Token).ConfigureAwait(false))
                    if (lines.Count < 40) lines.Add(line);
            }
            catch (BrainException e) { return (null, false, RunEnd.Fail(e.Message)); }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested) { return (null, false, RunEnd.Fail(TooSlow)); }
            var found = RoutineWords.Answer(lines, said, out var other, name);
            Log.Info("routine", other ? "Claude says that it is no routine" : found is { } f ? $"Claude split it into {f.Steps.Count}" : "Claude's answer could not be used");
            run.Line = "";
            return (found, other, null);
        }
    }
}
