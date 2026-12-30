using Cue.Core.Pc;

namespace Cue.Core.Session;

/// <summary>A plain question about the weather at home: one look at the forecast and a sentence out of it, without Claude.</summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>Null: Claude goes on. The forecast is among the results then, so nothing is looked up twice.</summary>
        private async Task<RunEnd?> WeatherAsync(WeatherWish wish)
        {
            if (t.Book.Texts.Any(f => Router.Whereabouts().IsMatch(f))) return null;
            instantly = true;
            planned = now = run.Screen = ScreenState.None;
            var had = results.Count;
            if (await StepAsync(new Step.Weather("")).ConfigureAwait(false) is Flow.End) return end;
            return !missed && results.Count > had && WeatherAnswer.For(wish, results[^1].Item2, t.Clock.Now) is { } answer ? Say(answer) : null;
        }
    }
}
