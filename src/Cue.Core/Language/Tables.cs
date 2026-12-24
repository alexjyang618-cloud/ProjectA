namespace Cue.Core.Language;

/// <summary>
/// A table that was copied: one line for a row, tabs between its cells. A sheet gives all of itself like this, whatever its window shows,
/// so it is the list a job works through. One that is too long is cut after a row and says so: a list that lost its middle looks complete.
/// </summary>
internal static class Tables
{
    /// <summary>As much as is kept of a page.</summary>
    public const int Most = 30_000;

    public static bool Is(string text)
    {
        var lines = text.Split('\n').Where(l => l.Trim().Length > 0).ToList();
        return lines.Count >= 3 && lines.Count(l => l.Contains('\t')) >= lines.Count * 0.8;
    }

    /// <returns>Whole rows only. Rows: how many they are, or null when nothing was cut.</returns>
    public static (string Text, int? Rows) Fit(string text, int most = Most)
    {
        if (text.Length <= most) return (text, null);
        var end = text.LastIndexOf('\n', most);
        // One endless row: better a part of it than nothing.
        if (end <= 0) end = most;
        return (text[..end], text[..end].Split('\n').Length);
    }
}
