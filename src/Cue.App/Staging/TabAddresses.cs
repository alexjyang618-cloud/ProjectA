using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Cue.Core;
using Cue.Core.Scenes;

namespace Cue.App.Staging;

/// <summary>What to look for in a browser's list of visited pages.</summary>
/// <param name="Titles">The names of open tabs, letter by letter.</param>
/// <param name="Addresses">Addresses that pages gave themselves: does the list have them?</param>
/// <param name="AllSince">Also every page of this last stretch of time, for a browser whose tabs do not carry the names of their pages.</param>
internal sealed record Lookup(IReadOnlyList<string> Titles, IReadOnlyList<string> Addresses, TimeSpan? AllSince = null);

/// <summary>
/// Finds the addresses of tabs that are not in front. Browsers tell other programs only their names; showing each tab in
/// turn would flicker and steal focus. But the browser keeps a list of visited pages with name and address on this PC.
/// Which visit is which tab is decided in TabPages. Uses the SQLite that is part of Windows, read-only and without locks,
/// so the browser never notices.
/// </summary>
internal static class TabAddresses
{
    private const int MostTitles = 40, MostAddresses = 12, MostRows = 400, MostRecent = 4000;

    /// <param name="Profile">The folder of the profile, as in "Profile 1".</param>
    private sealed record Source(string File, string Profile, bool Firefox);

    private static List<Source> Files(string exe)
    {
        var found = exe == "firefox.exe"
            ? BrowserFiles.FirefoxProfiles().Select(d => new Source(Path.Combine(d, "places.sqlite"), Path.GetFileName(d), true))
            : BrowserFiles.Root(exe) is not { } root ? []
            : new[] { root, Path.Combine(root, "Default") }.Concat(Directory.EnumerateDirectories(root, "Profile *")).Select(d => new Source(Path.Combine(d, "History"), Path.GetFileName(d), false));
        return [.. found.Where(s => File.Exists(s.File)).OrderByDescending(s => File.GetLastWriteTimeUtc(s.File)).Take(6)];
    }

    /// <summary>The browser's list is where it should be. Does not open it.</summary>
    public static bool Has(string exe) => Files(exe).Count > 0;

    /// <summary>The visits that could be one of the open tabs, newest first. Blocking: a big history takes some tens of milliseconds.</summary>
    /// <param name="profile">The profile of the window, when it is known: a page that only another one has visited is not in it.</param>
    public static IReadOnlyList<Visit> Visits(string exe, string profile, Lookup asked)
    {
        var titles = asked.Titles.Where(t => !Titles.IsBlankPage(t)).Distinct().Take(MostTitles).ToList();
        // The list has an address with and without the place within the page.
        var addresses = asked.Addresses.SelectMany(a => new[] { a, a.Split('#')[0] }).Distinct().Take(MostAddresses).ToList();
        var files = Files(exe);
        if (profile.Length > 0 && files.Where(f => f.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } own) files = own;
        var rows = new List<Visit>();
        foreach (var file in files)
        {
            try
            {
                if (titles.Count > 0) rows.AddRange(Query(file, "title", titles));
                if (addresses.Count > 0) rows.AddRange(Query(file, "url", addresses));
                if (asked.AllSince is { } since) rows.AddRange(Query(file, "", [], DateTime.UtcNow - since));
            }
            catch (Exception e) when (e is IOException or DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException) { Log.Error("scenes tabs", e); }
        }
        return [.. rows.OrderByDescending(r => r.At)];
    }

    /// <summary>Name to addresses, newest visit first, in all profiles.</summary>
    public static Dictionary<string, List<string>> Find(string exe, IReadOnlyCollection<string> titles) =>
        Visits(exe, "", new([.. titles], [])).GroupBy(v => v.Title, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(v => v.Url).Take(20).ToList(), StringComparer.Ordinal);

    private static List<Visit> Query(Source file, string column, IReadOnlyList<string> wanted, DateTime? since = null)
    {
        var rows = new List<Visit>();
        // immutable: read the file as it is, with no lock at all, although the browser has it open.
        var uri = "file:" + Uri.EscapeDataString(file.File.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":") + "?mode=ro&immutable=1";
        if (file.File.Length > 1 && file.File[1] == ':') uri = "file:///" + uri[5..];
        nint db = 0, statement = 0;
        try
        {
            if (sqlite3_open_v2(Utf8(uri), out db, OPEN_READONLY | OPEN_URI, 0) != 0) return rows;
            // Chromium counts millionths of a second from 1601, Firefox from 1970.
            var (table, time) = file.Firefox ? ("moz_places", "last_visit_date") : ("urls", "last_visit_time");
            var start = file.Firefox ? DateTime.UnixEpoch : DateTime.FromFileTimeUtc(0);
            var which = since is { } from ? $"{time} > {(from - start).Ticks / 10} AND hidden = 0" : $"{column} IN ({string.Join(',', wanted.Select(_ => "?"))})";
            var sql = $"SELECT title, url, {time} FROM {table} WHERE {which} AND url LIKE 'http%' ORDER BY {time} DESC LIMIT {(since is null ? MostRows : MostRecent)}";
            if (sqlite3_prepare_v2(db, Utf8(sql), -1, out statement, 0) != 0) return rows;
            for (int i = 0; i < wanted.Count; i++)
            {
                var text = Encoding.UTF8.GetBytes(wanted[i]);
                sqlite3_bind_text(statement, i + 1, text, text.Length, TRANSIENT);
            }
            // A damaged time must not throw away the page.
            while (sqlite3_step(statement) == ROW) rows.Add(new(Text(statement, 0), Text(statement, 1), start.AddTicks(Math.Clamp(sqlite3_column_int64(statement, 2), 0, 100_000_000_000_000_000) * 10)));
        }
        finally
        {
            if (statement != 0) sqlite3_finalize(statement);
            if (db != 0) sqlite3_close(db);
        }
        return rows;
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");
    private static string Text(nint statement, int column) => Marshal.PtrToStringUTF8(sqlite3_column_text(statement, column)) ?? "";

    private const string Sqlite = "winsqlite3";
    private const int OPEN_READONLY = 1, OPEN_URI = 0x40, ROW = 100;
    private static readonly nint TRANSIENT = -1;
    [DllImport(Sqlite)] private static extern int sqlite3_open_v2(byte[] file, out nint db, int flags, nint vfs);
    [DllImport(Sqlite)] private static extern int sqlite3_close(nint db);
    [DllImport(Sqlite)] private static extern int sqlite3_prepare_v2(nint db, byte[] sql, int length, out nint statement, nint tail);
    [DllImport(Sqlite)] private static extern int sqlite3_bind_text(nint statement, int index, byte[] text, int length, nint destructor);
    [DllImport(Sqlite)] private static extern int sqlite3_step(nint statement);
    [DllImport(Sqlite)] private static extern nint sqlite3_column_text(nint statement, int column);
    [DllImport(Sqlite)] private static extern long sqlite3_column_int64(nint statement, int column);
    [DllImport(Sqlite)] private static extern int sqlite3_finalize(nint statement);
}
