namespace Cue.Core.Session;

/// <summary>The recogniser wrote Heard, and the owner said that they had meant the app Meant.</summary>
public sealed record NamePair(string Heard, string Meant, int Times, DateTime At);

/// <summary>
/// App names that the owner has put right by saying yes to "Did you mean Dia?", in names.json. The second yes makes a pair sure: from
/// then on nobody is asked. Only <see cref="Router.Mistaken"/> uses them, where a command has the name of an app and nothing else.
/// </summary>
public sealed class NameBook
{
    public const int Most = 60;
    /// <summary>So many times yes, and it goes without the question.</summary>
    public const int Sure = 2;

    private readonly string path;
    private readonly IClock clock;
    private readonly object gate = new();
    /// <summary>What the owner said no to since Cue started.</summary>
    private readonly HashSet<(string, string)> refused = [];
    private NamePair[] all;

    public NameBook(DataFolders folders, IClock clock)
    {
        this.clock = clock;
        path = Path.Combine(folders.Roaming, "names.json");
        all = [.. SmallFile.Read<NamePair>(path).Where(p => Key(p.Heard).Length > 0 && AppMatch.Core(p.Meant).Length > 0 && p.Times > 0).DistinctBy(p => Key(p.Heard)).TakeLast(Most)];
    }

    /// <summary>Raised after a change, for a settings window that lists them.</summary>
    public event Action? Changed;

    public IReadOnlyList<NamePair> All => Volatile.Read(ref all);

    public NamePair? Of(string heard) => Key(heard) is { Length: > 0 } key ? All.FirstOrDefault(p => Key(p.Heard) == key) : null;

    /// <summary>One heard word means one app: another one takes the place of the first and begins at one.</summary>
    public void Yes(string heard, string meant)
    {
        if (Key(heard).Length == 0 || AppMatch.Core(meant).Length == 0) return;
        lock (gate)
        {
            var times = Of(heard) is { } had && Same(had.Meant, meant) ? Math.Min(had.Times, 999) + 1 : 1;
            refused.Remove((Key(heard), AppMatch.Core(meant)));
            Keep([.. all.Where(p => Key(p.Heard) != Key(heard)).TakeLast(Most - 1), new(heard.Trim(), meant, times, clock.Now)]);
        }
        Changed?.Invoke();
    }

    /// <summary>Not offered again until Cue starts anew. An earlier yes to the same pair counts no more.</summary>
    public void No(string heard, string meant)
    {
        NamePair? had;
        lock (gate)
        {
            refused.Add((Key(heard), AppMatch.Core(meant)));
            had = Of(heard) is { } p && Same(p.Meant, meant) ? p : null;
            if (had is not null) Keep([.. all.Where(x => x != had)]);
        }
        if (had is not null) Changed?.Invoke();
    }

    public bool Refused(string heard, string meant) { lock (gate) return refused.Contains((Key(heard), AppMatch.Core(meant))); }

    public void Remove(NamePair pair)
    {
        lock (gate) Keep([.. all.Where(p => p != pair)]);
        Changed?.Invoke();
    }

    /// <summary>
    /// The pair in "forget that via is Dia", said either way round. The name itself may have been misheard again, so "via is via" is
    /// that pair too.
    /// </summary>
    public NamePair? Told(string one, string other)
    {
        bool Is(NamePair p, string a, string b) => Key(p.Heard) == Key(a) && (Same(p.Meant, b) || Key(b) == Key(a));
        return All.FirstOrDefault(p => Is(p, one, other) || Is(p, other, one));
    }

    private void Keep(NamePair[] now)
    {
        all = now;
        if (!SmallFile.Write(path, now, out var whole) || whole is null) return;
        // The file could not be read at the start. What it holds besides counts too; of two pairs for one word, the newer.
        all = [.. whole.OfType<NamePair>().Where(p => Key(p.Heard).Length > 0).OrderBy(p => p.At).Reverse().DistinctBy(p => Key(p.Heard)).Take(Most).Reverse()];
        SmallFile.Write(path, all);
    }
    private static bool Same(string a, string b) => AppMatch.Core(a) == AppMatch.Core(b);
    private static string Key(string? s) => s is null ? "" : Spoken.Compact(s);
}
