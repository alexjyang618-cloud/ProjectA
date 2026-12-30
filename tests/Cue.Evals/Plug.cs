using Cue.Core;
using Cue.Core.Api;
using Cue.Core.Claude;
using Cue.Core.Language;

namespace Cue.Evals;

/// <summary>The parts of Cue that think. One set serves all scenarios of a run, except Safety, which remembers what was typed and clicked on one desktop.</summary>
internal sealed record Parts(IBrain Brain, IPrompt Prompt, IStepReader Reader, Func<ISafety> Safety, ITierPolicy Policy);

/// <summary>The real parts, wired as the app wires them. With --api they reach Claude through the API, with the key of this variable.</summary>
internal static class Plug
{
    public const string KeyVariable = "ANTHROPIC_API_KEY";
    public static string? Key => Environment.GetEnvironmentVariable(KeyVariable) is { } key && !string.IsNullOrWhiteSpace(key) ? key.Trim() : null;

    public static Func<Settings, IReadOnlyList<string>, DataFolders, Parts>? Real { get; } = (settings, apps, folders) =>
    {
        var prompt = new Prompt();
        var rules = prompt.System(settings, apps);
        var ledger = new UsageLedger(folders, new SystemClock());
        IBrain brain = settings.ThroughApi ? new ApiBrain(() => settings, () => Key, () => rules, ledger) : new ClaudeBrain(() => settings, folders, () => rules, ledger);
        return new Parts(brain, prompt, new StepReader(), () => new Safety(), new TierPolicy(() => settings, ledger));
    };
}
