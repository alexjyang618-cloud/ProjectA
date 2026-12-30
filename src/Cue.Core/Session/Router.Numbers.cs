namespace Cue.Core.Session;

public sealed partial class Router
{
    /// <summary>"Show numbers". Saying one of them is no command of its own, because "twelve" means nothing without them: see Conductor.Numbers.cs.</summary>
    private void Numbering() => When(NumberWords.Show, (_, _) => new Instant([], InstantAct.Numbers));
}
