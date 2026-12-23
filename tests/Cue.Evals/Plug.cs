using Cue.Core;
using Cue.Core.Claude;
using Cue.Core.Language;

namespace Cue.Evals;

/// <summary>The parts of Cue that think. One set serves all scenarios of a run, except Safety, which remembers what was typed and clicked on one desktop.</summary>
internal sealed record Parts(IBrain Brain, IPrompt Prompt, IStepReader Reader, Func<ISafety> Safety, ITierPolicy Policy);

/// <summary>The real parts, wired as the app wires them.</summary>
internal static class Plug
{
    public static Func<Settings, IReadOnlyList<string>, DataFolders, Parts>? Real { get; } = (settings, apps, folders) =>
    {
        var prompt = new Prompt();
        var rules = prompt.System(settings, apps);
        var ledger = new UsageLedger(folders, new SystemClock());
        var brain = new ClaudeBrain(() => settings, folders, () => rules, ledger);
        return new Parts(brain, prompt, new StepReader(), () => new Safety(), new TierPolicy(() => settings, ledger));
    };
}
