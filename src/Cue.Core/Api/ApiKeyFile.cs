using System.Text;

namespace Cue.Core.Api;

/// <summary>
/// The owner's API key, in a file of its own and never in settings.json: that file is shown to people and copied to other PCs. How it is
/// made unreadable for others is the caller's part (Windows does it for the signed-in user), so that this can be tested anywhere.
/// </summary>
public sealed class ApiKeyFile(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
{
    private readonly Lock gate = new();
    private (DateTime Written, long Size, string? Key)? known;

    /// <summary>True when there is a file, even one that this Windows user cannot read.</summary>
    public bool Exists => File.Exists(path);

    /// <summary>Null when there is none, or when it cannot be read. Only a file that changed is read again.</summary>
    public string? Read()
    {
        lock (gate)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists) { known = null; return null; }
                if (known is { } k && k.Written == file.LastWriteTimeUtc && k.Size == file.Length) return k.Key;
                string? key = null;
                var bytes = File.ReadAllBytes(path);
                try { key = Encoding.UTF8.GetString(unprotect(bytes)).Trim(); }
                // Copied from another PC, or written by another user.
                catch (Exception e) { Log.Error("api key", e); }
                known = (file.LastWriteTimeUtc, file.Length, key);
                return key;
            }
            // Held by another program for a moment.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("api key", e); return known?.Key; }
        }
    }

    /// <summary>Throws IOException or UnauthorizedAccessException when the disk refuses. No copy of the key before it stays behind.</summary>
    public void Write(string key)
    {
        var bytes = protect(Encoding.UTF8.GetBytes(key.Trim()));
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var fresh = path + ".new";
            File.WriteAllBytes(fresh, bytes);
            File.Move(fresh, path, overwrite: true);
            known = null;
        }
    }

    public void Remove() { lock (gate) { File.Delete(path); known = null; } }

    /// <summary>A key is letters, digits and signs. Anything else came along when it was copied.</summary>
    public static bool Sound(string key) => key.Length is > 0 and < 1000 && key.All(c => c is > ' ' and <= '~');
}
