namespace Cue.Core.Voice;

/// <summary>One key going down or up, as the keyboard sent it.</summary>
/// <param name="Extended">One of the keys that share a code with another: right Ctrl, the arrows beside the letters.</param>
public readonly record struct KeyStroke(uint Vk, uint Scan, bool Down, bool Extended);

/// <summary>
/// The owner's keys between the type key and the moment the typing box has the keyboard. That takes a tenth of a second, and
/// longer the first time after a start. Whoever types at once would have the first letters in the app below. So they wait here and
/// go on, in order, when the box is there. What is typed while they are on their way waits for them, so nothing overtakes.
/// No Windows calls: the hook feeds it, tests feed it too. One thread at a time.
/// </summary>
public sealed class KeyWait
{
    /// <summary>A box that has not come by then will not come. The keys go on to whatever is in front.</summary>
    public const int MostMs = 1500;

    private readonly List<KeyStroke> waiting = [];
    private readonly HashSet<uint> downs = [];      // keys whose down waited here: their up waits too
    private long since;
    private bool passing;

    /// <summary>Keys wait, or are on their way.</summary>
    public bool On { get; private set; }

    /// <summary>The type key was pressed.</summary>
    public void Begin(long now) => (On, since) = (true, now);

    /// <summary>A key of the owner. True: it waits, and no program gets it for now.</summary>
    public bool Key(KeyStroke key)
    {
        if (!On) return false;
        // What was down before goes up as always: the Ctrl and Alt of the type key itself.
        if (!key.Down && !downs.Remove(key.Vk)) return false;
        if (key.Down) downs.Add(key.Vk);
        waiting.Add(key);
        return true;
    }

    /// <summary>
    /// The box has the keyboard, or it will not come. Gives the keys to send on now, in order; when the last of them has arrived,
    /// call <see cref="Arrived"/>. Empty: there is nothing to send, either because nothing waited (then it is over) or because
    /// keys are on their way already.
    /// </summary>
    public IReadOnlyList<KeyStroke> Pass()
    {
        if (!On || passing) return [];
        if (waiting.Count == 0) { End(); return []; }
        passing = true;
        return Take();
    }

    /// <summary>The keys of the last <see cref="Pass"/> have arrived. True: more came meanwhile, so pass again.</summary>
    public bool Arrived()
    {
        if (!On) return false;
        passing = false;
        if (waiting.Count > 0) return true;
        End();
        return false;
    }

    /// <summary>Call now and then while <see cref="On"/>. Gives what is left when the time is up; then it is over, whatever else happened.</summary>
    public IReadOnlyList<KeyStroke> Tick(long now) => On && now - since > MostMs ? GiveUp() : [];

    /// <summary>It is over now: the screen was locked, the keys changed. Gives what is left.</summary>
    public IReadOnlyList<KeyStroke> GiveUp()
    {
        var rest = Take();
        End();
        return rest;
    }

    private KeyStroke[] Take()
    {
        var all = waiting.ToArray();
        waiting.Clear();
        return all;
    }

    private void End()
    {
        (On, passing) = (false, false);
        waiting.Clear();
        downs.Clear();
    }
}
