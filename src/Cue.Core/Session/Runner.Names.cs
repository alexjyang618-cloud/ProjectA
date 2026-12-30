namespace Cue.Core.Session;

internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>
        /// The name in a plain command may be misheard: "Did you mean Dia?" After a yes, or without a question for a pair the owner has
        /// confirmed, the request goes on as if it had been heard right. Null: nothing to put right.
        /// </summary>
        private async Task<(RunEnd? End, Instant? Instant, ScreenState Screen)?> MisheardAsync(ScreenState? latest)
        {
            if (t.Names is not { } names || latest is null || Slip(latest) is not { } slip) return null;
            Log.Info("names", slip.Sure ? "put right" : "asked");
            if (!slip.Sure)
            {
                asked = true;
                planned = now = run.Screen = latest;
                if (await WithOwnerAsync($"Did you mean {Words.Cut(slip.Name, 60)}?", null, true).ConfigureAwait(false) is not "yes" and var answer)
                {
                    run.Unanswered = false;
                    if (answer is not null) names.No(slip.Heard, slip.Name);
                    return (new(EndKind.Declined, "Okay, I left it."), null, latest);
                }
                Halt();
                names.Yes(slip.Heard, slip.Name);
                // The owner took their time, and the desktop may be another one.
                latest = await ReadAsync(() => t.Eyes.LookAsync(false, Token), TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            }
            run.Means(slip.Words);
            host.Changed(run);
            return (null, t.Router.Match(run.Request, latest), latest);
        }

        private Mistaken? Slip(ScreenState? latest) => t.Names is null || latest is null || run.Way != Way.None ? null : t.Router.Misheard(run.Request, latest);
    }
}
