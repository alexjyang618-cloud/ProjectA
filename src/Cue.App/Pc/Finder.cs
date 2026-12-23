using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>
/// Finds files by what the owner says about them. Two searches run at the same time: the Windows Search index, which knows
/// everything but is some seconds behind and may be switched off, and a short walk through the folders people use, which sees the
/// file that was saved a moment ago.
/// </summary>
internal static class Finder
{
    private static readonly TimeSpan IndexLimit = TimeSpan.FromSeconds(2.5), WalkLimit = TimeSpan.FromSeconds(1.6);
    private const int MaxWalked = 80_000, MaxHits = 4_000;

    public static async Task<StepResult> DoAsync(string said, CancellationToken ct)
    {
        if (Words.Split(said).Count == 0) return StepResult.Miss("there was nothing to look for");
        var now = DateTime.Now;
        var found = await SearchAsync(said, now, ct);
        var about = Words.Short(said, 60);
        return found.Hits.Count == 0
            ? new(false, $"found no file for \"{about}\"", "Looked at names in Downloads, Desktop, Documents, Pictures, Videos, Music and OneDrive, and in the Windows index. Try fewer or other words, or ask the owner.")
            : StepResult.Did($"found {found.Hits.Count} {(found.Hits.Count == 1 ? "match" : "matches")} for \"{about}\"", FindRank.Text(found, now));
    }

    public static async Task<FindRank.Outcome> SearchAsync(string said, DateTime now, CancellationToken ct)
    {
        var query = FindQuery.Parse(said, now);
        var inPlace = Folders.InPlace();
        var hits = new ConcurrentBag<FileHit>();
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var walk = WalkAsync(query, hits, enough.Token);
        await IndexAsync(query, hits, false, ct);
        // The walk starts with Downloads and the desktop, so what the index has not seen yet comes up within moments.
        if (hits.IsEmpty) await walk; else await Task.WhenAny(walk, Task.Delay(500, ct));
        var outcome = Choose();
        if (outcome.Hits.Count == 0 || outcome.Note.Length > 0) { await walk; outcome = Choose(); }
        enough.Cancel();
        ct.ThrowIfCancellationRequested();
        if (outcome.Hits.Count > 0 && outcome.Note.Length == 0) return outcome;

        // Nothing meets every condition. Ask the index again with the name alone, and for files with the words in their text.
        if (query.Words.Count > 0)
        {
            var wide = query with { From = null, To = null, Place = null, Endings = [], Screenshots = false };
            await Task.WhenAll(IndexAsync(wide, hits, false, ct), IndexAsync(query with { Place = null }, hits, true, ct));
            outcome = Choose();
        }
        return outcome;

        FindRank.Outcome Choose()
        {
            var o = FindRank.Choose(query, hits, now, inPlace);
            // The index remembers files that are gone.
            var there = o.Hits.Where(f => f.IsFolder ? Directory.Exists(f.Path) : File.Exists(f.Path)).ToList();
            return there.Count == o.Hits.Count ? o : there.Count > 0 ? o with { Hits = there }
                : FindRank.Choose(query, hits.Where(h => !o.Hits.Contains(h)).ToList(), now, inPlace);
        }
    }

    // ---- the index ----

    private static async Task IndexAsync(FindQuery query, ConcurrentBag<FileHit> hits, bool inside, CancellationToken ct)
    {
        if (inside && query.Words.Count == 0) return;
        try
        {
            var roots = Folders.Personal().Prepend(Folders.Home).ToList();
            roots = roots.Where((r, i) => i == 0 || !Folders.Inside(r, roots[0])).ToList();
            var rows = await Sta.Run("index", () => Ask(query, roots, inside)).WaitAsync(IndexLimit, ct);
            foreach (var r in rows) hits.Add(r);
        }
        catch (TimeoutException) { Log.Info("find.index", "no answer in time"); }
        // Switched off, still building, or a PC without it: the walk has to do.
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("find.index", e.InnerException ?? e); }
    }

    internal static List<FileHit> Ask(FindQuery query, List<string> roots, bool inside)
    {
        // ADO through its automation interface: part of Windows, and it needs no package here.
        var connection = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection", true)!)!;
        try
        {
            Set(connection, "ConnectionTimeout", 2);
            Set(connection, "CommandTimeout", 2);
            Call(connection, "Open", "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            object? rows;
            try { rows = Call(connection, "Execute", SearchSql.Build(query, roots, inside: inside)); }
            catch (Exception e) when (!inside && (e.InnerException ?? e) is COMException) { rows = Call(connection, "Execute", SearchSql.Build(query, roots, likeOnly: true)); }
            return rows is null ? [] : Rows(rows, inside);
        }
        finally
        {
            try { Call(connection, "Close"); } catch (Exception e) when (e is TargetInvocationException or COMException) { }
            Marshal.FinalReleaseComObject(connection);
        }
    }

    private static List<FileHit> Rows(object rows, bool inside)
    {
        var list = new List<FileHit>();
        try
        {
            if (Get(rows, "EOF") is true) return list;
            // All rows in one call: columns first, then rows.
            if (Call(rows, "GetRows") is not Array table || table.Rank != 2) return list;
            for (int i = table.GetLowerBound(1); i <= table.GetUpperBound(1); i++)
            {
                object? At(int column) => table.GetValue(table.GetLowerBound(0) + column, i) is { } v and not DBNull ? v : null;
                if (At(0) is not string { Length: > 3 } path || path[1] is not (':' or '\\')) continue;
                var size = At(1) is { } s ? Convert.ToInt64(s, System.Globalization.CultureInfo.InvariantCulture) : 0;
                DateTime Local(object? v) => v is DateTime d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() : default;
                list.Add(new(path, size, Local(At(2)), Local(At(3)), At(4) is "Directory", inside));
            }
        }
        finally { Marshal.FinalReleaseComObject(rows); }
        return list;
    }

    private static object? Call(object o, string name, params object[] args) => o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args, System.Globalization.CultureInfo.InvariantCulture);
    private static object? Get(object o, string name) => o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null, System.Globalization.CultureInfo.InvariantCulture);
    private static void Set(object o, string name, object value) => o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, [value], System.Globalization.CultureInfo.InvariantCulture);

    // ---- the walk ----

    /// <summary>Level by level from the personal folders, so the files on top come first. Stops at the time or the count, whichever is first.</summary>
    private static async Task WalkAsync(FindQuery query, ConcurrentBag<FileHit> hits, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        // A thread of its own: a disk that sleeps or a network folder can hold one read for many seconds.
        var work = Sta.Run("walk", () => { Walk(query, hits, token); return true; });
        try { await work.WaitAsync(WalkLimit, ct); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException) { }
        catch (Exception e) { Log.Error("find.walk", e); }
        finally { stop.Cancel(); }
    }

    private static void Walk(FindQuery query, ConcurrentBag<FileHit> hits, CancellationToken stop)
    {
        var clock = Stopwatch.StartNew();
        var level = new Queue<(string Path, int Depth)>(Folders.Personal().Append(Folders.Home).Select(p => (p, 0)));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, ReturnSpecialDirectories = false };
        int walked = 0, kept = 0;
        while (level.TryDequeue(out var at))
        {
            if (!seen.Add(at.Path)) continue;
            try
            {
                foreach (var f in new DirectoryInfo(at.Path).EnumerateFileSystemInfos("*", options))
                {
                    if (stop.IsCancellationRequested || ++walked > MaxWalked || kept > MaxHits || clock.Elapsed > WalkLimit) return;
                    var isFolder = (f.Attributes & FileAttributes.Directory) != 0;
                    if (isFolder)
                    {
                        if (FindRank.SkipFolder(f.Name)) continue;
                        // Links can lead in circles. OneDrive's folders carry the same mark but lead nowhere else.
                        if (at.Depth < 7 && ((f.Attributes & FileAttributes.ReparsePoint) == 0 || f.LinkTarget is null)) level.Enqueue((f.FullName, at.Depth + 1));
                    }
                    if (!FindRank.Loose(query, f.Name, isFolder)) continue;
                    hits.Add(new(f.FullName, f is FileInfo file ? file.Length : 0, f.LastWriteTime, f.CreationTime, isFolder));
                    kept++;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
    }
}
