namespace Cue.Core.Voice;

/// <summary>A program in Windows' mixer. Every call can throw: a program ends and headphones are unplugged at any moment.</summary>
public interface IProgramSound : IDisposable
{
    string Id { get; }
    float Volume { get; set; }
}

/// <summary>Things of Windows that are opened one by one. Each of them can be gone by then.</summary>
public interface IRow<out T> : IDisposable
{
    int Count { get; }
    T Open(int i);
}

/// <summary>
/// Gives the programs that Cue turned down their volume back. One that fails does not cost the others theirs, and what did not
/// work or is not there now (unplugged headphones, a closed program) is looked for again until nothing is owed. Only a program
/// that still has exactly the volume Cue gave it is touched. No Windows calls. One thread at a time.
/// </summary>
public sealed class WayBack(Lowered lowered)
{
    private static readonly int[] Soon = [250, 1000, 3000, 10_000];
    private const int Later = 20_000, Rarely = 60_000, Often = 30;

    private int looks;
    private bool trouble, unsaved;

    /// <summary>The last look failed somewhere, and a program is still owed its volume: worth another try at once.</summary>
    public bool Trouble => trouble && lowered.Any;

    /// <summary>When to look again, in ms. Null: nothing is owed.</summary>
    public int? Wait => !lowered.Any && !unsaved ? null
        : (trouble || unsaved) && looks <= Soon.Length ? Soon[Math.Max(looks, 1) - 1]
        : looks <= Often ? Later : Rarely;

    /// <summary>Other programs were turned down once more: the tries count from the start.</summary>
    public void Afresh() => looks = 0;

    /// <param name="open">All speakers and headphones that are there now, with the programs on each.</param>
    /// <param name="save">Puts <see cref="Lowered.Text"/> on disk; false when that failed.</param>
    /// <param name="failed">For the log: once in each look at most, and not for ever.</param>
    /// <returns>How many programs got their volume back.</returns>
    public int Raise(Func<IRow<IRow<IProgramSound>>> open, Func<bool> save, Action<Exception> failed)
    {
        trouble = false;
        if (!lowered.Any && !unsaved) return 0;
        looks++;
        var before = lowered.Text;
        var count = 0;
        var seen = new HashSet<string>();
        var unsure = false;                 // a program failed: another window of it may be among those that are done

        bool Try(Action what)
        {
            try { what(); return true; }
            catch (Exception e)
            {
                if (!trouble && looks <= Soon.Length) failed(e);
                trouble = true;
                return false;
            }
        }

        void Look(IRow<IProgramSound> on, int i)
        {
            using var program = on.Open(i);
            var id = program.Id;
            if (lowered.Raise(id, program.Volume) is { } volume) { program.Volume = volume; count++; }
            seen.Add(id);
        }

        if (lowered.Any)
            Try(() =>
            {
                using var all = open();
                for (var d = 0; d < all.Count; d++)
                {
                    var at = d;
                    Try(() =>
                    {
                        using var on = all.Open(at);
                        for (var i = 0; i < on.Count; i++)
                        {
                            var one = i;
                            unsure |= !Try(() => Look(on, one));
                        }
                    });
                }
            });

        // Two windows of one program have the same name. While one of them fails, neither is done; but not for ever.
        if (!unsure || looks > Soon.Length) lowered.Settled(seen);
        if (lowered.Text != before) unsaved = true;
        if (unsaved) unsaved = !save();
        return count;
    }
}
