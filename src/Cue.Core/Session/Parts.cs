namespace Cue.Core.Session;

/// <summary>
/// Puts the parts of a page together that were read while it was scrolled. Only lines that both parts show are left out, never lines that
/// merely look alike: three people can have the same number, and without one of them every number after it belongs to the wrong person.
/// </summary>
internal static class Parts
{
    /// <summary>Between two parts that do not touch. Claude goes by it, so it must not look like a line of the list.</summary>
    internal const string Gap = "[... lines in between may be missing here ...]";

    /// <summary>These lines stand in the page as they are, one after the other.</summary>
    public static bool Holds(string known, string part) => At(Lines(known), Lines(part)) >= 0;

    /// <param name="top">The new part is the beginning of the page.</param>
    /// <param name="up">It stands further up than the part that was read last.</param>
    public static string Join(string known, string part, bool top = false, bool up = false)
    {
        var (a, b) = (Lines(known), Lines(part));
        if (b.Length == 0 || At(a, b) >= 0) return known;
        if (a.Length == 0 || At(b, a) >= 0) return part;
        // What was skipped before, such as rows 15 to 17 between two long jumps.
        for (var g = Array.IndexOf(a, Gap); g >= 0; g = Array.IndexOf(a, Gap, g + 1))
        {
            var (left, right) = (a[..g], a[(g + 1)..]);
            var (after, before) = (Follow(left, b), Follow(b, right));
            if (after is null && before is null) continue;
            string[] start = after ?? [.. left, Gap, .. b];
            return Text(Follow(start, right) ?? [.. start, Gap, .. right]);
        }
        // One row that is the same can be enough, so the wrong end must not be tried when the direction is known.
        if (!up && Follow(a, b) is { } on) return Text(on);
        if (Follow(b, a) is { } above) return Text(above);
        // Somewhere between what was read before and what was read last.
        if (up && !top && Array.LastIndexOf(a, Gap) is >= 0 and var last) return Text([.. a[..last], Gap, .. b, Gap, .. a[(last + 1)..]]);
        return Text(top || up ? [.. b, Gap, .. a] : [.. a, Gap, .. b]);
    }

    /// <summary>
    /// The second right after the first, when the end of the one is the beginning of the other. A heading that stays on top and a line that
    /// stays at the bottom are in both parts and in neither place. Null: they do not touch.
    /// </summary>
    private static string[]? Follow(string[] first, string[] second)
    {
        if (Shared(first, second) is > 0 and var n) return [.. first, .. second[n..]];
        var head = Same(first, second);
        var foot = Same([.. first.Reverse()], [.. second.Reverse()]);
        foreach (var (h, f) in ((int, int)[])[(head, 0), (0, foot), (head, foot)])
        {
            if (h + f == 0 || h + f >= Math.Min(first.Length, second.Length)) continue;
            var (upper, lower) = (first[..^f], second[h..]);
            if (Shared(upper, lower) is > 0 and var m) return [.. upper, .. lower[m..]];
        }
        return null;
    }

    /// <summary>How many lines at the end of the first are the first lines of the second. A page of scrolling repeats at least one row, so one is enough, but a number alone may be chance.</summary>
    private static int Shared(string[] first, string[] second)
    {
        for (var n = Math.Min(first.Length, second.Length); n > 0; n--)
            if (first.AsSpan(first.Length - n).SequenceEqual(second.AsSpan(0, n)) && (n > 1 || first[^1].Any(char.IsLetter))) return n;
        return 0;
    }

    private static int Same(string[] a, string[] b)
    {
        var n = 0;
        while (n < a.Length && n < b.Length && a[n] == b[n]) n++;
        return n;
    }

    private static int At(string[] all, string[] part)
    {
        for (var i = 0; i + part.Length <= all.Length; i++) if (all.AsSpan(i, part.Length).SequenceEqual(part)) return i;
        return -1;
    }

    private static string[] Lines(string s) => [.. s.ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd())];
    private static string Text(string[] lines) => string.Join('\n', lines);
}
