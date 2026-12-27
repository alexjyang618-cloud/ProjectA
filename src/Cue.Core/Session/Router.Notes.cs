using Cue.Core.Notes;

namespace Cue.Core.Session;

public sealed partial class Router
{
    /// <summary>The owner's quick notes. Without them, or with notes switched off, these sentences go to Claude as they always did.</summary>
    public NoteBook? Notes { get; set; }

    /// <summary>"Note: call the bank", "what did I note today", "undo that note". The words themselves are read again by the runner.</summary>
    private Instant? Noted(string words)
    {
        if (Notes is not { On: true } book) return null;
        if (NoteWords.AsksBack(words)) return new Instant([], InstantAct.ReadNotes);
        if (NoteWords.TakesBack(words)) return book.CanUndo ? new Instant([], InstantAct.UndoNote) : null;
        // "Undo that" is about the note only when the note was the last thing that happened.
        if (NoteWords.TakesBackAnything(words))
            return book.CanUndo && recent.All.LastOrDefault() is { } last && clock.Now - last.At < TimeSpan.FromSeconds(60) && NoteWords.Of(last.Request) is not null ? new Instant([], InstantAct.UndoNote) : null;
        return NoteWords.Of(words) is null ? null : new Instant([], InstantAct.Note);
    }

    /// <summary>"Cancel that" right after a note was taken means the note. The words for it, or null.</summary>
    internal string? UndoNote(string words) =>
        Spoken.Phrase(Spoken.Clean(words)) is "cancel that" or "cancel it" && Noted("undo that") is not null ? "undo that note" : null;
}
