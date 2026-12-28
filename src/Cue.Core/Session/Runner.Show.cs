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
            var caption = Clean.Line(show.Caption, Caption);
            if (ShowMe.Ends(caption)) { Spoke(caption); finished = true; return Flow.End; }
            var spoken = spoke;
            (spoke, showed) = (false, false);
            if (show.N is { } number && planned.Find(number) is { } numbered && ShowMe.Named(caption, numbered, [.. planned.Controls, .. planned.Drawn]) is { } named) show = show with { N = named.N };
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
            // The owner clicks now, perhaps in another window, and Cue has to see what comes of it.
            run.Stays = false;
            host.Stay(run, 0);
            Shown came;
            // The owner may take their time, and it does not count against the request.
            using (budget.Pause())
            {
                // Out of sight, the ring says nothing. Then the words stand under the orb.
                using var guide = host.Guide(run, new Mark(caption, place, on, control), seen => { run.Line = seen ? Words.Doing(aimed, on) : caption; host.Changed(run); });
                if (guide is null) { run.Settled = false; return Miss("showing is not possible right now: say where it is instead", "I cannot show it right now."); }
                run.Rang = true;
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

        /// <summary>What a ring can say. Longer words are an answer.</summary>
        private const int Caption = 120;

        /// <summary>The clicks are the owner's: Cue shows, looks, opens what has to be open, and presses nothing.</summary>
        private bool Theirs => run.Way == Way.Theirs && !instantly;

        /// <summary>
        /// This step would do it for them. Named are the steps that do not, so that a new one is held back until somebody has thought about it.
        /// Timers and facts are Cue's own and touch no app.
        /// </summary>
        private bool Acts(Step step) => step switch
        {
            Step.Hover or Step.Show or Step.Look or Step.Read or Step.See or Step.Wait or Step.Say or Step.Card or Step.Ask or Step.Note or Step.Hard or Step.Done => false,
            Step.Find or Step.Search or Step.Calc or Step.Weather or Step.Clipboard or Step.Scene { Act: SceneAct.List } => false,
            Step.Timer or Step.Remind or Step.Cancel or Step.Remember or Step.Forget => false,
            // "Open a closed app or page yourself", unless that is what they want to be shown.
            Step.Open o => ShowMe.Opens(run.Request, o.What),
            Step.Go g => ShowMe.Opens(run.Request, Words.Host(g.Url).Split('.')[0]),
            Step.Web or Step.Focus => false,
            _ => true,
        };

        /// <summary>
        /// The owner asked to be shown, and Claude writes the step itself: what it wanted to press is what they have to press. Where there is no
        /// control for it, Claude hears which words say it.
        /// </summary>
        private async Task<Flow> InsteadAsync(Step step)
        {
            static string Name(Control c, string? label = null) => Words.Cut(c.Label.Length > 0 ? c.Label : label ?? "", 50);
            Task<Flow> At(Control c, string caption) => ShowAsync(new(c.N, caption));
            Control? Button(params string[] names) => planned.Controls.FirstOrDefault(c => c.Role == "window button" && names.Contains(c.Label.Trim().ToLowerInvariant()));
            bool Front(int n) => planned.Windows.FirstOrDefault(w => w.N == n) is { } w && w.Handle == planned.Handle;
            switch (step)
            {
                // Found as for a click: when number and name disagree, the name is meant.
                case Step.Click c:
                    var (control, why) = Aim.Named(c.N, c.Label, planned);
                    if (control is null) return Miss(why!, NotFound);
                    return await At(control, $"{(c.Kind switch { ClickKind.Double => "Double-click", ClickKind.Right => "Right-click", _ => c.Held == HeldKey.None ? "Click" : $"Hold {c.Held} and click" })} {(Name(control, c.Label) is { Length: > 0 } name ? name : "here")}").ConfigureAwait(false);
                case Step.Pick p:
                    var (list, lost) = ListOf(p);
                    return list is null ? Miss(lost!, NotFound) : await At(list, $"Choose {Words.Cut(p.Option, 50)} here").ConfigureAwait(false);
                case Step.Check k:
                    var (box, wrong) = Aim.Named(k.N, k.Label, planned);
                    return box is null ? Miss(wrong!, NotFound) : await At(box, k.On ? "Tick this" : "Clear this").ConfigureAwait(false);
                case Step.Type { N: { } n } x: return await ShowAsync(new(n, $"Type {Words.Cut(x.Text.ReplaceLineEndings(" "), 50)} here")).ConfigureAwait(false);
                case Step.Point p: return await ShowAsync(new(null, $"Click {Words.Cut(p.Name, 50)}", p.X, p.Y)).ConfigureAwait(false);
                // The tab in front has no number for its cross. Another one has to come to the front first.
                case Step.Close when TabMeant(step) is { } tab && planned.Find(tab.N) is { On: not true } other: return await At(other, $"Click {Name(other)}").ConfigureAwait(false);
                case Step.Close c when TabMeant(step) is null && Front(c.Window) && Button("close") is { } cross: return await At(cross, "Click Close").ConfigureAwait(false);
                case Step.Minimize { Window: { } n } when Front(n) && Button("minimize", "minimise") is { } small: return await At(small, "Click Minimize").ConfigureAwait(false);
                case Step.Snap { Slot: Slot.Full } s when Front(s.Window) && Button("maximize", "maximise") is { } large: return await At(large, "Click Maximize").ConfigureAwait(false);
                default: return NotTheirs(InWords(step));
            }
        }

        /// <summary>What the owner has to press for a step that has no control, or empty when nobody can say it for sure.</summary>
        private string InWords(Step step)
        {
            string First(int n) => planned.Windows.FirstOrDefault(w => w.N == n) is { } w && w.Handle != planned.Handle ? $"Click {Words.Cut(w.App, 40)}, then press " : "Press ";
            string Label(int n) => Words.Cut(planned.Find(n)?.Label ?? "", 40);
            return step switch
            {
                Step.Key k => $"Press {Words.Keys(k.Keys)}.",
                Step.Close when TabMeant(step) is not null => "Press Ctrl+W.",
                Step.Close c => First(c.Window) + "Alt+F4.",
                Step.Snap s => First(s.Window) + (s.Slot switch { Slot.Left => "Windows+Left arrow.", Slot.Right => "Windows+Right arrow.", Slot.Full => "Windows+Up arrow.", _ => "Windows+Z and choose a place." }),
                Step.Minimize { Window: { } n } => First(n) + "Windows+Down arrow.",
                Step.Minimize or Step.System { What: "showdesktop" } => "Press Windows+D.",
                Step.System { What: "lock" } => "Press Windows+L.",
                Step.System { What: "screenshot" } => "Press Windows+Shift+S.",
                Step.Scroll s => s.Notches < 0 ? "Scroll up a little." : "Scroll down a little.",
                Step.Drag d when Label(d.From).Length > 0 && Label(d.To).Length > 0 => $"Drag {Label(d.From)} to {Label(d.To)}.",
                Step.Type t => $"Type {Words.Cut(t.Text.ReplaceLineEndings(" "), 60)}.",
                Step.Volume => "Use the volume keys, or the speaker in the taskbar.",
                Step.Open => "Press the Windows key, type its name and press Enter.",
                _ => "",
            };
        }

        private Flow NotTheirs(string words) => Stale("the owner wants to do it themselves, so nothing was pressed. show the control for it when there is one on the list, else "
            + (words.Length > 0 ? $"say it: \"{words}\"" : "say which keys to press or where it is"));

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
