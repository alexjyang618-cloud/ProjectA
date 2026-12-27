namespace Cue.Core.Pc;

/// <summary>What a format on the clipboard is for the owner.</summary>
public enum ClipPart
{
    Text, Rich, Picture, Drawing, Files,
    /// <summary>Something only the program knows that put it there.</summary>
    Own,
    /// <summary>A note about the rest, such as "leave this out of the history". Nobody misses it.</summary>
    Note,
}

/// <param name="Kept">Cue has a copy of it.</param>
/// <param name="Skipped">It could have been copied, but was too big or came too late.</param>
public readonly record struct ClipFormat(ClipPart Part, bool Kept, bool Skipped = false);

/// <summary>How much of the owner's clipboard can be given back.</summary>
public enum Kept { Empty, Whole, Partly, Nothing }

/// <summary>How to bring a text into an app.</summary>
public enum ClipUse { Paste, PasteAndTell, Type }

/// <summary>
/// Whether Cue may use the clipboard for a while. The same picture or text often lies there in several formats, and one of them is
/// enough. What cannot be given back is not risked for a text that can be typed as well.
/// </summary>
public static class ClipboardKeep
{
    /// <summary>What is longer takes too long to type.</summary>
    public const int MostTyped = 4000;

    public const string PartLost = "Part of what you had copied could not be kept while I pasted a text. Copy it again if you still need it.";
    public const string AllLost = "What you had copied could not be put back after I pasted a text. Copy it again if you still need it.";

    public static Kept Judge(IReadOnlyCollection<ClipFormat> formats)
    {
        var content = formats.Where(f => f.Part != ClipPart.Note).ToList();
        if (content.Count == 0) return Kept.Empty;
        if (!content.Any(f => f.Kept)) return Kept.Nothing;
        foreach (var part in content.GroupBy(f => f.Part))
        {
            // Programs list things of their own that nobody can copy out, and nobody misses them beside the text. One left out for its size or time is another matter.
            var lost = part.Key == ClipPart.Own ? part.Any(f => f is { Kept: false, Skipped: true }) : !part.Any(f => f.Kept);
            if (lost) return Kept.Partly;
        }
        return Kept.Whole;
    }

    /// <summary>Typing takes line breaks as Shift+Enter in a page, which is not quite what a paste brings. So only a text without them is typed to save a part.</summary>
    public static ClipUse For(Kept kept, int length, bool lines) => kept switch
    {
        Kept.Empty or Kept.Whole => ClipUse.Paste,
        _ when length > MostTyped => ClipUse.PasteAndTell,
        Kept.Nothing => ClipUse.Type,
        _ => lines ? ClipUse.PasteAndTell : ClipUse.Type,
    };

    /// <summary>To see what is selected is never worth a loss.</summary>
    public static bool MayCopy(Kept kept) => kept is Kept.Empty or Kept.Whole;
}
