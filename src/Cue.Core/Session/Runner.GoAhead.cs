namespace Cue.Core.Session;

/// <summary>
/// "Everything else" (<see cref="Kinds.Rest"/>): whoever wants to be asked before anything is done is asked once for a request, before the first
/// step that changes something, and not at every click. What is asked about for itself, such as sending, still gets its own question.
/// </summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>
        /// The owner has said yes to a step of this request that was asked about for itself. When that was the first thing it changed, a second
        /// question right after it would only be about the same request. It holds for this run alone: words that are added ask again.
        /// </summary>
        private bool begun;

        /// <summary>
        /// Not for what the router does at once ("volume 40", "open Spotify"): there the owner has said the step itself, so the spoken words are the
        /// yes, and a question would only repeat them. With Claude in between, the words are the owner's and the steps are not. Dictated
        /// words and "put it back" never come this way.
        /// </summary>
        private bool NeedsGoAhead(Settings settings) => !instantly && !run.GoAhead && !begun && settings.AsksFor(Kinds.Rest);

        /// <summary>It says what was heard, because that is what the yes is for, and what comes first, because that is all that is known by now.</summary>
        private Verdict GoAhead(Step first, ScreenState on)
        {
            var routine = run.Routine.LastIndexOf(", ", StringComparison.Ordinal) is > 0 and var end ? run.Routine[..end] : "";
            var what = routine.Length > 0 ? $"Go ahead with the routine {routine}? I ask once for all of it." : $"Go ahead with “{Words.Cut(run.Request.ReplaceLineEndings(" "), 100)}”? I ask once for this request.";
            return Verdict.Ask(Kinds.Rest, what, (routine.Length > 0 ? $"Now: {Words.Cut(run.Request, 100)}\n" : "") + "It begins with: " + Words.Doing(first, on));
        }
    }
}
