namespace Cue.Core.Voice;

/// <summary>
/// The words of one take, given once: to whoever claims them first, the key that came up or the silence that ended the take. When both
/// come in the same few milliseconds, the one who is late gets the same words from <see cref="Given"/>, so they are never lost between the two.
/// </summary>
public sealed class TakeWords
{
    private readonly TaskCompletionSource<string> words = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int claimed;

    /// <summary>True for the first one who asks. They have to call <see cref="Give"/>, whatever happens.</summary>
    public bool Claim() => Interlocked.Exchange(ref claimed, 1) == 0;
    public bool Claimed => Volatile.Read(ref claimed) != 0;
    /// <summary>The first words count. "" when the take was dropped.</summary>
    public void Give(string text) => words.TrySetResult(text);
    public Task<string> Given => words.Task;
}
