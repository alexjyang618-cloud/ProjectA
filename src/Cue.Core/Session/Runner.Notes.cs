using Cue.Core.Notes;

namespace Cue.Core.Session;

internal sealed partial class Runner
{
    public NoteBook? Notes { get => tools.Router.Notes; set => tools.Router.Notes = value; }

    private sealed partial class Job
    {
        private const string LaterOn = "Choose a folder in Settings, Memory, and it goes there.";
        private const string NotKept = "I could not save the note: the disk may be full. I have it only until Cue closes.";

        /// <summary>Quick notes, without Claude. The owner is asked at most once where they go.</summary>
        private async Task<RunEnd?> NotesAsync(InstantAct act)
        {
            if (t.Router.Notes is not { } book) return null;
            if (act == InstantAct.UndoNote) return Say(await book.UndoAsync(Token).ConfigureAwait(false) switch
            {
                NoteUndo.Done => "The note is gone.",
                NoteUndo.Changed => "Your note is not the last line any more, so I left it as it is.",
                _ => "I could not change your notes just now. Try it again in a moment.",
            });
            if (act == InstantAct.ReadNotes) return ReadBack(await book.TodayAsync(Token).ConfigureAwait(false));

            var text = NoteWords.Of(run.Request) ?? "";
            if (text.Length == 0)
            {
                text = NoteWords.Answer(await WithOwnerAsync("What should the note say?", null, false).ConfigureAwait(false) ?? "");
                if (!text.Any(char.IsLetterOrDigit)) return Say("I noted nothing. You can say it in one go: note, call the bank.");
            }
            if (!book.Chosen)
            {
                bool there;
                try { there = await PlaceAsync(book).ConfigureAwait(false); }
                // The owner went on to something else while the question was open. The note stays.
                catch (OperationCanceledException) { book.Keep(text); throw; }
                if (!there) return Say(book.Keep(text) ? "I kept the note. " + LaterOn : NotKept);
            }
            var (end, older) = await book.AddAsync(text, Token).ConfigureAwait(false);
            return Say(end switch
            {
                NoteEnd.Written => (book.Where() is { } where ? $"Noted in {where}." : "Noted.") + (older == 0 ? "" : older == 1 ? " The note that was waiting is in too." : $" The {older} notes that were waiting are in too."),
                NoteEnd.Gone => "I cannot find your notes folder right now, so I kept the note. It goes in when the folder is back, or choose another one in Settings, Memory.",
                NoteEnd.Unsafe => NotKept,
                _ => "I could not write to your notes just now, so I kept the note. I will add it as soon as I can.",
            });
        }

        /// <summary>The one vault there is, or the one the owner names, or a folder in their documents. False: it is still open.</summary>
        private async Task<bool> PlaceAsync(NoteBook book)
        {
            var vaults = await book.VaultsAsync(Token).ConfigureAwait(false);
            if (vaults.Count == 1) { book.Choose(vaults[0].Path); return true; }
            // Beside a running request nobody can be asked (its number is 0). The next note does that.
            if (run.Id == 0 || !book.AskNow()) return false;
            if (vaults.Count == 0)
            {
                if (await WithOwnerAsync("Shall I keep your notes in a folder called Notes, in your documents?", null, true).ConfigureAwait(false) != "yes") return false;
                book.Choose(book.Usual);
                return true;
            }
            var some = vaults.Take(4).Select(v => v.Name).ToList();
            var answer = await WithOwnerAsync($"Which vault are your notes for: {string.Join(", ", some.SkipLast(1))} or {some[^1]}?", null, false).ConfigureAwait(false);
            if (answer is null || NoteBook.Meant(answer, vaults) is not { } vault) return false;
            book.Choose(vault.Path);
            return true;
        }

        /// <summary>
        /// The notes are read aloud and shown. What Cue "said", which Claude may see with a later request, is only how many there are:
        /// the lines come from a file that others may sync into.
        /// </summary>
        private RunEnd ReadBack(IReadOnlyList<TodaysNote>? notes)
        {
            if (notes is null) return Say("I could not read today's notes just now. Try it again in a moment.");
            if (notes.Count == 0) return Say("You have not noted anything with me today.");
            const int aloud = 5, most = 100;
            var count = notes.Count == 1 ? "You have one note from today." : $"You have {notes.Count} notes from today.";
            run.Card = string.Join('\n', notes.TakeLast(most).Select(n => $"- **{n.Time}** {n.Text}"));
            run.Said = run.Line = count; run.Mode = Mode.Answer;
            host.Changed(run);
            var said = notes.TakeLast(aloud).Select(n => n.Text.TrimEnd('.') + (n.Text[^1] is '?' or '!' ? "" : "."));
            host.Speak(run, count + (notes.Count > aloud ? $" The last {aloud}: " : " ") + string.Join(' ', said));
            return new(EndKind.Done, count);
        }
    }
}
