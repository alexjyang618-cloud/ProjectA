namespace Cue.Core;

/// <summary>What stays on the stage while something rings, until the owner answers it. Final text.</summary>
/// <param name="Quiet">It has rung long enough and only stands there now, perhaps all night: it should cost nothing.</param>
public sealed record RingCard(string Title, string Text, bool Quiet = false);

/// <summary>A stage that keeps what rings in sight. Calls come from any thread and return at once.</summary>
public interface IRingStage
{
    /// <summary>Shows this until the next call. Null: it goes away.</summary>
    void Ringing(RingCard? card);
    /// <summary>One gentle sound.</summary>
    void Chime();
}

/// <summary>Who uses the microphone and the speakers right now, by the numbers of their processes.</summary>
public static class Calls
{
    /// <summary>
    /// A call is a program that takes sound in and gives sound out. One that only listens (a recorder, a noise filter) is none: Cue
    /// would never ring again on a PC where such a program always runs.
    /// </summary>
    public static bool InCall(IEnumerable<uint> listening, IEnumerable<uint> playing, uint self) => listening.Intersect(playing).Any(p => p != 0 && p != self);
}
