namespace Cue.Core.Session;

/// <summary>"Put it back": the text Cue wrote over goes into its field again, without Claude.</summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>
        /// The hands compare what stands in the field with what Cue wrote there, and leave alone what the owner has changed since. They say why
        /// in words that the owner can hear, and there is nothing that Claude could do better: it does not know the old text.
        /// </summary>
        private async Task<Flow> PutBackAsync(Step.PutBack step)
        {
            Halt();
            if (now.Blocked) { Spoke("That window runs as administrator, so I can't write there."); return Flow.Next; }
            Doing(step, now);
            acted = true;
            host.Acting(run, true, true);
            var result = await DoAsync(step, now).ConfigureAwait(false);
            host.Acting(run, false, true);
            t.Old?.After(run.Id, step, null, Effect.Large, now, result);
            run.Know(result.Ok ? "put the old text back" : "did not put the old text back: " + result.Fact);
            // Said and not shown as a fault: most often the owner has simply written on.
            if (result.Ok) run.Did(Words.Did(step, now)); else Spoke(Spoken.Upper(result.Fact.TrimEnd('.', ' ')) + ".");
            return Flow.Next;
        }
    }
}
