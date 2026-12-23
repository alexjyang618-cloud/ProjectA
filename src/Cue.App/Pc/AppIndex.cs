using System.Diagnostics;
using System.IO;
using System.Text;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>
/// The installed apps, always ready: last time's list from the disk first, then a scan in the background, and another one when
/// something is installed. The names keep their order while Cue runs, so Claude's instructions stay the same and stay cached.
/// </summary>
internal sealed class AppIndex : IDisposable
{
    private readonly string file;
    private readonly Lock gate = new();
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly Timer again;
    private Task<bool>? scan;
    private long scanned = long.MinValue;
    private volatile bool gone;
    private volatile AppCatalog catalog = AppCatalog.Empty;
    private volatile IReadOnlyList<string> names = [];

    public AppCatalog Catalog => catalog;
    public IReadOnlyList<string> Names => names;
    /// <summary>The names are not the same as before. From a worker thread.</summary>
    public event Action? Changed;

    public AppIndex(string folder)
    {
        file = Path.Combine(folder, "apps.json");
        // One small file, read here so that the names are there before anything asks for them.
        try { if (new FileInfo(file) is { Exists: true, Length: < 4_000_000 }) catalog = AppCatalog.Load(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("apps.cache", e); }
        names = catalog.Names;
        // With a list from last time there is no hurry, and the first seconds belong to the rest of the app.
        again = new Timer(_ => _ = ScanAsync(), null, names.Count > 0 ? TimeSpan.FromSeconds(4) : TimeSpan.Zero, TimeSpan.FromHours(4));
        _ = Task.Run(Watch);
    }

    /// <summary>Looks again unless that was done a moment ago, for a name that is not in the list. True when there was a new look.</summary>
    public async Task<bool> RefreshAsync(TimeSpan atMost, CancellationToken ct)
    {
        lock (gate) if (scan is null && scanned != long.MinValue && Stopwatch.GetElapsedTime(scanned) < TimeSpan.FromSeconds(20)) return false;
        try { return await ScanAsync().WaitAsync(atMost, ct); }
        catch (TimeoutException) { return false; }
    }

    /// <summary>Starts a scan, or joins the one that is running.</summary>
    private Task<bool> ScanAsync()
    {
        lock (gate)
        {
            if (gone) return Task.FromResult(false);
            return scan ??= Scan();
        }
    }

    private async Task<bool> Scan()
    {
        await Task.Yield();
        var clock = Stopwatch.StartNew();
        try
        {
            var found = await Sta.Run("apps", AppScan.Run).WaitAsync(TimeSpan.FromSeconds(60));
            // A scan that finds almost nothing is a shell in trouble, not a PC without apps.
            if (found.Entries.Count < 5 && catalog.Entries.Count > found.Entries.Count) return false;
            var same = names.Count == found.Names.Count && names.ToHashSet().SetEquals(found.Names);
            catalog = found;
            if (!same) names = found.Names;
            Log.Info("apps", $"{found.Entries.Count} entries in {clock.ElapsedMilliseconds} ms{(same ? "" : ", names changed")}");
            Save(found);
            if (!same) Changed?.Invoke();
            return true;
        }
        catch (Exception e) { Log.Error("apps.scan", e); return false; }
        finally { lock (gate) { scan = null; scanned = Stopwatch.GetTimestamp(); } }
    }

    private void Save(AppCatalog found)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllText(temp, found.Save(), new UTF8Encoding(false));
            File.Move(temp, file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("apps.save", e); }
    }

    /// <summary>An installer writes to the Start menu. A few quiet seconds later its app is in the list.</summary>
    private void Watch()
    {
        foreach (var root in AppScan.MenuFolders)
            try
            {
                if (!Directory.Exists(root)) continue;
                var w = new FileSystemWatcher(root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                void Soon(object _, FileSystemEventArgs e) { try { if (!gone) again.Change(TimeSpan.FromSeconds(5), TimeSpan.FromHours(4)); } catch (ObjectDisposedException) { } }
                w.Created += Soon; w.Deleted += Soon; w.Renamed += (s, e) => Soon(s, e);
                lock (gate)
                {
                    if (gone) { w.Dispose(); return; }
                    watchers.Add(w);
                }
                w.EnableRaisingEvents = true;
            }
            catch (Exception e) { Log.Error("apps.watch", e); }
    }

    public void Dispose()
    {
        lock (gate) { gone = true; foreach (var w in watchers) w.Dispose(); watchers.Clear(); }
        again.Dispose();
    }
}
