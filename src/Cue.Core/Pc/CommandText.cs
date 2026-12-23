using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

/// <summary>Keeps the start and the end of a long output, so a command that writes without end costs no memory.</summary>
public sealed class OutputCap(int most)
{
    private readonly int head = most * 2 / 3, tail = most - most * 2 / 3;
    private readonly StringBuilder first = new(), last = new();
    private readonly Lock gate = new();
    private long total;

    public void Add(ReadOnlySpan<char> text)
    {
        lock (gate)
        {
            total += text.Length;
            var room = Math.Min(head - first.Length, text.Length);
            if (room > 0) { first.Append(text[..room]); text = text[room..]; }
            if (text.Length == 0) return;
            if (text.Length > tail) text = text[^tail..];
            last.Append(text);
            if (last.Length > tail * 2) last.Remove(0, last.Length - tail);
        }
    }

    /// <summary>The text, or its start and end with a note of how much is missing between them.</summary>
    /// <param name="limit">At most this many characters, when that is less than the cap.</param>
    public string Text(int? limit = null)
    {
        lock (gate)
        {
            var cap = Math.Min(limit ?? most, most);
            if (total <= cap) return CommandText.Clean(first.ToString() + last);
            cap = Math.Max(0, cap - 45);
            var start = first.ToString(0, Math.Min(first.Length, cap * 2 / 3));
            var room = Math.Min(last.Length, cap - cap * 2 / 3);
            var end = last.ToString(last.Length - room, room);
            return CommandText.Clean($"{start}\n... {total - start.Length - end.Length} characters left out ...\n{end}");
        }
    }
}

/// <summary>The PowerShell side of "run": what goes in front of a command, and how its result reads.</summary>
public static partial class CommandText
{
    /// <summary>
    /// Text comes out as UTF-8 and wide enough that tables are not cut, and no progress bars are written. A console that takes none
    /// of this is fine too.
    /// </summary>
    public static string Wrap(string command) =>
        "$ProgressPreference='SilentlyContinue'\n"
        + "try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false; $OutputEncoding = [Console]::OutputEncoding } catch { }\n"
        + "try { $Host.UI.RawUI.BufferSize = New-Object Management.Automation.Host.Size 200, 3000 } catch { }\n"
        + command;

    [GeneratedRegex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07]*(?:\x07|\x1B\\))")] private static partial Regex Ansi();
    [GeneratedRegex(@"[ \t]+(?=\n|$)")] private static partial Regex Trailing();
    [GeneratedRegex(@"\n{3,}")] private static partial Regex Gaps();

    /// <summary>Without colour codes, padding and runs of empty lines: they cost tokens and say nothing.</summary>
    public static string Clean(string text)
    {
        var s = Ansi().Replace(text.Replace("\r\n", "\n").Replace('\r', '\n'), "").Replace("\0", "").Replace("\uFEFF", "");
        return Gaps().Replace(Trailing().Replace(s, ""), "\n\n").Trim('\n');
    }

    /// <summary>What the next turn reads.</summary>
    public static string Report(string output, string errors, int? exit)
    {
        var sb = new StringBuilder(output);
        if (errors.Length > 0) sb.Append(sb.Length > 0 ? "\n\n" : "").Append("Errors:\n").Append(errors);
        if (exit is { } e and not 0 and not 1) sb.Append(sb.Length > 0 ? "\n" : "").Append("Exit code ").Append(e);
        return sb.Length > 0 ? sb.ToString() : exit is null ? "(no output before it was stopped)" : "(no output)";
    }
}

/// <summary>How "up", "down" and a number change the volume, in percent.</summary>
public static class VolumeMath
{
    public const int Step = 10;
    public static int Next(int now, int? level, VolumeMove move) => Math.Clamp(move switch
    {
        VolumeMove.Set => level ?? now,
        VolumeMove.Up => now + Math.Abs(level ?? Step),
        VolumeMove.Down => now - Math.Abs(level ?? Step),
        _ => now,
    }, 0, 100);
}
