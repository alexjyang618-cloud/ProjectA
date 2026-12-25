using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace Cue.Core.Session;

/// <summary>
/// A small JSON file that is never left half written. The version before stays beside it as .bak, a broken one as .broken.
/// Not to be opened is not the same as empty: a file that is there but could not be read is read again before it is written, and
/// nothing is written over it until that has worked.
/// </summary>
internal static class SmallFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Files that could not be read, each with the list its reader got instead.</summary>
    private static readonly ConcurrentDictionary<string, object> unread = new();

    public static string Backup(string path) => path + ".bak";

    /// <summary>What the file holds. Broken, or held by another program for longer than a moment: what its last good version held.</summary>
    public static List<T> Read<T>(string path)
    {
        string? text;
        try { text = Text(path, 5); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("file", e);
            var instead = Last<T>(path);
            unread[path] = instead;
            return [.. instead];
        }
        unread.TryRemove(path, out _);
        if (text is null) return [];
        var items = Items<T>(text, out var damaged);
        if (damaged) KeepBroken(path, path + ".broken");
        return items ?? Last<T>(path);
    }

    /// <summary>The file is there, could not be read yet, and holds more than its reader knows.</summary>
    public static bool Unread(string path) => unread.ContainsKey(path);

    /// <summary>False when the disk refused. The caller goes on with what it has in memory.</summary>
    public static bool Write<T>(string path, IReadOnlyList<T> items) => Write(path, items, out _);

    /// <param name="whole">Set when the file could not be read before and now was: the list with what the file held as well.</param>
    public static bool Write<T>(string path, IReadOnlyList<T> items, out List<T>? whole)
    {
        whole = null;
        try
        {
            if (unread.TryGetValue(path, out var given)) items = whole = Joined(path, items, given as List<T> ?? []);
            WriteWhole(path, JsonSerializer.SerializeToUtf8Bytes(items, Options));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("file", e); return false; }
    }

    /// <summary>What is in the file, without what was taken away since the start and with what was added.</summary>
    private static List<T> Joined<T>(string path, IReadOnlyList<T> items, List<T> given)
    {
        var text = Text(path, 3);
        List<T>? held = null;
        if (text is not null)
        {
            held = Items<T>(text, out var damaged);
            if (damaged) KeepBroken(path, path + ".broken");
        }
        unread.TryRemove(path, out _);
        if (held is null) return [.. items];
        return [.. held.Where(x => !given.Contains(x) || items.Contains(x)), .. items.Where(x => !given.Contains(x) && !held.Contains(x))];
    }

    private static List<T> Last<T>(string path)
    {
        try { return Text(Backup(path), 2) is { } text ? Items<T>(text, out _) ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Null when this is no list at all. One entry that cannot be read costs only itself.</summary>
    private static List<T>? Items<T>(string text, out bool damaged)
    {
        damaged = false;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Null) return [];
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { damaged = true; return null; }
            var items = new List<T>();
            foreach (var x in doc.RootElement.EnumerateArray())
                try { if (x.Deserialize<T>(Options) is { } item) items.Add(item); }
                catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException) { damaged = true; }
            return items;
        }
        catch (JsonException e) { Log.Error("file", e); damaged = true; return null; }
    }

    // ---- for every file that Cue writes whole ----

    /// <summary>
    /// The text of a file, or null when there is none. Virus scanners, backups and sync programs hold a file for a moment, so it is
    /// tried a few times: 5 tries take half a second. Then the error goes to the caller.
    /// </summary>
    public static string? Text(string path, int tries)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return Retried(tries, () =>
            {
                // Whoever else has it open may keep it open: it is only ever replaced whole.
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                return reader.ReadToEnd();
            });
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// <summary>First beside the old file, down to the disk, then in its place. The old one becomes the .bak, unless it is broken itself. Throws when the disk refuses.</summary>
    public static void WriteWhole(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Retried(4, () =>
        {
            using var file = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None);
            file.Write(bytes);
            // Without this a power cut can leave a file of the right length with nothing in it.
            file.Flush(true);
            return true;
        });
        KeepLast(path, bytes);
        Retried(4, () => { File.Move(path + ".tmp", path, true); return true; });
    }

    private static void KeepLast(string path, byte[] next)
    {
        try
        {
            if (!File.Exists(path)) return;
            var old = File.ReadAllBytes(path);
            // Nothing changed: the version before stays the version before.
            if (old.AsSpan().SequenceEqual(next)) return;
            // Broken, or a list where there should be fields: that must not take the place of a good one.
            if (Kind(old) != Kind(next)) return;
            File.Copy(path, Backup(path), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Error("file backup", e); }
    }

    private static JsonValueKind Kind(byte[] json)
    {
        // Notepad may have put a mark in front.
        var text = json.AsMemory(json.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0);
        using var doc = JsonDocument.Parse(text, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return doc.RootElement.ValueKind;
    }

    public static void KeepBroken(string path, string to)
    {
        try { File.Copy(path, to, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("file", e); }
    }

    private static T Retried<T>(int tries, Func<T> work)
    {
        for (var n = 1; ; n++)
            try { return work(); }
            catch (Exception e) when (n < tries && e is (UnauthorizedAccessException or IOException) and not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(15 << n); }
    }
}
