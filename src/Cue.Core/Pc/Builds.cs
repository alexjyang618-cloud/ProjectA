namespace Cue.Core.Pc;

/// <summary>This Cue beside the one that is installed. Newer also when none is, or when what is there is no Cue that works.</summary>
public enum Standing { Newer, Same, Older }

/// <summary>What a Cue does that has just been started.</summary>
public enum Arrival
{
    /// <summary>None runs: it is Cue now.</summary>
    Start,
    /// <summary>It asks the running one to leave and takes its place: an update.</summary>
    Replace,
    /// <summary>It asks the running one to open its typing box, and goes.</summary>
    Knock,
    /// <summary>The same, and the running one says that this was an older Cue.</summary>
    KnockAsOlder,
}

/// <summary>A Cue.exe may lie in Downloads for months, or come out of a test. Only a newer one may take the place of the installed Cue.</summary>
public static class Builds
{
    /// <param name="installed">The version of the installed program file; null or without a number when there is none.</param>
    public static Standing Compare(string? mine, string? installed) =>
        Number(installed) is not { } there ? Standing.Newer
        // A build that does not know its own number may not push another one out.
        : Number(mine) is not { } here ? Standing.Older
        : here.CompareTo(there) switch { > 0 => Standing.Newer, 0 => Standing.Same, _ => Standing.Older };

    /// <param name="first">No other Cue runs.</param>
    /// <param name="passing">This one runs from Downloads, a temporary folder or a zip.</param>
    /// <param name="ownData">Started with "--data": a Cue for a test, which is no update.</param>
    public static Arrival Arrive(bool first, bool passing, bool ownData, Standing standing) =>
        first ? Arrival.Start
        : !passing || ownData || standing == Standing.Same ? Arrival.Knock
        : standing == Standing.Newer ? Arrival.Replace : Arrival.KnockAsOlder;

    /// <summary>Three numbers count; the fourth is always 0. "0.2.65+446ecc0" and "0.2.65.0" are the same build. 0.0.0 is what a file without a version says.</summary>
    private static (int, int, int)? Number(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().TrimStart('v').Split('+', '-', ' ')[0].Split('.');
        Span<int> n = [0, 0, 0];
        for (var i = 0; i < Math.Min(3, parts.Length); i++) if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, null, out n[i])) return null;
        return (n[0], n[1], n[2]) is var all && all == (0, 0, 0) ? null : all;
    }
}

/// <summary>What Windows' own lists say about starting with Windows.</summary>
public static class StartupEntry
{
    /// <param name="line">The value in the Run key, or null when there is none.</param>
    /// <param name="approved">The value that Task Manager keeps beside it: an odd first byte is "disabled". There is none until somebody has switched it there.</param>
    public static bool Works(string? line, byte[]? approved, Func<string, bool> exists) =>
        Program(line) is { } exe && (approved is not { Length: > 0 } || (approved[0] & 1) == 0) && exists(exe);

    /// <summary>The program in a line such as "C:\...\Cue.exe" --startup, with or without quotation marks.</summary>
    public static string? Program(string? line)
    {
        line = line?.Trim() ?? "";
        if (line.StartsWith('"')) return line.IndexOf('"', 1) is > 1 and var end ? line[1..end] : null;
        var exe = line.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? line[..(exe + 4)] : null;
    }
}
