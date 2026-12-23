using System.Globalization;

namespace Cue.Core.Pc;

/// <summary>Questions for the Windows Search index in its own SQL. Every word comes from Words.Split, so it is letters and digits only.</summary>
public static class SearchSql
{
    /// <summary>The columns, in this order: path, size, modified, created, item type.</summary>
    public const string Columns = "System.ItemPathDisplay, System.Size, System.DateModified, System.DateCreated, System.ItemType";

    /// <param name="roots">Folders to stay in.</param>
    /// <param name="likeOnly">Leaves out CONTAINS, for an index that does not take it on names.</param>
    /// <param name="inside">Looks for the words in the files' text instead of their names.</param>
    public static string Build(FindQuery q, IEnumerable<string> roots, int most = 200, bool likeOnly = false, bool inside = false)
    {
        var where = new List<string>();
        var scopes = roots.Select(r => $"SCOPE='file:{r.Replace('\\', '/').TrimEnd('/').Replace("'", "''")}'").ToList();
        if (scopes.Count > 0) where.Add(Or(scopes));
        if (inside)
            where.Add($"CONTAINS(*, '{string.Join(" AND ", q.Words.Select(w => $"\"{w}*\""))}')");
        else
            foreach (var word in q.Words)
            {
                var w = word.Length > 3 && word.EndsWith('s') ? word[..^1] : word;
                // CONTAINS is fast and forgives accents; LIKE finds the word inside a longer one.
                where.Add(likeOnly ? $"System.FileName LIKE '%{w}%'" : Or([$"System.FileName LIKE '%{w}%'", $"CONTAINS(System.FileName, '\"{w}*\"')", $"System.ItemFolderNameDisplay LIKE '%{w}%'"]));
            }
        if (q.FoldersOnly) where.Add("System.ItemType = 'Directory'");
        else if (q.Endings.Count > 0) where.Add(Or(q.Endings.Select(e => $"System.FileExtension = '.{e}'").ToList()));
        if (q.From is { } from) where.Add(q.Arrived ? $"System.DateCreated >= '{Utc(from)}'" : Or([$"System.DateModified >= '{Utc(from)}'", $"System.DateCreated >= '{Utc(from)}'"]));
        if (q.To is { } to) where.Add(q.Arrived ? $"System.DateCreated < '{Utc(to)}'" : Or([$"System.DateModified < '{Utc(to)}'", $"System.DateCreated < '{Utc(to)}'"]));
        var order = q.Order switch { FindOrder.Largest => "System.Size DESC", FindOrder.Oldest => "System.DateModified ASC", _ when q.Arrived => "System.DateCreated DESC", _ => "System.DateModified DESC" };
        var filter = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";
        return $"SELECT TOP {most.ToString(CultureInfo.InvariantCulture)} {Columns} FROM SystemIndex{filter} ORDER BY {order}";
    }

    private static string Or(IReadOnlyList<string> parts) => parts.Count == 1 ? parts[0] : "(" + string.Join(" OR ", parts) + ")";
    private static string Utc(DateTime local) => DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
