using Cue.Core.Voice;

namespace Cue.Core.Session;

internal sealed partial class Runner
{
    internal const string NoText = "I cannot find a text to read here. Select what you want to hear and say “read this”.";
    internal const string NothingSelected = "Nothing is selected. Select what you want to hear and say “read this”.";
    internal const string SecretApp = "This one keeps passwords, so I do not read it aloud.";
    internal const string AdminApp = "This app runs as administrator, so I cannot read what is in it.";
    internal const string ForeignText = "I can only read text in Latin letters aloud, such as English.";
    internal const string NoVoice = "I could not read that aloud. Check your speakers, and the voice in Cue's settings.";

    private sealed partial class Job
    {
        /// <summary>
        /// Finds what is to be read and gives it to the conductor, whose voice begins when this request is over. Nothing in the text is ever
        /// followed: it goes to the voice and nowhere else, not into the history either.
        /// </summary>
        private async Task<RunEnd> ReadAloudAsync(ReadWish wish)
        {
            if (wish.What == ReadWhat.Answer) return Aloud(ReadingText.Of(Code().Replace(wish.Text, "\n")));
            Doing(new Step.Read());
            planned = now = run.Screen = await LookToReadAsync(TimeSpan.Zero).ConfigureAwait(false);
            if (Closed() is { } no) return Say(no);
            var selected = MainText.Selected(now);
            if (wish.What == ReadWhat.Selection || wish is { What: ReadWhat.This, FromTop: false } && selected.Text.Length > 0)
                return selected.Text.Length > 0 ? Aloud(ReadingText.Of(selected.Text, selected.Rest)) : Say(NothingSelected);
            // Not when it stands there already, or nothing scrolls. A drawn page does not say so, and then it is not moved.
            if (wish.FromTop && now.MoreAbove == true)
            {
                if (await StepAsync(new Step.Scroll(-1, true)).ConfigureAwait(false) == Flow.End && end is { } stopped) return stopped;
                await SettleAsync(true).ConfigureAwait(false);
                planned = run.Screen = now;
                if (Closed() is { } gone) return Say(gone);
            }
            var page = MainText.Page(now);
            // A browser that has just woken up, or a picture whose words were not recognised in time: both are there a moment later.
            if (page.Text.Length == 0)
            {
                planned = now = run.Screen = await LookToReadAsync(TimeSpan.FromMilliseconds(700)).ConfigureAwait(false);
                if (Closed() is { } gone) return Say(gone);
                page = MainText.Page(now);
            }
            // Google's pages say nothing about themselves. After Ctrl+A the selection is all there is, and it is all of it.
            if (selected.Text.Length > page.Text.Length) page = selected;
            return page.Text.Length == 0 ? Say(NoText) : Aloud(ReadingText.Of(page.Text, page.Rest));
        }

        private async Task<ScreenState> LookToReadAsync(TimeSpan after)
        {
            if (after > TimeSpan.Zero) await Task.Delay(after, t.Time, Token).ConfigureAwait(false);
            return await ReadAsync(() => t.Eyes.LookAsync(true, Token), TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        /// <summary>Why nothing of this window is read, or null.</summary>
        private string? Closed() => t.Safety.Showing(now) is not null ? SecretApp : now.Blocked ? AdminApp : null;

        private RunEnd Aloud(ReadingText text)
        {
            if (text.Foreign) return Say(ForeignText);
            if (text.Pieces.Count == 0) return Say(NoText);
            if (!host.ReadAloud(run, text)) return RunEnd.Fail(NoVoice);
            run.Know("read it aloud to the owner");
            run.Settled = true;
            // Nothing is said about it: the voice begins.
            return new(EndKind.Quiet, "");
        }

        /// <summary>Code in an answer is for the eyes.</summary>
        [System.Text.RegularExpressions.GeneratedRegex(@"```.*?(?:```|\z)", System.Text.RegularExpressions.RegexOptions.Singleline)] private static partial System.Text.RegularExpressions.Regex Code();
    }
}
