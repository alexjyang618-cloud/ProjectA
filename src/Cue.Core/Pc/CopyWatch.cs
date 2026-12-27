namespace Cue.Core.Pc;

/// <summary>What to do while Cue waits for the copy it pressed Ctrl+C for.</summary>
public enum CopyNext
{
    Wait,
    /// <summary>Whoever asked for the selection hears that there is none. The watch goes on.</summary>
    None,
    /// <summary>Read the copy if it is still wanted, and put the owner's clipboard back.</summary>
    Take,
    /// <summary>Someone else copied this. It stays.</summary>
    Leave,
    /// <summary>Nothing came and nothing will.</summary>
    Stop,
}

/// <summary>
/// The states of one copy that Cue makes to see what is selected. A slow page copies after Cue stopped waiting; so Cue goes on watching
/// for a while and gives the owner's clipboard back then too, unless the owner copied something.
/// </summary>
/// <param name="waitMs">So long somebody waits for the text.</param>
public sealed class CopyWatch(int waitMs)
{
    /// <summary>A copy that has not come by then does not come.</summary>
    public const int Late = 3000;
    /// <summary>One copy changes the clipboard several times, once for each format.</summary>
    public const int Still = 40;
    private const int StillAtMost = 300;
    private long? first;
    private bool told, owners;

    /// <param name="ms">Since Ctrl+C.</param>
    /// <param name="changed">When the clipboard changed last. Null: not yet.</param>
    /// <param name="by">Whose copy it is.</param>
    /// <param name="keys">The owner holds a key that copies or cuts.</param>
    /// <param name="clicks">The owner clicks or presses Enter, perhaps on "Copy" in a menu.</param>
    public CopyNext Next(long ms, long? changed, Asker by, bool keys, bool clicks)
    {
        // Within the usual time the copy is Cue's own, whatever the mouse does. Later the owner has gone on.
        if (first is null && (keys || clicks && ms > waitMs)) owners = true;
        if (changed is not { } at)
        {
            if (ms >= Late) return CopyNext.Stop;
            if (ms <= waitMs || told) return CopyNext.Wait;
            told = true;
            return CopyNext.None;
        }
        first ??= at;
        if (ms - at < Still && ms - first < StillAtMost) return CopyNext.Wait;
        return by == Asker.Other || owners ? CopyNext.Leave : CopyNext.Take;
    }
}
