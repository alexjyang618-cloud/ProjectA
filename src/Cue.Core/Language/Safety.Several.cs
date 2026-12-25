namespace Cue.Core.Language;

/// <summary>
/// Which rows are chosen after clicks with Ctrl or Shift, so that the question for a Delete that follows names all of them and not only the
/// last one. The list itself says it too, but only once it is read again, and not every program does.
/// </summary>
public sealed partial class Safety
{
    private static bool Listed(string role) => role is "row" or "listitem" or "treeitem" or "checkbox";

    /// <summary>
    /// The screen was read again. What was chosen is let go, unless this click adds to it in the same window: then it is kept under its new numbers.
    /// A row that scrolled away stays with the number it had, since only its name is ever shown.
    /// </summary>
    private void Choosing(Step step, ScreenState seen)
    {
        if (step is not Step.Click { Held: not HeldKey.None } || last is null || last.Handle != seen.Handle || last.Title != seen.Title || blurred) { picked.Clear(); open = blurred = false; return; }
        for (var i = 0; i < picked.Count; i++)
        {
            var was = picked[i];
            picked[i] = seen.Controls.FirstOrDefault(c => c.Role == was.Role && c.Label == was.Label) ?? was with { N = 0 };
        }
    }

    private void Chose(Control item, HeldKey held, ScreenState seen)
    {
        // The owner, or a step that nobody saw, may have chosen some before.
        if (picked.Count == 0 && item.Role != "checkbox") picked.AddRange(seen.Controls.Where(c => c.On == true && c.N != item.N && Listed(c.Role) && c.Role != "checkbox"));
        if (held == HeldKey.Ctrl)
        {
            // Ctrl on one that is chosen lets it go.
            if (picked.RemoveAll(c => c.N == item.N) == 0) picked.Add(item);
            return;
        }
        // Everything from the one that was clicked last. When that one is not known, the start of the list: too many names are better than too few.
        var rows = seen.Controls.Where(c => c.Role == item.Role).ToList();
        int to = rows.FindIndex(c => c.N == item.N), from = picked.Count > 0 ? rows.FindIndex(c => c.N == picked[^1].N) : -1;
        // The other end scrolled away: what lies between is chosen too, and no name of it is known here.
        if (from < 0) { open |= picked.Count > 0; from = 0; }
        if (item.Role != "checkbox") picked.Clear();
        foreach (var row in rows.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1)) if (picked.TrueForAll(c => c.N != row.N)) picked.Add(row);
        // The next Shift+click counts from the same one.
        if (rows[from] is var anchor && picked.RemoveAll(c => c.N == anchor.N) > 0) picked.Add(anchor);
    }
}
