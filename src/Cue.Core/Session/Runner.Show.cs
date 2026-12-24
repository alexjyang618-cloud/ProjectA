using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>
/// "Show me how": Cue puts a ring where the owner has to click, waits until they have, and looks again. It presses nothing itself.
/// </summary>
internal sealed partial class Runner
{
    internal const string WasIt = "That was it.";

    private sealed partial class Job
    {
        /// <summary>The last thing this answer did was a ring, and the owner has done what it showed.</summary>
        private bool showed;
        private string shownLast = "";
        private int shows;
        private long walkSince;

        private async Task<Flow> ShowAsync(Step.Show show)
        {
            var caption = Clean.Line(show.Caption, 120);
            if (ShowMe.Ends(caption)) { Spoke(caption); finished = true; return Flow.End; }
            var spoken = spoke;
            (spoke, showed) = (false, false);
            if (show.N is { } number && planned.Find(number) is { } numbered && ShowMe.Named(caption, numbered, planned.Controls) is { } named) show = show with { N = named.N };
            if (shows == 0) walkSince = t.Time.GetTimestamp();
            if (++shows > Limits.Shows || t.Time.GetElapsedTime(walkSince) > Limits.Walk) { end = RunEnd.Pause("That is as far as I show the way in one go." + Going); return Flow.End; }
            var aim = await AimAsync(show).ConfigureAwait(false);
            if (aim.Step is not Step.Show aimed) return aim.Old ? Stale(aim.Why) : Miss(aim.Why, NotFound);
            var on = aim.On;
            Halt();
            // Showing presses nothing, whatever the button is called, so there is nothing to ask.
            if (Judged(aimed, on) is { Ruling: Ruling.Refuse } no) return Miss(no.What, no.What);
            var control = aimed.N is { } n ? on.Find(n) : null;
            // A place in a picture has no size. The ring there is as large as a button.
            var place = control?.Box ?? Around(picture!.ToScreen(aimed.X, aimed.Y));

            (run.Mode, run.Doing, run.Line, run.Walk) = (Mode.Acting, Core.Doing.Showing, Words.Doing(aimed, on), true);
            // It is done as soon as the owner says so, or something new: then this is no job that was stopped halfway.
            run.Settled = true;
            host.Acting(run, false, false);
            Shown came;
            // The owner may take their time, and it does not count against the request.
            using (budget.Pause())
            {
                // Out of sight, the ring says nothing. Then the words stand under the orb.
                using var guide = host.Guide(run, new Mark(caption, place, on, control), seen => { run.Line = seen ? Words.Doing(aimed, on) : caption; host.Changed(run); });
                if (guide is null) { run.Settled = false; return Miss("showing is not possible right now: say where it is instead", "I cannot show it right now."); }
                host.Changed(run);
                if (!spoken) host.Speak(run, caption);
                do came = await guide.NextAsync(Token).ConfigureAwait(false);
                while (came == Shown.Elsewhere && control is not null && await StandsAsync(control, on).ConfigureAwait(false));
            }
            run.Settled = false;
            var where = Words.Did(aimed, on);
            var fact = came switch
            {
                Shown.Done => $"showed \"{caption}\" and the owner did it",
                Shown.Elsewhere => $"showed \"{caption}\", but the owner did something else: go by what is on the screen now",
                _ => $"showed \"{caption}\", and the owner left it at that",
            };
            run.Know(fact);
            run.Worked(aimed, fact);
            run.Did(where);
            if (came == Shown.Nothing) { end = new(EndKind.Quiet, ""); return Flow.End; }

            // The owner did it, so it is not known what: a new page, another window, or only a box that is ticked.
            (changed, fresh, pictureOld, moved, wantLook, arrival, approved, lastDone, lastField) = (true, false, true, true, true, null, null, aimed, null);
            run.Said = "";
            (run.Mode, run.Doing, run.Line) = (Mode.Thinking, Core.Doing.Nothing, "");
            host.Changed(run);
            if (came == Shown.Elsewhere) return Flow.Again;
            (showed, shownLast) = (true, control?.Label ?? "");
            return Flow.Next;
        }

        /// <summary>
        /// The owner asked to be shown, and Claude writes the click itself: what it wanted to press is what they have to press. Keys and what else
        /// has no place on the screen cannot be shown, and null says so.
        /// </summary>
        private Step.Show? Instead(Step step)
        {
            string Name(int n, string? label) => Words.Cut(planned.Find(n)?.Label is { Length: > 0 } name ? name : label ?? "", 50);
            return step switch
            {
                Step.Click c => new(c.N, $"{(c.Kind switch { ClickKind.Double => "Double-click", ClickKind.Right => "Right-click", _ => "Click" })} {(Name(c.N, c.Label) is { Length: > 0 } name ? name : "here")}"),
                Step.Type { N: { } n } x => new(n, $"Type {Words.Cut(x.Text.ReplaceLineEndings(" "), 50)} here"),
                Step.Pick p => new(p.N, $"Choose {Words.Cut(p.Option, 50)} here"),
                Step.Check k => new(k.N, k.On ? "Tick this" : "Clear this"),
                Step.Point p => new(null, $"Click {Words.Cut(p.Name, 50)}", p.X, p.Y),
                _ => null,
            };
        }

        private Flow NotTheirs() => Stale("the owner wants to do it themselves, so nothing was pressed. show the control, or say which keys to press");

        /// <summary>A click on an empty place, or a look into another window and back: the ring still says what is to do, so Claude is not asked.</summary>
        private async Task<bool> StandsAsync(Control control, ScreenState on)
        {
            await SettleAsync(false).ConfigureAwait(false);
            return Aim.Stands(control, on, now);
        }

        private static Box Around((double X, double Y) at) => new(at.X - 20, at.Y - 20, 40, 40);

        /// <summary>
        /// "done" in a walk. Right after a ring it holds only when the owner asked where one thing is, and this was it: the quick model takes the
        /// first click for the whole way now and then. The end of a walk is said in one short line. Null: an end like any other.
        /// </summary>
        private Flow? WalkOver()
        {
            if (showed && ShowMe.Found(run.Request, shownLast)) { end = new(EndKind.Quiet, ""); return Flow.End; }
            if (showed) { run.Hint("the owner has done it: show what is next. Only when nothing is left, say \"That was it.\""); return Flow.Again; }
            if (run.Said.Length == 0 && run.Card.Length == 0) Spoke(WasIt);
            return null;
        }
    }
}
