using System.Text.Json;

namespace Cue.Core.Session;

/// <summary>A small JSON file that is never left half written. A broken one is kept beside it and counts as empty.</summary>
internal static class SmallFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static List<T> Read<T>(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), Options)?.Where(x => x is not null).ToList() ?? [];
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            Log.Error("file", e);
            try { File.Copy(path, path + ".broken", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("file", e); return []; }
    }

    /// <summary>False when the disk refused. The caller goes on with what it has in memory.</summary>
    public static bool Write<T>(string path, IReadOnlyList<T> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(items, Options));
            File.Move(path + ".tmp", path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("file", e); return false; }
    }
}
