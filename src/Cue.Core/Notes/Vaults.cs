using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cue.Core.Notes;

/// <summary>Where notes can be on this PC: Obsidian's own list of its vaults, and the documents folder. Tests point it somewhere else.</summary>
public sealed record NotePlaces(string ObsidianList, string Documents)
{
    public static NotePlaces Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obsidian", "obsidian.json"),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
}

/// <summary>A folder that notes can go into.</summary>
public sealed record Vault(string Path, string Name);

/// <summary>Reads what Obsidian keeps about its vaults and their daily notes. Only reads. Blocking: call it on a worker.</summary>
internal static partial class Vaults
{
    private const int MostText = 256 * 1024;

    /// <summary>The vaults that are on this PC now, the one used last first.</summary>
    public static IReadOnlyList<Vault> Find(NotePlaces places)
    {
        if (Json(places.ObsidianList) is not { } root || !root.TryGetProperty("vaults", out var all) || all.ValueKind != JsonValueKind.Object) return [];
        // Obsidian's help and its sandbox are kept beside the list, and nobody looks for notes there.
        var own = Path.GetDirectoryName(places.ObsidianList) ?? "";
        var found = new List<(string Path, long At)>();
        foreach (var v in all.EnumerateObject().Take(200))
        {
            if (Text(v.Value, "path") is not { Length: > 0 } path || Inside(own, path) || !Is(path)) continue;
            found.Add((path, v.Value.TryGetProperty("ts", out var ts) && ts.ValueKind == JsonValueKind.Number && ts.TryGetInt64(out var at) ? at : 0));
        }
        var vaults = found.OrderByDescending(f => f.At).DistinctBy(f => Key(f.Path)).Select(f => new Vault(f.Path, NameOf(f.Path))).ToList();
        // Two vaults called "Notes" are told apart by the folder they are in.
        return [.. vaults.Select(v => vaults.Count(o => o.Name.Equals(v.Name, StringComparison.OrdinalIgnoreCase)) > 1 && Path.GetDirectoryName(v.Path) is { Length: > 0 } above ? v with { Name = $"{v.Name} in {NameOf(above)}" } : v)];
    }

    public static bool Is(string folder)
    {
        try { return Directory.Exists(Path.Combine(folder, ".obsidian")); }
        catch (ArgumentException) { return false; }
    }

    public static string NameOf(string folder) => folder.TrimEnd('\\', '/') is { Length: > 0 } path ? path[(path.LastIndexOfAny(['\\', '/']) + 1)..] : folder;

    /// <summary>The file for a day: as the vault's own daily notes are set up, or YYYY-MM-DD.md at the top of any other folder.</summary>
    /// <returns>The path, and what a new file starts with.</returns>
    public static (string Path, Func<string> Start) Daily(string folder, DateTime day)
    {
        var set = Json(Path.Combine(folder, ".obsidian", "daily-notes.json"));
        var name = File(Text(set, "format") is { Length: > 0 } format ? DayFormat.Write(format.Trim(), day) : null) ?? DayFormat.Write(DayFormat.Usual, day)!;
        var into = Under(folder, Text(set, "folder") ?? "") ?? folder;
        var path = Path.Combine(into, name.Replace('/', Path.DirectorySeparatorChar) + (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? "" : ".md"));
        return (path, () => Template(folder, Text(set, "template") ?? "", Path.GetFileNameWithoutExtension(path), day));
    }

    /// <summary>A name that Windows takes, with "/" for folders in it. Null: the format gives none.</summary>
    private static string? File(string? name)
    {
        if (name is null || name.Length > 150) return null;
        return name.Split('/').All(part => part.Length > 0 && part.Trim() == part && part[^1] != '.' && !part.Any(c => c < ' ' || "<>:\"\\|?*".Contains(c))) ? name : null;
    }

    /// <summary>A path as Obsidian writes it, from the top of the vault. Null when it leads out of the vault.</summary>
    private static string? Under(string folder, string relative)
    {
        try
        {
            var path = Path.GetFullPath(Path.Combine(folder, relative.Trim().Trim('/', '\\').Replace('/', Path.DirectorySeparatorChar)));
            return Key(path) == Key(folder) || Inside(folder, path) ? path : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    /// <summary>
    /// The vault's template with its date, time and title filled in, as Obsidian does it. Empty when there is none, or when it is a
    /// template that runs code (Templater) or has a date that Cue cannot write: half a template would be worse than none.
    /// </summary>
    private static string Template(string folder, string template, string title, DateTime day)
    {
        if (template.Trim().Length == 0 || Under(folder, template.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? template : template + ".md") is not { } path) return "";
        if (Read(path) is not { } text || text.Contains("<%", StringComparison.Ordinal)) return "";
        var whole = true;
        text = Field().Replace(text, m =>
        {
            if (m.Groups[1].Value.Equals("title", StringComparison.OrdinalIgnoreCase)) return title;
            var usual = m.Groups[1].Value.Equals("time", StringComparison.OrdinalIgnoreCase) ? "HH:mm" : DayFormat.Usual;
            if (DayFormat.Write(m.Groups[2].Success ? m.Groups[2].Value.Trim() : usual, day, hours: true) is { } said) return said;
            whole = false;
            return "";
        });
        return whole ? text : "";
    }

    private static JsonElement? Json(string path)
    {
        try { return Read(path) is { } text && JsonDocument.Parse(text).RootElement is { ValueKind: JsonValueKind.Object } root ? root : null; }
        catch (JsonException e) { Log.Error("notes", e); return null; }
    }

    private static string? Text(JsonElement? from, string name) =>
        from is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Read so that Obsidian can go on writing it. Null when it is not there, too long, or cannot be read.</summary>
    private static string? Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return file.Length > MostText ? null : new StreamReader(file).ReadToEnd();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Log.Error("notes", e); return null; }
    }

    private static bool Inside(string folder, string path) => folder.Length > 0 && Key(path).StartsWith(Key(folder) + "/", StringComparison.Ordinal);
    /// <summary>One spelling for a path. Windows does not tell big letters from small ones.</summary>
    internal static string Key(string path) => path.Replace('\\', '/').TrimEnd('/').ToLower(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\{\{\s*(title|date|time)\s*(?::([^{}]*))?\}\}", RegexOptions.IgnoreCase)] private static partial Regex Field();
}
