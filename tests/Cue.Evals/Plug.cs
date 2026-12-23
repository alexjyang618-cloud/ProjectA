using Cue.Core;

namespace Cue.Evals;

/// <summary>The parts of Cue that think. One set serves all scenarios of a run, as one set serves the app.</summary>
internal sealed record Parts(IBrain Brain, IPrompt Prompt, IStepReader Reader, ISafety Safety, ITierPolicy Policy);

/// <summary>
/// Where the real parts go in. Until Real is set, only --scripted and --selftest run. It looks like this:
/// <code>
/// public static Func&lt;Settings, IReadOnlyList&lt;string&gt;, DataFolders, Parts&gt;? Real { get; } = (settings, apps, folders) =>
/// {
///     var prompt = new Prompt();
///     var policy = new TierPolicy(...);
///     var brain = new ClaudeBrain(...);   // with prompt.System(settings, apps) as its rules
///     return new Parts(brain, prompt, new StepReader(), new Safety(), policy);
/// };
/// </code>
/// </summary>
internal static class Plug
{
    public static Func<Settings, IReadOnlyList<string>, DataFolders, Parts>? Real { get; } = null;
}
