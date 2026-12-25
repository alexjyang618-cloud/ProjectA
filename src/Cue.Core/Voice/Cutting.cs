namespace Cue.Core.Voice;

/// <summary>
/// How a <see cref="Listener"/> ends a take and what it puts around each clip. Live there is one setting; the replay tries others
/// on real takes.
/// </summary>
/// <param name="RunOnMs">The key is up and the owner still talks: the take goes on until their voice pauses, and this long at most.</param>
/// <param name="PauseMs">And their voice has paused when it was silent this long. Words have gaps of a tenth of a second in them, before a "t" or a "p".</param>
/// <param name="FrontMs">Silence before every clip: the recogniser needs a run-in, or "Close" comes out as "Pose". More brought nothing, soft noise instead of silence neither (measured).</param>
/// <param name="BehindMs">Silence behind every clip: without it the recogniser drops or bends the last word.</param>
public sealed record Cutting(int RunOnMs = Cutting.UsualRunOnMs, int PauseMs = 200, int FrontMs = 500, int BehindMs = 320)
{
    public const int UsualRunOnMs = 1100;
    public static readonly Cutting Live = new();
}
