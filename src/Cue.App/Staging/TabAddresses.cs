using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Cue.Core;
using Cue.Core.Scenes;

namespace Cue.App.Staging;

/// <summary>
/// Finds the addresses of tabs that are not in front. Browsers tell other programs only their names; showing each tab in
/// turn would flicker and steal focus. But the browser keeps a list of visited pages with name and address on this PC, so
/// the newest visit with exactly that name is the page. A tab with no such visit is left out rather than guessed.
/// Uses the SQLite that is part of Windows, read-only and without locks, so the browser never notices.
/// </summary>
internal static class TabAddresses
{
    private const int MostTitles = 40;

    private static IEnumerable<string> Files(string exe)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var root = exe switch
        {
            "chrome.exe" => Path.Combine(local, @"Google\Chrome\User Data"),
            "msedge.exe" => Path.Combine(local, @"Microsoft\Edge\User Data"),
            "brave.exe" => Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"),
            "vivaldi.exe" => Path.Combine(local, @"Vivaldi\User Data"),
            "chromium.exe" => Path.Combine(local, @"Chromium\User Data"),
            "opera.exe" => Path.Combine(roaming, @"Opera Software\Opera Stable"),
            _ => "",
        };
        if (root.Length == 0 || !Directory.Exists(root)) return [];
        return new[] { root, Path.Combine(root, "Default") }.Concat(Directory.EnumerateDirectories(root, "Profile *")).Select(d => Path.Combine(d, "History")).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).Take(6);
    }

    /// <summary>Name to addresses, newest visit first. Blocking: a big history takes some tens of milliseconds.</summary>
    public static Dictionary<string, List<string>> Find(string exe, IReadOnlyCollection<string> titles)
    {
        var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var wanted = titles.Where(t => !Titles.IsBlankPage(t)).Distinct().Take(MostTitles).ToList();
        if (wanted.Count == 0) return found;
        var rows = new List<(string Title, string Url, long Time)>();
        foreach (var file in Files(exe))
        {
            try { rows.AddRange(Query(file, wanted)); }
            catch (Exception e) when (e is IOException or DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException) { Log.Error("scenes tabs", e); }
        }
        foreach (var (title, url, _) in rows.OrderByDescending(r => r.Time))
        {
            if (!found.TryGetValue(title, out var list)) found[title] = list = [];
            if (list.Count < 20) list.Add(url);
        }
        return found;
    }

    internal static List<(string Title, string Url, long Time)> Query(string file, IReadOnlyList<string> titles)
    {
        var rows = new List<(string, string, long)>();
        // immutable: read the file as it is, with no lock at all, although the browser has it open.
        var uri = "file:" + Uri.EscapeDataString(file.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":") + "?mode=ro&immutable=1";
        if (file.Length > 1 && file[1] == ':') uri = "file:///" + uri[5..];
        nint db = 0, statement = 0;
        try
        {
            if (sqlite3_open_v2(Utf8(uri), out db, OPEN_READONLY | OPEN_URI, 0) != 0) return rows;
            var sql = $"SELECT title, url, last_visit_time FROM urls WHERE title IN ({string.Join(',', titles.Select(_ => "?"))}) AND url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT 400";
            if (sqlite3_prepare_v2(db, Utf8(sql), -1, out statement, 0) != 0) return rows;
            for (int i = 0; i < titles.Count; i++)
            {
                var text = Encoding.UTF8.GetBytes(titles[i]);
                sqlite3_bind_text(statement, i + 1, text, text.Length, TRANSIENT);
            }
            while (sqlite3_step(statement) == ROW) rows.Add((Text(statement, 0), Text(statement, 1), sqlite3_column_int64(statement, 2)));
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
