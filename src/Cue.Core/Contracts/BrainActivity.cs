namespace Cue.Core;

/// <summary>What Claude is busy with while no new line has arrived.</summary>
public enum BrainActivity { Thinking, Writing, Searching, ReadingPage, Retrying }

/// <summary>
/// An optional extra of IBrainTalk and IBrain, so the overlay can say "Searching the web":
/// <c>if (talk is IBrainActivity a) a.Activity += ...</c>. Raised on a background thread, only when it changes.
/// </summary>
public interface IBrainActivity
{
    event Action<BrainActivity>? Activity;
}
