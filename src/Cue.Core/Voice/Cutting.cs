namespace Cue.Core.Voice;

/// <summary>
/// How a <see cref="Listener"/> ends a take and what it puts around each clip. Live there are two: with and without
/// <see cref="Settings.RunOn"/>. The replay tries others on real takes.
/// </summary>
/// <param name="RunOnMs">The key came up in the middle of a word: the take goes on until the first dip of that voice, and this long at most. <see cref="Listener.TailMs"/> or less: it never does.</param>
/// <param name="PauseMs">What a dip is: the owner was not heard for this long. Longer ones let a television in after the word (measured).</param>
/// <param name="FrontMs">Silence before every clip: the recogniser needs a run-in, or "Close" comes out as "Pose". More brought nothing, soft noise instead of silence neither (measured).</param>
/// <param name="BehindMs">Silence behind every clip: without it the recogniser drops or bends the last word.</param>
public sealed record Cutting(int RunOnMs = Cutting.UsualRunOnMs, int PauseMs = 64, int FrontMs = 500, int BehindMs = 320)
{
    public const int UsualRunOnMs = 600;
    public static readonly Cutting RunsOn = new(), Stops = new(Listener.TailMs);
    /// <summary>What Cue does as it is installed.</summary>
    public static Cutting Live { get; } = For(new Settings());
    public static Cutting For(Settings settings) => settings.RunOn ? RunsOn : Stops;
}
