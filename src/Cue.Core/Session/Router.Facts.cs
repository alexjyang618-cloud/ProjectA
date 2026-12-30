namespace Cue.Core.Session;

/// <summary>Questions with one right answer that this PC can work out: the time elsewhere, units and dates.</summary>
public sealed partial class Router
{
    private void Facts()
    {
        When(".*time.*|how many hours .+", (_, now) => WorldClock.Answer(now.Low, clock) is { } answer ? new Step.Say(answer) : null);
        When(".+", (_, now) => Units.Answer(now.Low) is { } answer ? new Step.Say(answer) : null);
        When(".+", (_, now) => Dates.Answer(now.Low, clock.Now) is { } answer ? new Step.Say(answer) : null);
    }
}
