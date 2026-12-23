using System.Text;

namespace Cue.Core.Scenes;

/// <summary>
/// Scenes on disk: one readable JSON file each in the "scenes" folder, with the version before as .bak beside it. The
/// owner may edit, copy or delete the files at any time; changes are picked up by themselves. Safe from any thread.
/// </summary>
public sealed class SceneStore(DataFolders folders)
{
    private const int LargestFile = 1_000_000;

    private sealed record Entry(string Path, DateTime Stamp, long Size, Scene Scene, bool FromBackup);

    private readonly Lock gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);
    // Read without the lock, so that a slow disk never holds up whoever only wants the names.
    private volatile IReadOnlyList<Scene>? snapshot;
    private long lastLook;
    private int looking;

    public string Folder { get; } = Path.Combine(folders.Roaming, "scenes");

    /// <summary>Every scene, last used first. Reads the disk only the first time; later changes on disk show up a moment later.</summary>
    public IReadOnlyList<Scene> All
    {
        get
        {
            if (snapshot is not { } s) { lock (gate) { Refresh(); return snapshot!; } }
            if (Environment.TickCount64 - Interlocked.Read(ref lastLook) > 3000 && Interlocked.CompareExchange(ref looking, 1, 0) == 0)
                Task.Run(() => { try { lock (gate) Refresh(); } finally { Volatile.Write(ref looking, 0); } });
            return s;
        }
    }

    /// <summary>A scene was saved or deleted. On the thread that did it.</summary>
    public event Action? Changed;

    public IReadOnlyList<string> Names => [.. All.Select(s => s.Name)];

    /// <summary>The scene with this name, give or take case, accents and "my ... scene". Reads what is on disk now.</summary>
    public Scene? Get(string name)
    {
        lock (gate) { Refresh(); return snapshot!.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? snapshot!.FirstOrDefault(s => SceneNames.Same(s.Name, name)); }
    }

    /// <summary>The scene a spoken name most likely means.</summary>
    public SceneMatch Find(string spoken)
    {
        lock (gate) { Refresh(); return SceneNames.Find(spoken, snapshot!); }
    }

    /// <summary>A new scene the owner has not come back to yet.</summary>
    public static bool IsNew(Scene s) => s.Wrapped is null && s.TimesOpened <= 1;

    /// <summary>"Laptop shopping", or "Laptop shopping 2" when that one exists.</summary>
    public string FreeName(string name)
    {
        lock (gate)
        {
            Refresh();
            var free = name;
            for (int n = 2; snapshot!.Any(s => SceneNames.Same(s.Name, free)); n++) free = $"{name} {n}";
            return free;
        }
    }

    /// <summary>Writes the scene over the one with the same name. True when it is safely on disk.</summary>
    /// <param name="keepBackup">Only a time or a note changed: the .bak stays the last version with other windows.</param>
    public bool Save(Scene scene, bool keepBackup = false)
    {
        if (!Write(scene, keepBackup)) return false;
        Changed?.Invoke();
        return true;
    }

    private bool Write(Scene scene, bool keepBackup)
    {
        lock (gate)
        {
            Refresh();
            var old = entries.Values.FirstOrDefault(e => SceneNames.Same(e.Scene.Name, scene.Name));
            var path = old?.Path ?? FreePath(scene.Name);
            try
            {
                Directory.CreateDirectory(Folder);
                var bytes = new UTF8Encoding(false).GetBytes(SceneJson.Write(scene));
                // A broken file never replaces a good backup.
                if (old is { FromBackup: false } && File.Exists(path) && !(keepBackup && File.Exists(Backup(path)))) Retry(() => File.Copy(path, Backup(path), true));
                var tmp = path + ".tmp";
                Retry(() => { using var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None); f.Write(bytes); f.Flush(true); });
                Retry(() => File.Move(tmp, path, true));
                var info = new FileInfo(path);
                entries[path] = new(path, info.LastWriteTimeUtc, info.Length, scene, false);
                Publish();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("scenes save", e); return false; }
        }
    }

    /// <summary>Takes the scene away. Its last version stays as .bak until a scene with this name is saved twice again.</summary>
    public bool Delete(string name)
    {
        if (!Remove(name)) return false;
        Changed?.Invoke();
        return true;
    }

    private bool Remove(string name)
    {
        lock (gate)
        {
            Refresh();
            if (entries.Values.FirstOrDefault(e => SceneNames.Same(e.Scene.Name, name)) is not { } old) return false;
            try
            {
                Retry(() => File.Move(old.Path, Backup(old.Path), true));
                entries.Remove(old.Path);
                Publish();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("scenes delete", e); return false; }
        }
    }

    /// <summary>Looks for new, changed and deleted files. A folder with a few dozen scenes takes well under a millisecond.</summary>
    private void Refresh()
    {
        Interlocked.Exchange(ref lastLook, Environment.TickCount64);
        try
        {
            if (!Directory.Exists(Folder)) FirstRun();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var changed = snapshot is null;
            foreach (var file in new DirectoryInfo(Folder).EnumerateFiles("*.json"))
            {
                // "*.json" also matches "x.json~" on some disks.
                if (!file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase) || file.Length > LargestFile) continue;
                seen.Add(file.FullName);
                if (entries.TryGetValue(file.FullName, out var known) && known.Stamp == file.LastWriteTimeUtc && known.Size == file.Length) continue;
                if (Load(file) is { } entry) { entries[file.FullName] = entry; changed = true; }
                // Half-written by an editor right now: keep what was there and look again next time.
                else if (known is null) Log.Info("scenes", "a scene file could not be read");
            }
            foreach (var gone in entries.Keys.Where(k => !seen.Contains(k)).ToList()) { entries.Remove(gone); changed = true; }
            if (changed) Publish();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("scenes read", e); snapshot ??= []; }
    }

    private static Entry? Load(FileInfo file)
    {
        var name = Path.GetFileNameWithoutExtension(file.Name);
        Scene? Try(string path)
        {
            try { return File.Exists(path) ? SceneJson.Read(File.ReadAllText(path), name) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
        if (Try(file.FullName) is { } good) return new(file.FullName, file.LastWriteTimeUtc, file.Length, good, false);
        return Try(Backup(file.FullName)) is { } before ? new(file.FullName, file.LastWriteTimeUtc, file.Length, before, true) : null;
    }

    private void Publish()
    {
        // Two files with one name (a copy made by hand): the newer one counts.
        snapshot = [.. entries.Values.OrderByDescending(e => e.Stamp).DistinctBy(e => SceneNames.Norm(e.Scene.Name) is { Length: > 0 } n ? n : e.Scene.Name).Select(e => e.Scene)
            .OrderByDescending(s => s.Wrapped > s.Opened ? s.Wrapped : s.Opened ?? s.Wrapped ?? DateTime.MinValue).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private void FirstRun()
    {
        Directory.CreateDirectory(Folder);
        foreach (var s in Starters.All) File.WriteAllText(Path.Combine(Folder, s.Name + ".json"), SceneJson.Write(s));
    }

    private static string Backup(string path) => Path.ChangeExtension(path, ".bak");

    /// <summary>A file name that shows the scene's name. Windows does not allow some characters and names, or a dot at the end.</summary>
    internal static string FileName(string name)
    {
        var s = string.Concat(name.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c)).Trim(' ', '.');
        if (s.Length > 60) s = s[..60].Trim(' ', '.');
        var stem = s.Split('.')[0].TrimEnd().ToUpperInvariant();
        var reserved = stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsDigit(stem[3]);
        return s.Length == 0 ? "Scene" : reserved ? "_" + s : s;
    }

    private string FreePath(string name)
    {
        var stem = FileName(name);
        var path = Path.Combine(Folder, stem + ".json");
        for (int n = 2; entries.ContainsKey(path) || File.Exists(path); n++) path = Path.Combine(Folder, $"{stem} ({n}).json");
        return path;
    }

    /// <summary>Virus scanners and sync programs hold new files for a moment.</summary>
    private static void Retry(Action write)
    {
        for (int n = 0; ; n++)
        {
            try { write(); return; }
            catch (Exception e) when (n < 4 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(20 << n); }
        }
    }
}
