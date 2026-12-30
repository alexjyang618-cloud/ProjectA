namespace Cue.Core.Session;

/// <summary>A name for a list of requests in the owner's own words. "Focus time": open my thesis scene, volume 20.</summary>
public sealed record Routine(string Name, IReadOnlyList<string> Steps, DateTime At)
{
    /// <summary>By its steps, and not by the list that holds them: <see cref="SmallFile"/> tells by it what was there before.</summary>
    public bool Equals(Routine? other) => other is not null && Name == other.Name && At == other.At && (Steps ?? []).SequenceEqual(other.Steps ?? []);
    public override int GetHashCode() => HashCode.Combine(Name, At);
}

/// <summary>
/// The owner's routines, in routines.json. It only keeps them: what may be a name is decided by <see cref="RoutineRules"/>, and the
/// conductor runs them. The file may be edited by hand, so what is read from it is not trusted to be whole.
/// </summary>
public sealed class RoutineBook
{
    public const int Most = 50, MostSteps = 10, LongestStep = 200, LongestName = 40;

    private readonly string path;
    private readonly IClock clock;
    private readonly object gate = new();
    private Routine[] all;
    private string[] names;

    public RoutineBook(DataFolders folders, IClock clock)
    {
        this.clock = clock;
        path = Path.Combine(folders.Roaming, "routines.json");
        all = [.. SmallFile.Read<Routine>(path).Select(Whole).OfType<Routine>().DistinctBy(r => RoutineWords.Key(r.Name)).Take(Most)];
        names = [.. all.Select(r => r.Name)];
    }

    /// <summary>Raised after a change, for a settings window that lists them.</summary>
    public event Action? Changed;
    /// <summary>A routine was deleted (null) or is called this now. Before <see cref="Changed"/>. Not raised for one that a file no longer has.</summary>
    internal event Action<string, string?>? Moved;

    public IReadOnlyList<Routine> All => Volatile.Read(ref all);
    /// <summary>The same list until something changes.</summary>
    internal IReadOnlyList<string> Names => Volatile.Read(ref names);

    /// <summary>The routine with exactly this name, however it is written.</summary>
    public Routine? Get(string name) => RoutineWords.Key(name) is { Length: > 0 } key ? All.FirstOrDefault(r => RoutineWords.Key(r.Name) == key) : null;

    /// <summary>Saves it, in the place of an older one with this name. Null when it is on the disk, else a sentence for the owner.</summary>
    public string? Save(string name, IReadOnlyList<string> steps)
    {
        var key = RoutineWords.Key(name);
        lock (gate)
        {
            var at = Array.FindIndex(all, r => RoutineWords.Key(r.Name) == key);
            if (at < 0 && all.Length >= Most) return $"You have {Most} routines, and that is the most. Delete one first.";
            var made = new Routine(name, [.. steps], clock.Now);
            return Keep(at < 0 ? [.. all, made] : [.. all[..at], made, .. all[(at + 1)..]]);
        }
    }

    /// <summary>Null when it worked. The new name has been judged already.</summary>
    public string? Rename(string from, string to)
    {
        lock (gate)
        {
            var (old, key) = (RoutineWords.Key(from), RoutineWords.Key(to));
            if (all.All(r => RoutineWords.Key(r.Name) != old)) return "That routine is gone.";
            if (key != old && all.Any(r => RoutineWords.Key(r.Name) == key)) return $"There is a routine called {to} already.";
            Moved?.Invoke(from, to);
            return Keep([.. all.Select(r => RoutineWords.Key(r.Name) == old ? r with { Name = to } : r)]);
        }
    }

    public string? Remove(string name)
    {
        var key = RoutineWords.Key(name);
        lock (gate)
        {
            Moved?.Invoke(name, null);
            return Keep([.. all.Where(r => RoutineWords.Key(r.Name) != key)]);
        }
    }

    private string? Keep(Routine[] now)
    {
        Volatile.Write(ref names, [.. now.Select(r => r.Name)]);
        Volatile.Write(ref all, now);
        var written = SmallFile.Write(path, now, out var whole);
        if (whole is not null)
        {
            // The file could not be read at the start. What it holds besides counts too; of two with one name, the newer.
            now = [.. whole.Select(Whole).OfType<Routine>().OrderBy(r => r.At).Reverse().DistinctBy(r => RoutineWords.Key(r.Name)).Take(Most).Reverse()];
            Volatile.Write(ref names, [.. now.Select(r => r.Name)]);
            Volatile.Write(ref all, now);
            written = SmallFile.Write(path, now);
        }
        Changed?.Invoke();
        return written ? null : "I could not write that to the disk, so it only counts until Cue is closed. Check that the disk is not full.";
    }

    private static Routine? Whole(Routine r)
    {
        // The file may lack what the type promises.
        if (string.IsNullOrWhiteSpace(r.Name) || r.Steps is null || RoutineWords.Key(r.Name).Length == 0) return null;
        string[] steps = [.. r.Steps.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => Words.Cut(s.Trim(), LongestStep)).Take(MostSteps)];
        return steps.Length == 0 ? null : r with { Name = Words.Cut(r.Name.Trim(), LongestName), Steps = steps };
    }
}
