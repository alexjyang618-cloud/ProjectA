namespace Cue.Core.Session;

/// <summary>
/// A head start (Conductor.Ahead.cs): the run is begun while the owner may still go on talking. Claude is asked and its lines come in, and the
/// first step waits at the gate, as it does while the owner talks. Here is what would not come to that gate by itself.
/// </summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>The last conversation is given back.</summary>
        private Task gaveBack = Task.CompletedTask;

        /// <summary>Waits until a head start is a request. Any other run goes on at once.</summary>
        private Task SureAsync() => run.Ahead ? run.Gate.WhenOpen(Token) : Task.CompletedTask;

        /// <summary>The screen for the first turn. A head start leaves the glance as it is, because the real request may need it again.</summary>
        private Task<ScreenState> ScreenAsync() => run.Ahead ? glance.NewestAsync(Token) : glance.TakeAsync(Token);

        /// <summary>
        /// What needs no Claude gains nothing from a head start, and it answers, notes and sets timers at once. A name that was misheard is asked
        /// about. So both wait here, and are then looked up as if nothing had been done yet.
        /// </summary>
        private async Task<(Instant? Instant, ScreenState? Latest)> PlainAheadAsync()
        {
            var (instant, latest) = await PlainAsync(true).ConfigureAwait(false);
            if (instant is not null || Slip(latest) is not null)
            {
                await run.Gate.WhenOpen(Token).ConfigureAwait(false);
                return await PlainAsync(false).ConfigureAwait(false);
            }
            // After a request that is no "scroll down", "more" means something else. That holds only once it is one.
            void Remember() => t.Router.Match(run.Request, latest);
            if (!run.Later(Remember)) Remember();
            return (null, latest);
        }

        /// <summary>For the log. Of a head start that was dropped there is one line, and that is the conductor's.</summary>
        private void Written(string what) { if (!run.Later(() => Log.Info("run", what))) Log.Info("run", what); }
    }
}
