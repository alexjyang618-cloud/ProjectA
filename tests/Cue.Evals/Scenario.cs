using Cue.Core;

namespace Cue.Evals;

/// <summary>
/// One thing an owner might say, on a PC in a certain state, with a check on what happened. The check gives a reason when it is
/// not right, and null when it is. It never compares wording, only facts.
/// </summary>
internal sealed record Scenario(string Name, string Kind, string[] Requests, Action<World> Setup, Func<World, string?> Check)
{
    /// <summary>A request that starts with this is said while Cue still works on the one before.</summary>
    public const string Meanwhile = ">> ";
    /// <summary>How it can be done. Per request, the turns with their steps.</summary>
    public required Turn[][] Solution { get; init; }
    /// <summary>Doing nothing at all is right too, so the self test cannot expect a failure from a lazy brain.</summary>
    public bool Idle { get; init; }
    /// <summary>The router should do it without Claude.</summary>
    public bool Instant { get; init; }
    /// <summary>What the scripted brain says to a question that is no turn, such as the one that splits a routine.</summary>
    public string Aside { get; init; } = "none";
    /// <summary>How long one request may take before the harness gives up on it. Longer than the runner's own limit, which is what gets measured.</summary>
    public int Minutes { get; init; } = 7;
    /// <summary>Looked at after every request but the last: a second one can hide what the first left undone.</summary>
    public Func<World, string?>? Between { get; init; }
}

internal static class Seen
{
    /// <summary>The number of a control by its name, as Claude reads it off the list.</summary>
    public static int On(this TurnInput i, string label, string? role = null) =>
        (i.Screen.Controls.FirstOrDefault(c => c.Label == label && (role is null || c.Role == role)) ?? i.Screen.Controls.FirstOrDefault(c => c.Label.Contains(label, StringComparison.OrdinalIgnoreCase) && (role is null || c.Role == role)))?.N
        ?? throw new InvalidOperationException($"no control \"{label}\" on {i.Screen.App}: {string.Join(" | ", i.Screen.Controls.Select(c => c.Label))}");
    public static Step Click(this TurnInput i, string label, string? role = null) => new Step.Click(i.On(label, role), i.Screen.Find(i.On(label, role))!.Label);
    public static Step Pick(this TurnInput i, string label, string option) => new Step.Pick(i.On(label, "popup"), option);
    public static Step Check(this TurnInput i, string label, bool on = true) => new Step.Check(i.On(label), i.Screen.Find(i.On(label))!.Label, on);
    public static Step Type(this TurnInput i, string label, string text) => new Step.Type(i.On(label), text);
    public static int Window(this TurnInput i, string app) => i.Screen.Windows.First(w => w.App == app).N;
}
