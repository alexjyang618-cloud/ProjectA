using System.Text;

namespace Cue.Core.Notes;

/// <summary>What was added to a file, so that exactly that can be taken away again.</summary>
internal sealed record Added(string Path, long Before, byte[] Bytes, byte[] Line, bool Created);

/// <summary>
/// Adds one line at the end of a note and takes it away again. Everything that was there stays byte for byte: nothing is read
/// into memory to be written back. While the line goes in, no other program can write, and one that is writing right now is
/// waited for by the caller, who tries again. Blocking.
/// </summary>
internal static class NoteFile
{
    /// <summary>The end of a file that is looked at for its line endings.</summary>
    private const int End = 64 * 1024, Most = 1024 * 1024;

    /// <param name="start">What a file that is not there yet begins with.</param>
    public static Added Append(string path, string line, Func<string> start)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var there = File.Exists(path);
        var first = there ? "" : start();
        using var file = new FileStream(path, there ? FileMode.Open : FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            if (first.Length > 0) file.Write(new UTF8Encoding(false).GetBytes(first));
            var before = file.Length;
            var code = Coding(file);
            var tail = code.GetString(Tail(file, End));
            var ends = tail.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var closed = tail.Length == 0 || tail[^1] is '\n' or '\r';
            // A file whose last line has no end gets none after the new line either.
            var bytes = code.GetBytes((closed ? "" : ends) + line + (closed ? ends : ""));
            try
            {
                file.Seek(0, SeekOrigin.End);
                file.Write(bytes);
                file.Flush(true);
            }
            catch (IOException) { try { file.SetLength(before); } catch (IOException) { } throw; }
            return new(path, before, bytes, code.GetBytes(line), !there && before == 0);
        }
        // A new file that could not be filled must not stand in the way of the template at the next try.
        catch (IOException) when (!there) { file.Dispose(); try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } throw; }
    }

    /// <summary>False, and nothing is changed, when the line is not the last one any more.</summary>
    public static bool Remove(Added was)
    {
        if (!File.Exists(was.Path)) return false;
        var empty = false;
        using (var file = new FileStream(was.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            var tail = Tail(file, was.Bytes.Length + 1024);
            long to;
            if (file.Length == was.Before + was.Bytes.Length && tail.AsSpan().EndsWith(was.Bytes)) to = was.Before;
            else
            {
                // Changed further up, or another program put an empty line after it.
                var end = tail.Length;
                while (end > 0 && tail[end - 1] is (byte)'\n' or (byte)'\r' or (byte)' ' or (byte)'\t') end--;
                var at = end - was.Line.Length;
                if (at < 0 || !tail.AsSpan(at, was.Line.Length).SequenceEqual(was.Line) || (at > 0 ? tail[at - 1] != (byte)'\n' : tail.Length < file.Length)) return false;
                to = file.Length - tail.Length + at;
            }
            file.SetLength(to);
            empty = to == 0;
        }
        // Cue made the file for this one line.
        if (empty && was.Created) try { File.Delete(was.Path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("notes", e); }
        return true;
    }

    /// <summary>The lines at the end of a file, up to a megabyte. None when it is not there.</summary>
    public static string[] Lines(string path)
    {
        if (!File.Exists(path)) return [];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Coding(file).GetString(Tail(file, Most)).Split('\n').Select(l => l.TrimEnd('\r').TrimStart('\uFEFF')).ToArray();
    }

    private static Encoding Coding(FileStream file)
    {
        file.Position = 0;
        return (file.ReadByte(), file.ReadByte()) switch { (0xFF, 0xFE) => new UnicodeEncoding(false, false), (0xFE, 0xFF) => new UnicodeEncoding(true, false), _ => new UTF8Encoding(false) };
    }

    private static byte[] Tail(FileStream file, int most)
    {
        var from = Math.Max(0, file.Length - most);
        from += from % 2;           // two bytes a letter in UTF-16
        file.Position = from;
        var bytes = new byte[Math.Max(0, file.Length - from)];
        file.ReadExactly(bytes);
        return bytes;
    }
}
