using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cue.Core.Scenes;

/// <summary>
/// Finds the full path of what a window shows from the little that Windows tells: its title, its command line, a cloud
/// address, an app's own list of folders. The disk is asked through a function, so the rules can be tested anywhere.
/// </summary>
public static class DocumentPaths
{
    /// <summary>Full paths on a command line, also when a path with spaces was passed without quotes (as Windows does for text files).</summary>
    public static IReadOnlyList<string> OnCommandLine(string line)
    {
        var found = new List<string>();
        void Add(string s) { s = s.Trim(); if (IsFull(s) && !found.Contains(s, StringComparer.OrdinalIgnoreCase)) found.Add(s); }
        var args = Split(line).Skip(1).ToList();
        for (int i = 0; i < args.Count; i++)
        {
            var (text, start, quoted) = args[i];
            if (!IsFull(text)) continue;
            Add(text);
            if (!quoted) Add(line[start..]);
        }
        return found;
    }

    public static bool IsFull(string path) => path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';

    private static IEnumerable<(string Text, int Start, bool Quoted)> Split(string line)
    {
        var i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && line[i] is ' ' or '\t') i++;
            if (i >= line.Length) yield break;
            int start = i;
            bool inside = false, quoted = line[i] == '"';
            var sb = new StringBuilder();
            for (; i < line.Length && (inside || line[i] is not (' ' or '\t')); i++)
                if (line[i] == '"') inside = !inside; else sb.Append(line[i]);
            yield return (sb.ToString(), start, quoted);
        }
    }

    /// <summary>
    /// The local copy of a file that Office names by its cloud address: "https://d.docs.live.net/1234/Documents/a.docx" is
    /// "Documents\a.docx" in one of the synced folders. How much of the address is the account differs, so every ending is tried, longest first.
    /// </summary>
    public static string? Synced(string address, IEnumerable<string> roots, Func<string, bool> exists)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        var parts = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (parts.Any(p => p is ".." or "." || p.Contains('\\') || p.Contains(':'))) return null;
        foreach (var root in roots.Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            for (int skip = 0; skip < parts.Length; skip++)
            {
                var path = root.TrimEnd('\\') + "\\" + string.Join('\\', parts.Skip(skip));
                if (exists(path)) return path;
            }
        return null;
    }

    /// <summary>The folder a code editor window shows. Titles hold only its name ("a.cs - projecta - Visual Studio Code"), the editor's own list holds the path.</summary>
    /// <param name="folders">Folders the editor has opened, last used first.</param>
    public static string? CodeFolder(string title, IEnumerable<string> folders)
    {
        var t = Titles.Plain(title);
        var app = t.LastIndexOf(" - ", StringComparison.Ordinal);
        if (app <= 0) return null;
        // Behind the folder there may be a profile's name, so every place in the title counts, whole names only.
        var names = " - " + t[..app].TrimStart('●', ' ') + " - ";
        string? best = null;
        foreach (var f in folders)
        {
            var name = Titles.Leaf(f);
            if (name.EndsWith(".code-workspace", StringComparison.OrdinalIgnoreCase)) name = name[..^15] + " (Workspace)";
            if (name.Length > 0 && names.Contains($" - {name} - ", StringComparison.OrdinalIgnoreCase) && (best is null || Titles.Leaf(f).Length > Titles.Leaf(best).Length)) best = f;
        }
        return best;
    }

    /// <summary>"file:///c%3A/Users/me/x" as VS Code stores folders, as a path. Null for folders on other computers.</summary>
    public static string? FromFileUri(string uri)
    {
        if (!uri.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) return null;
        var p = Uri.UnescapeDataString(uri[8..]).Replace('/', '\\');
        return IsFull(p) ? char.ToUpperInvariant(p[0]) + p[1..] : null;
    }

    /// <summary>A link that opens the same note again: Obsidian's title is "note - vault - Obsidian v1.8".</summary>
    /// <param name="config">The text of obsidian.json, which lists the vaults.</param>
    public static (string Link, string Note)? ObsidianNote(string title, string config)
    {
        try
        {
            if (JsonNode.Parse(config)?["vaults"] is not JsonObject vaults) return null;
            var t = Titles.Plain(title);
            var app = t.LastIndexOf(" - Obsidian", StringComparison.OrdinalIgnoreCase);
            if (app <= 0) return null;
            t = t[..app];
            var vault = vaults.Select(v => v.Value?["path"] is JsonValue p && p.TryGetValue<string>(out var s) ? Titles.Leaf(s) : "")
                .Where(n => n.Length > 0 && (t.Equals(n, StringComparison.OrdinalIgnoreCase) || t.EndsWith(" - " + n, StringComparison.OrdinalIgnoreCase))).MaxBy(n => n.Length);
            if (vault is null) return null;
            var note = t.Length > vault.Length ? t[..^(vault.Length + 3)] : "";
            // A tab without a note has a name like this; opening it would make a note called so.
            if (note is "New tab" or "Graph view") note = "";
            return ($"obsidian://open?vault={Uri.EscapeDataString(vault)}" + (note.Length > 0 ? "&file=" + Uri.EscapeDataString(note) : ""), note.Length > 0 ? note : vault);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }
}
